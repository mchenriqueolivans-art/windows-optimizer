using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary><see cref="Trimmed"/> fica sempre 0: o app não esvazia mais o working set de nenhum processo.</summary>
public sealed record CleanupResult(long FreedBytes, int Trimmed, bool StandbyPurged, string? StandbyError);

/// <summary>O que a limpeza de memória precisa do Windows. Nos testes, uma simulação.</summary>
public interface IMemoryBackend
{
    long AvailableBytes();
    /// <summary>Esvazia a lista de espera; devolve o NTSTATUS (0 = sucesso).</summary>
    int PurgeStandbyList();
    /// <summary>Dá tempo para o contador de memória livre refletir a limpeza.</summary>
    void Settle();
}

/// <summary>Limpeza de memória (Modo de Jogo). Fechar programas é do <see cref="GameModeExecutor"/>.</summary>
public static class Optimizer
{
    /// <summary>
    /// Esvazia só a lista de espera (standby) da RAM, como o ISLC. A lista de espera é cache que o Windows libera
    /// sozinho quando precisa; esvaziá-la antes de jogar ajuda quando a RAM está quase cheia.
    /// Nenhum processo é aberto: o antigo "enxugar o working set de todos" abria cada processo (inclusive o jogo,
    /// o anti-cheat, o áudio e o dwm) com acesso total e causava engasgos logo depois (auditoria C1).
    /// </summary>
    public static CleanupResult CleanMemory() => CleanMemory(new WindowsMemoryBackend());

    public static CleanupResult CleanMemory(IMemoryBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        long before = backend.AvailableBytes();
        bool purged = false;
        string? error = null;
        try
        {
            int status = backend.PurgeStandbyList();
            purged = status == 0;
            if (!purged) error = $"o Windows recusou (0x{status:X8}); é preciso rodar como administrador";
        }
        catch (Exception ex) { error = ex.Message; }
        backend.Settle();
        return new CleanupResult(Math.Max(0, backend.AvailableBytes() - before), 0, purged, error);
    }

    public static (long Total, long Available) MemoryStatus()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? ((long)m.ullTotalPhys, (long)m.ullAvailPhys) : (0, 0);
    }

    private sealed class WindowsMemoryBackend : IMemoryBackend
    {
        public long AvailableBytes() => MemoryStatus().Available;

        public int PurgeStandbyList()
        {
            EnablePrivilege("SeProfileSingleProcessPrivilege");
            int command = 4; // MemoryPurgeStandbyList
            return NtSetSystemInformation(80 /* SystemMemoryListInformation */, ref command, sizeof(int));
        }

        public void Settle() => Thread.Sleep(300);
    }

    private static void EnablePrivilege(string name)
    {
        using var self = Process.GetCurrentProcess();
        if (!OpenProcessToken(self.Handle, 0x0020 | 0x0008, out var token)) // ADJUST | QUERY, só do próprio app
            throw new Win32Exception();
        try
        {
            if (!LookupPrivilegeValue(null, name, out long luid)) throw new Win32Exception();
            var tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = 2 }; // SE_PRIVILEGE_ENABLED
            AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TOKEN_PRIVILEGES { public uint PrivilegeCount; public long Luid; public uint Attributes; }

    [DllImport("ntdll.dll")] private static extern int NtSetSystemInformation(int infoClass, ref int info, int length);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, uint len, IntPtr prev, IntPtr retLen);
}
