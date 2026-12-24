namespace ResetExplode;

/// <summary>
/// Modo de teste dos botões 1 e 2: as mesmas etapas e os mesmos itens, contra um Windows em memória e sem diário.
/// Nada aqui lê ou grava o Windows de verdade, nem executa programa algum.
/// </summary>
public static class TweakSimulation
{
    private const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    /// <summary>PC de mesa de exemplo (o modo de teste não lê o PC).</summary>
    public static MachineProfile SampleProfile { get; } = new()
    {
        HasBattery = false,
        GpuVendors = new[] { "NVIDIA" },
        WindowsBuild = 26100,
        SystemProtectionOn = true,
        HagsSupported = true,
        BitLockerOn = false,
        RamBytes = 16L * 1024 * 1024 * 1024,
        LogicalProcessors = 8,
        SystemDriveTotalBytes = 500L * 1024 * 1024 * 1024,
        SystemDriveFreeBytes = 200L * 1024 * 1024 * 1024,
        ActivePowerScheme = Balanced,
        HighPerformanceSchemeExists = true,
        UltimatePerformanceSchemeExists = true,
        ActiveInterfaceGuids = new[] { "{00000000-0000-0000-0000-000000000001}" },
        DnsAdapters = new[] { "Ethernet" },
        PhysicalNetworkIndexes = new[] { "0001" },
        GameExecutables = new[] { "cs2.exe" },
    };

    public static TweakContext Context(MachineProfile? profile = null)
    {
        profile ??= SampleProfile;
        return new TweakContext(new SimulatedStateAccessor(profile), ChangeRecorder.Disabled, profile, new SimulatedTweakSystem());
    }
}

/// <summary>Windows em memória com valores de partida plausíveis por tipo de alvo.</summary>
public sealed class SimulatedStateAccessor : ISystemStateAccessor
{
    private readonly Dictionary<string, ChangeValue> _values = new(StringComparer.Ordinal);
    private readonly MachineProfile _profile;

    public SimulatedStateAccessor(MachineProfile profile) => _profile = profile;

    public ChangeValue Read(ChangeTarget target) =>
        _values.TryGetValue(target.Key, out var value) ? value : target.Kind switch
        {
            ChangeKind.ServiceStartType => ChangeValue.Of(ServiceStartTypeAccessor.Auto, ChangeDataKinds.ServiceStart),
            ChangeKind.PowerScheme => ChangeValue.Of(_profile.ActivePowerScheme ?? "381b4222-f694-41f0-9685-ff5bb260df2e", ChangeDataKinds.PowerScheme),
            ChangeKind.PowerSetting => ChangeValue.Of(target.Location == CatalogTargets.HibernateLocation ? "on" : "600"),
            ChangeKind.Dns => DnsStateAccessor.ValueOf(Array.Empty<string>()),
            ChangeKind.NtfsTrim => TrimAccessor.Disabled,
            ChangeKind.PagefileSetting => PagefileValue.Auto.ToChangeValue(),
            ChangeKind.WindowsFeature => ChangeValue.Of("Disabled"),
            ChangeKind.ScheduledTaskState => ChangeValue.Of("Enabled"),
            _ => ChangeValue.Missing,
        };

    public void Write(ChangeTarget target, ChangeValue value) => _values[target.Key] = value;
}

/// <summary>Programas do Windows simulados: tudo responde como num PC comum, sem executar nada.</summary>
public sealed class SimulatedTweakSystem : ITweakSystem
{
    private readonly HashSet<string> _installed = new(StringComparer.Ordinal);

    public int CaptureBaseline(IReadOnlyList<PlannedChange> targets) => targets.Count;
    public RestorePointOutcome CreateRestorePoint(string description) => new(RestorePointResult.Created, "Simulação: ponto de restauração.");
    public bool IsRuntimeInstalled(string runtimeId) => _installed.Contains(runtimeId);
    public string? FindWinget() => "winget (simulação)";
    public int InstallPackage(string wingetPath, string packageId)
    {
        var package = TweakCatalog.RuntimePackages.FirstOrDefault(item => item.PackageId == packageId);
        if (package is not null) _installed.Add(package.Id);
        return 0;
    }
    public CleanupSummary QuarantineTemporaryFiles(ChangeRecorder recorder) => new(0, 0, 0, "Simulação: nada foi movido.");
    public CleanupSummary DeleteUpdateDownloadCache() => new(0, 0, 0);
    public IReadOnlyDictionary<string, double?> MeasureDnsLatency(IReadOnlyCollection<string> providerIds) =>
        providerIds.ToDictionary(id => id, id => (double?)(id == "cloudflare" ? 10 : 20));
    public bool FlushDnsCache() => true;
    public bool CreatePowerScheme(string schemeGuid) => true;
    public ProcessResult RunIntegrityScan() => new(0, "");
    public long? EventLogBytes(string log) => 1024;
    public string PrepareLogFolder(DateTimeOffset now) => "simulacao";
    public long? ExportEventLog(string log, string destination) => 1024;
    public bool ClearEventLog(string log) => true;
}
