using System.Management;

namespace ResetExplode;

/// <summary>
/// Lado I/O do diagnóstico: lê a máquina (WMI dos pentes de RAM, contagem da inicialização) e entrega os achados pela
/// parte pura (<see cref="PcDiagnostics"/>). Só leitura, sem administrador, nunca executa nada.
/// </summary>
public static class PcDiagnosticsCollector
{
    /// <summary>Lê o PC e devolve os achados do diagnóstico, pior primeiro.</summary>
    public static IReadOnlyList<DiagnosticFinding> Collect()
    {
        IReadOnlyList<MemoryModuleReading> modules;
        try { modules = ReadMemoryModules(); } catch { modules = System.Array.Empty<MemoryModuleReading>(); }
        int startup;
        try { startup = StartupManager.List().Count(e => e.Enabled); } catch { startup = 0; }
        return PcDiagnostics.Analyze(modules, startup);
    }

    private static IReadOnlyList<MemoryModuleReading> ReadMemoryModules()
    {
        var list = new List<MemoryModuleReading>();
        using var searcher = new ManagementObjectSearcher(
            "SELECT Capacity, Speed, ConfiguredClockSpeed, PartNumber, DeviceLocator, BankLabel FROM Win32_PhysicalMemory");
        foreach (ManagementBaseObject m in searcher.Get())
        {
            long ToLong(string k) { try { return Convert.ToInt64(m[k] ?? 0L); } catch { return 0; } }
            int ToInt(string k) { try { return Convert.ToInt32(m[k] ?? 0); } catch { return 0; } }
            string ToStr(string k) => m[k]?.ToString() ?? "";
            list.Add(new MemoryModuleReading(ToLong("Capacity"), ToInt("ConfiguredClockSpeed"), ToInt("Speed"),
                PcDiagnostics.SpeedFromPartNumber(ToStr("PartNumber")),
                PcDiagnostics.ChannelFromLocator(ToStr("DeviceLocator")) ?? PcDiagnostics.ChannelFromLocator(ToStr("BankLabel"))));
        }
        return list;
    }
}
