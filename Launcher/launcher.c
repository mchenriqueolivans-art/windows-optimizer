/*
 * Hermes Optimizer - lancador nativo (auditoria R5).
 *
 * O app .NET (BlackHole.Core.exe, manifesto asInvoker) roda como administrador quando aberto por este lancador
 * (manifesto requireAdministrator). Qualquer programa da conta grava variaveis em HKCU\Environment, e o runtime .NET
 * as le ANTES do Main: CORECLR_ENABLE_PROFILING + CORECLR_PROFILER_PATH carregariam uma DLL no processo elevado,
 * DOTNET_STARTUP_HOOKS e COMPlus_* mudam o runtime, COREHOST_TRACEFILE faz o host gravar um arquivo onde o atacante
 * quiser. Este lancador:
 *   1. carrega DLLs so do System32 (/DEPENDENTLOADFLAG + SetDefaultDllDirectories);
 *   2. trava o proprio exe (FILE_SHARE_READ: ninguem troca nem renomeia enquanto roda);
 *   3. abre o app e as DLLs que o acompanham NA MESMA PASTA, pelo caminho absoluto, sem seguir redirecionamento,
 *      recusa link/pasta/arquivo com outros nomes, confere o SHA-256 de cada um contra o valor embutido na
 *      publicacao e mantem os handles abertos (sem escrita/exclusao de outros) ate o app sair;
 *   4. apaga do proprio ambiente toda variavel CORECLR_*, COREHOST_*, DOTNET_* e COMPlus_* (sem diferenciar
 *      maiusculas) e cria o app com esse ambiente limpo (CreateProcessW com o caminho absoluto, a linha de comando
 *      original repassada sem reinterpretar), espera e devolve o codigo de saida dele.
 */
#define WIN32_LEAN_AND_MEAN
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#include <windows.h>
#include <bcrypt.h>
#include <wchar.h>
#include <string.h>

#include "launcher_hashes.h" /* gerado por build-launcher.ps1: LAUNCHER_CORE_NAME, kVerified[], LAUNCHER_VERIFIED_COUNT */

#pragma comment(lib, "bcrypt.lib")
#ifndef LAUNCHER_NO_UI
#pragma comment(lib, "user32.lib")
#endif

#define EXIT_LAUNCHER_FAILED 1
#define EXIT_LAUNCHER_MISSING 2
#define EXIT_LAUNCHER_REFUSED 13 /* ERROR_INVALID_DATA: arquivo nao confere */

#define PATH_CHARS 32768

static const wchar_t *const kDangerousPrefixes[] = { L"CORECLR_", L"COREHOST_", L"DOTNET_", L"COMPLUS_" };
static HANDLE g_held[64];
static int g_heldCount = 0;

static void Fail(const wchar_t *message)
{
#ifndef LAUNCHER_NO_UI
    MessageBoxW(NULL, message, L"Hermes Optimizer", MB_OK | MB_ICONERROR | MB_SETFOREGROUND);
#else
    (void)message;
#endif
}

static void ReleaseHeld(void)
{
    for (int i = 0; i < g_heldCount; i++) CloseHandle(g_held[i]);
    g_heldCount = 0;
}

static BOOL IsDangerousName(const wchar_t *entry)
{
    for (size_t i = 0; i < sizeof(kDangerousPrefixes) / sizeof(kDangerousPrefixes[0]); i++)
    {
        size_t length = wcslen(kDangerousPrefixes[i]);
        if (_wcsnicmp(entry, kDangerousPrefixes[i], length) == 0) return TRUE;
    }
    return FALSE;
}

/* Apaga do proprio ambiente toda variavel perigosa. Repete ate nao sobrar nenhuma (o bloco muda a cada remocao). */
static BOOL ScrubEnvironment(void)
{
    for (int pass = 0; pass < 64; pass++)
    {
        wchar_t *block = GetEnvironmentStringsW();
        if (block == NULL) return FALSE;
        wchar_t name[1024];
        BOOL found = FALSE;
        for (wchar_t *entry = block; *entry != L'\0'; entry += wcslen(entry) + 1)
        {
            /* "=C:=C:\..." (pasta atual por unidade) comeca com '=' e nao e variavel de verdade. */
            if (entry[0] == L'=' || !IsDangerousName(entry)) continue;
            const wchar_t *equals = wcschr(entry, L'=');
            size_t length = equals == NULL ? wcslen(entry) : (size_t)(equals - entry);
            if (length == 0 || length >= sizeof(name) / sizeof(name[0])) continue;
            wmemcpy(name, entry, length);
            name[length] = L'\0';
            found = TRUE;
            break;
        }
        FreeEnvironmentStringsW(block);
        if (!found) return TRUE;
        if (!SetEnvironmentVariableW(name, NULL)) return FALSE;
    }
    return FALSE;
}

static BOOL Sha256Hex(HANDLE file, char hex[65])
{
    BCRYPT_ALG_HANDLE algorithm = NULL;
    BCRYPT_HASH_HANDLE hash = NULL;
    UCHAR digest[32];
    static UCHAR buffer[1 << 16];
    DWORD read = 0;
    BOOL ok = FALSE;
    LARGE_INTEGER zero = { 0 };
    if (!SetFilePointerEx(file, zero, NULL, FILE_BEGIN)) return FALSE;
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, NULL, 0) < 0) return FALSE;
    if (BCryptCreateHash(algorithm, &hash, NULL, 0, NULL, 0, 0) >= 0)
    {
        ok = TRUE;
        for (;;)
        {
            if (!ReadFile(file, buffer, sizeof(buffer), &read, NULL)) { ok = FALSE; break; }
            if (read == 0) break;
            if (BCryptHashData(hash, buffer, read, 0) < 0) { ok = FALSE; break; }
        }
        if (ok && BCryptFinishHash(hash, digest, sizeof(digest), 0) < 0) ok = FALSE;
        BCryptDestroyHash(hash);
    }
    BCryptCloseAlgorithmProvider(algorithm, 0);
    if (!ok) return FALSE;
    static const char digits[] = "0123456789ABCDEF";
    for (int i = 0; i < 32; i++)
    {
        hex[i * 2] = digits[digest[i] >> 4];
        hex[i * 2 + 1] = digits[digest[i] & 0xF];
    }
    hex[64] = '\0';
    return TRUE;
}

/* Abre o arquivo da pasta do lancador sem seguir redirecionamento, confere e guarda o handle (sem escrita/exclusao de outros). */
static int VerifyFile(const wchar_t *directory, const wchar_t *name, const char *expectedHex)
{
    wchar_t path[PATH_CHARS];
    if (swprintf(path, PATH_CHARS, L"%ls\\%ls", directory, name) < 0) return EXIT_LAUNCHER_FAILED;
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING,
                              FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_SEQUENTIAL_SCAN, NULL);
    if (file == INVALID_HANDLE_VALUE)
        return GetLastError() == ERROR_FILE_NOT_FOUND ? EXIT_LAUNCHER_MISSING : EXIT_LAUNCHER_REFUSED;
    BY_HANDLE_FILE_INFORMATION info;
    char actual[65];
    if (!GetFileInformationByHandle(file, &info) ||
        (info.dwFileAttributes & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_DIRECTORY)) != 0 ||
        info.nNumberOfLinks != 1 || !Sha256Hex(file, actual) || _stricmp(actual, expectedHex) != 0)
    {
        CloseHandle(file);
        return EXIT_LAUNCHER_REFUSED;
    }
    if (g_heldCount >= (int)(sizeof(g_held) / sizeof(g_held[0]))) { CloseHandle(file); return EXIT_LAUNCHER_FAILED; }
    g_held[g_heldCount++] = file;
    return 0;
}

/* A linha de comando original sem o argv[0] (mesma regra do CommandLineToArgvW para o primeiro argumento). */
static const wchar_t *ArgumentsTail(const wchar_t *commandLine)
{
    const wchar_t *p = commandLine;
    if (*p == L'"')
    {
        p++;
        while (*p != L'\0' && *p != L'"') p++;
        if (*p == L'"') p++;
    }
    else
    {
        while (*p != L'\0' && *p != L' ' && *p != L'\t') p++;
    }
    while (*p == L' ' || *p == L'\t') p++;
    return p;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR commandLine, int show)
{
    (void)instance; (void)previous; (void)commandLine; (void)show;
    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32);
    HeapSetInformation(NULL, HeapEnableTerminationOnCorruption, NULL, 0);

    static wchar_t self[PATH_CHARS];
    DWORD length = GetModuleFileNameW(NULL, self, PATH_CHARS);
    if (length == 0 || length >= PATH_CHARS) { Fail(L"O Hermes Optimizer n\u00e3o achou a pr\u00f3pria pasta."); return EXIT_LAUNCHER_FAILED; }
    /* Trava o proprio exe enquanto roda (a instalacao copia este arquivo). Sem a trava, segue. */
    HANDLE selfLock = CreateFileW(self, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);

    static wchar_t directory[PATH_CHARS];
    wcscpy_s(directory, PATH_CHARS, self);
    wchar_t *slash = wcsrchr(directory, L'\\');
    if (slash == NULL) { Fail(L"Caminho do Hermes Optimizer inv\u00e1lido."); return EXIT_LAUNCHER_FAILED; }
    *slash = L'\0';

    for (int i = 0; i < LAUNCHER_VERIFIED_COUNT; i++)
    {
        int problem = VerifyFile(directory, kVerified[i].name, kVerified[i].sha256);
        if (problem != 0)
        {
            ReleaseHeld();
            if (selfLock != INVALID_HANDLE_VALUE) CloseHandle(selfLock);
            Fail(problem == EXIT_LAUNCHER_MISSING
                     ? L"Falta um arquivo do Hermes Optimizer nesta pasta. Extraia a pasta inteira de novo."
                     : L"Um arquivo do Hermes Optimizer nesta pasta foi trocado ou n\u00e3o confere com a vers\u00e3o publicada. Nada foi aberto.");
            return problem;
        }
    }

    if (!ScrubEnvironment() || !SetEnvironmentVariableW(L"BLACKHOLE_LAUNCHER", L"1"))
    {
        ReleaseHeld();
        Fail(L"N\u00e3o foi poss\u00edvel preparar o ambiente do Hermes Optimizer.");
        return EXIT_LAUNCHER_FAILED;
    }

    static wchar_t core[PATH_CHARS];
    if (swprintf(core, PATH_CHARS, L"%ls\\%ls", directory, LAUNCHER_CORE_NAME) < 0) { ReleaseHeld(); return EXIT_LAUNCHER_FAILED; }
    const wchar_t *tail = ArgumentsTail(GetCommandLineW());
    size_t size = wcslen(core) + wcslen(tail) + 8;
    wchar_t *line = (wchar_t *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, size * sizeof(wchar_t));
    if (line == NULL) { ReleaseHeld(); return EXIT_LAUNCHER_FAILED; }
    /* O caminho vai entre aspas (nunca tem aspas: e um nome de arquivo do Windows); o resto, como veio. */
    swprintf(line, size, *tail != L'\0' ? L"\"%ls\" %ls" : L"\"%ls\"%ls", core, tail);

    wchar_t *environment = GetEnvironmentStringsW();
    STARTUPINFOW parent;
    GetStartupInfoW(&parent);
    STARTUPINFOW startup;
    ZeroMemory(&startup, sizeof(startup));
    startup.cb = sizeof(startup);
    if (parent.dwFlags & STARTF_USESHOWWINDOW)
    {
        startup.dwFlags = STARTF_USESHOWWINDOW;
        startup.wShowWindow = parent.wShowWindow;
    }
    PROCESS_INFORMATION process;
    ZeroMemory(&process, sizeof(process));
    BOOL started = CreateProcessW(core, line, NULL, NULL, FALSE, CREATE_UNICODE_ENVIRONMENT, environment, NULL, &startup, &process);
    DWORD startError = GetLastError();
    if (environment != NULL) FreeEnvironmentStringsW(environment);
    HeapFree(GetProcessHeap(), 0, line);
    if (!started)
    {
        ReleaseHeld();
        if (selfLock != INVALID_HANDLE_VALUE) CloseHandle(selfLock);
        Fail(L"O Hermes Optimizer n\u00e3o abriu.");
        return startError == ERROR_FILE_NOT_FOUND ? EXIT_LAUNCHER_MISSING : EXIT_LAUNCHER_FAILED;
    }
    CloseHandle(process.hThread);
    WaitForSingleObject(process.hProcess, INFINITE);
    DWORD exitCode = EXIT_LAUNCHER_FAILED;
    GetExitCodeProcess(process.hProcess, &exitCode);
    CloseHandle(process.hProcess);
    ReleaseHeld();
    if (selfLock != INVALID_HANDLE_VALUE) CloseHandle(selfLock);
    return (int)exitCode;
}
