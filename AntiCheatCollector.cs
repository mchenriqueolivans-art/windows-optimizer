using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Lado I/O da página Anti-Cheat: só leitura, sem administrador e sem PowerShell. Cada leitura tem o próprio try;
/// a que falhar vira "não lido" (null), nunca "OK".
/// </summary>
public static class AntiCheatCollector
{
    public static AntiCheatReport Read()
    {
        var security = PcDiagnosticsCollector.ReadSecurityPublic();
        bool? testSigning = null, debug = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control");
            if (key?.GetValue("SystemStartOptions") is string options)
                (testSigning, debug) = AntiCheatRules.ParseStartOptions(options);
        }
        catch { }

        bool? hvciConfigured = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity");
            hvciConfigured = key?.GetValue("Enabled") is int v ? v == 1 : false;
        }
        catch { }

        var (unsigned, sample) = ReadUnsignedDrivers();
        var services = ReadServices();
        bool Has(string n) => services.ContainsKey(n);
        bool Runs(string n) => services.TryGetValue(n, out var running) && running;
        AntiCheatPresence Simple(params string[] names) =>
            names.Any(Runs) ? AntiCheatPresence.Running : names.Any(Has) ? AntiCheatPresence.Installed : AntiCheatPresence.NotInstalled;

        return AntiCheatRules.Evaluate(new AntiCheatInput(
            security.TpmMajorVersion, security.SecureBoot, ReadUefi(),
            testSigning, debug, hvciConfigured, ReadHvciRunning(),
            unsigned, sample,
            AntiCheatRules.VanguardFrom(Has("vgk"), Runs("vgk"), Has("vgc")),
            Simple("easyanticheat", "easyanticheat_eos"),
            Simple("beservice"),
            Simple("faceit", "faceitservice")));
    }

    /// <summary>Nome do serviço/driver (minúsculo) → está rodando. Só os nomes que interessam.</summary>
    private static Dictionary<string, bool> ReadServices()
    {
        var wanted = new[] { "vgk", "vgc", "easyanticheat", "easyanticheat_eos", "beservice", "faceit", "faceitservice" };
        var found = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var where = string.Join(" OR ", wanted.Select(n => $"Name='{n}'"));
        foreach (var cls in new[] { "Win32_Service", "Win32_SystemDriver" })
        {
            try
            {
                using var searcher = new ManagementObjectSearcher($"SELECT Name, State FROM {cls} WHERE {where}");
                foreach (ManagementBaseObject s in searcher.Get())
                    if (s["Name"]?.ToString() is { } name)
                        found[name.ToLowerInvariant()] = string.Equals(s["State"]?.ToString(), "Running", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
        }
        return found;
    }

    private static (int? Count, IReadOnlyList<string> Sample) ReadUnsignedDrivers()
    {
        try
        {
            var names = new List<string>();
            using var searcher = new ManagementObjectSearcher("SELECT DeviceName FROM Win32_PnPSignedDriver WHERE IsSigned = FALSE");
            foreach (ManagementBaseObject d in searcher.Get())
                if (d["DeviceName"]?.ToString() is { Length: > 0 } name && !names.Contains(name)) names.Add(name);
            return (names.Count, names);
        }
        catch { return (null, Array.Empty<string>()); }
    }

    private static bool? ReadHvciRunning()
    {
        try
        {
            var scope = new ManagementScope(@"root\Microsoft\Windows\DeviceGuard");
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT SecurityServicesRunning FROM Win32_DeviceGuard"));
            foreach (ManagementBaseObject g in searcher.Get())
                return g["SecurityServicesRunning"] is uint[] running && running.Contains(2u); // 2 = HVCI
        }
        catch { }
        return null;
    }

    private static bool? ReadUefi()
    {
        try { return GetFirmwareType(out var type) ? type == 2 : null; } // 1 = BIOS, 2 = UEFI
        catch { return null; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFirmwareType(out int firmwareType);
}
