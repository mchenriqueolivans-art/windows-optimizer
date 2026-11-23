/*
 * Filho de teste do lancador (so para NexPerformance.Tests, nunca publicado): grava em argv[1] os argumentos que
 * recebeu e o bloco de ambiente inteiro, e sai com 42. O teste confere que nenhuma variavel CORECLR_*, COREHOST_*,
 * DOTNET_* ou COMPlus_* chegou ate aqui e que os argumentos passaram intactos.
 */
#define WIN32_LEAN_AND_MEAN
#ifndef UNICODE
#define UNICODE
#endif
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <wchar.h>

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR commandLine, int show)
{
    (void)instance; (void)previous; (void)commandLine; (void)show;
    if (__argc < 2) return 3;
    FILE *output = NULL;
    if (_wfopen_s(&output, __wargv[1], L"w, ccs=UTF-8") != 0 || output == NULL) return 4;
    for (int i = 2; i < __argc; i++) fwprintf(output, L"ARG:%ls\n", __wargv[i]);
    wchar_t *block = GetEnvironmentStringsW();
    for (wchar_t *entry = block; block != NULL && *entry != L'\0'; entry += wcslen(entry) + 1)
        if (entry[0] != L'=') fwprintf(output, L"ENV:%ls\n", entry);
    if (block != NULL) FreeEnvironmentStringsW(block);
    fclose(output);
    return 42;
}
