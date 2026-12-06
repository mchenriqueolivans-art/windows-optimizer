using System.Management;
using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Dados do Dashboard do Hermes, lidos do Windows na hora (WMI e registro, só leitura). O que não pôde ser lido fica
/// vazio e a tela mostra "Indisponível" — nada é inventado.
/// </summary>
public sealed record DashboardFacts
{
    public string ComputerName { get; init; } = Environment.MachineName;
    public string OsName { get; init; } = "";
    public string OsVersion { get; init; } = "";
    public string OsBuild { get; init; } = "";
    public string OsDisplayVersion { get; init; } = "";
    public int OsRevision { get; init; }
    public string Architecture { get; init; } = "";
    public string CpuName { get; init; } = "";
    public int Cores { get; init; }
    public int Threads { get; init; } = Environment.ProcessorCount;
    public int MaxClockMhz { get; init; }
    public string RamType { get; init; } = "";
    public int RamSpeedMts { get; init; }
    public string BoardMaker { get; init; } = "";
    public string BoardModel { get; init; } = "";
    public string MainDiskModel { get; init; } = "";
    public string MainDiskMedia { get; init; } = "";
    /// <summary>Verdadeiro/falso quando o Windows respondeu; nulo quando não deu para ler.</summary>
    public bool? DefenderOn { get; init; }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    /// <summary>Tudo em segundo plano; cada consulta falha sozinha (a tela mostra só o que veio).</summary>
    public static DashboardFacts Collect()
    {
        var facts = new DashboardFacts();
        facts = Try(facts, f =>
        {
            foreach (var o in Query(@"root\cimv2", "SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem"))
                return f with
                {
                    OsName = CleanOs(Str(o, "Caption")), OsVersion = Str(o, "Version"), OsBuild = Str(o, "BuildNumber"),
                    Architecture = Arch(Str(o, "OSArchitecture")),
                };
            return f;
        });
        facts = Try(facts, f =>
        {
            // "24H2" e o número de revisão (UBR) só existem no registro.
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var display = key?.GetValue("DisplayVersion") as string ?? key?.GetValue("ReleaseId") as string ?? "";
            var ubr = key?.GetValue("UBR") is int u ? u : 0;
            return f with { OsDisplayVersion = display.Trim(), OsRevision = ubr };
        });
        facts = Try(facts, f =>
        {
            foreach (var o in Query(@"root\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
                return f with
                {
                    CpuName = Str(o, "Name"), Cores = Int(o, "NumberOfCores"),
                    Threads = Math.Max(Int(o, "NumberOfLogicalProcessors"), f.Threads), MaxClockMhz = Int(o, "MaxClockSpeed"),
                };
            return f;
        });
        facts = Try(facts, f =>
        {
            foreach (var o in Query(@"root\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                return f with { BoardMaker = Str(o, "Manufacturer"), BoardModel = Str(o, "Product") };
            return f;
        });
        facts = Try(facts, f =>
        {
            int type = 0, speed = 0;
            foreach (var o in Query(@"root\cimv2", "SELECT SMBIOSMemoryType, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory"))
            {
                type = Math.Max(type, Int(o, "SMBIOSMemoryType"));
                speed = Math.Max(speed, Math.Max(Int(o, "ConfiguredClockSpeed"), Int(o, "Speed")));
            }
            return f with { RamType = RamTypeName(type), RamSpeedMts = speed };
        });
        facts = Try(facts, f =>
        {
            // Disco do C:: número do disco pela partição e, dele, o modelo e o tipo (SSD/HDD/NVMe).
            string? number = null;
            foreach (var o in Query(@"root\Microsoft\Windows\Storage", "SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = 'C'"))
            { number = Int(o, "DiskNumber").ToString(); break; }
            if (number is null) return f;
            foreach (var o in Query(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, FriendlyName, MediaType, BusType FROM MSFT_PhysicalDisk"))
            {
                if (Str(o, "DeviceId") != number) continue;
                return f with { MainDiskModel = Str(o, "FriendlyName"), MainDiskMedia = MediaName(Int(o, "MediaType"), Int(o, "BusType")) };
            }
            return f;
        });
        facts = Try(facts, f =>
        {
            foreach (var o in Query(@"root\Microsoft\Windows\Defender", "SELECT AntivirusEnabled, RealTimeProtectionEnabled FROM MSFT_MpComputerStatus"))
                return f with { DefenderOn = o["AntivirusEnabled"] is true && o["RealTimeProtectionEnabled"] is true };
            return f;
        });
        return facts;
    }

    private static DashboardFacts Try(DashboardFacts facts, Func<DashboardFacts, DashboardFacts> read)
    {
        try
        {
            var task = Task.Run(() => read(facts));
            return task.Wait(Timeout) ? task.Result : facts;
        }
        catch (Exception) { return facts; }
    }

    private static IEnumerable<ManagementBaseObject> Query(string scope, string wql)
    {
        using var searcher = new ManagementObjectSearcher(scope, wql);
        searcher.Options.Timeout = Timeout;
        using var results = searcher.Get();
        foreach (var o in results)
            using (o) yield return o;
    }

    private static string Str(ManagementBaseObject o, string name) => o[name]?.ToString()?.Trim() ?? "";
    private static int Int(ManagementBaseObject o, string name)
    {
        try { return o[name] is { } v ? Convert.ToInt32(v) : 0; }
        catch (Exception) { return 0; }
    }

    public static string CleanOs(string caption) => caption.Replace("Microsoft ", "", StringComparison.OrdinalIgnoreCase).Trim();

    public static string Arch(string raw) =>
        raw.Contains("64", StringComparison.Ordinal) ? "64 bits" : raw.Contains("32", StringComparison.Ordinal) ? "32 bits" : raw;

    /// <summary>SMBIOS: 24 = DDR3, 26 = DDR4, 34 = DDR5 (o resto o Windows nem sempre informa).</summary>
    public static string RamTypeName(int smbiosType) => smbiosType switch
    {
        20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3",
        30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => "",
    };

    /// <summary>MSFT_PhysicalDisk: MediaType 3 = HDD, 4 = SSD; BusType 17 = NVMe.</summary>
    public static string MediaName(int media, int bus) => bus == 17 ? "SSD NVMe" : media switch
    {
        4 => "SSD", 3 => "HDD", _ => "",
    };

    /// <summary>"2h 34m", "3d 5h", "12m".</summary>
    public static string UptimeText(TimeSpan up) =>
        up.TotalDays >= 1 ? $"{(int)up.TotalDays}d {up.Hours}h" :
        up.TotalHours >= 1 ? $"{(int)up.TotalHours}h {up.Minutes:00}m" : $"{Math.Max(0, up.Minutes)}m";

    public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);
}

/// <summary>Uso total da CPU entre duas leituras de GetSystemTimes (o mesmo número do Gerenciador de Tarefas, sem WMI).</summary>
public sealed class CpuLoadSampler
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    private ulong _idle, _total;

    /// <summary>Porcentagem desde a leitura anterior; nulo na primeira (ainda não há intervalo para medir).</summary>
    public double? Sample()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        ulong total = kernel.Value + user.Value; // o tempo de kernel já inclui o ocioso
        ulong dIdle = idle.Value - _idle, dTotal = total - _total;
        bool first = _total == 0;
        _idle = idle.Value;
        _total = total;
        if (first || dTotal == 0) return null;
        return Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
    }
}
