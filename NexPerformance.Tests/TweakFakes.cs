using ResetExplode;
using System.Diagnostics;

/// <summary>
/// Programas do Windows simulados (bcdedit, dism, schtasks, sc) com estado em memória. Guarda cada chamada para os
/// testes conferirem caminho absoluto e argumentos. Nada aqui executa um processo de verdade.
/// </summary>
sealed class FakeTools
{
    public Dictionary<string, string> Bcd { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Features { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Tasks { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> Services { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> RefusedServices { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string File, string[] Args)> Calls { get; } = new();

    public ProcessResult Run(ProcessStartInfo info, TimeSpan timeout)
    {
        var args = info.ArgumentList.ToArray();
        Calls.Add((info.FileName, args));
        switch (Path.GetFileName(info.FileName).ToLowerInvariant())
        {
            case "bcdedit.exe":
                if (args[0] == "/enum")
                    return new ProcessResult(0, "Carregador de Inicialização do Windows\r\n-------------------\r\nidentificador           {current}\r\n" +
                        string.Concat(Bcd.Select(pair => $"{pair.Key,-24}{pair.Value}\r\n")));
                if (args[0] == "/set") { Bcd[args[2]] = args[3].Equals("yes", StringComparison.OrdinalIgnoreCase) ? "Sim" : "Não"; return new(0, ""); }
                if (args[0] == "/deletevalue") { Bcd.Remove(args[2]); return new(0, ""); }
                return new(1, "");
            case "dism.exe":
            {
                var feature = args.First(arg => arg.StartsWith("/FeatureName:", StringComparison.Ordinal))["/FeatureName:".Length..];
                if (!Features.ContainsKey(feature)) return new(87, "Error: 0x800f080c");
                if (args.Contains("/Get-FeatureInfo")) return new(0, $"Feature Name : {feature}\r\nState : {Features[feature]}\r\n");
                if (args.Contains("/Enable-Feature")) { Features[feature] = "Enable Pending"; return new(3010, ""); }
                if (args.Contains("/Disable-Feature")) { Features[feature] = "Disabled"; return new(0, ""); }
                return new(1, "");
            }
            case "schtasks.exe":
            {
                var task = args[Array.IndexOf(args, "/TN") + 1];
                if (!Tasks.ContainsKey(task)) return new(1, "ERRO: O sistema não pode encontrar o arquivo especificado.");
                if (args[0] == "/Query")
                    return new(0, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                                  "<Triggers><TimeTrigger><Enabled>false</Enabled></TimeTrigger></Triggers><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
                                  (Tasks[task] ? "" : "<Enabled>false</Enabled>") + "</Settings></Task>");
                if (args[0] == "/Change") { Tasks[task] = args.Contains("/ENABLE"); return new(0, ""); }
                return new(1, "");
            }
            default:
                throw new InvalidOperationException("Programa inesperado: " + info.FileName);
        }
    }

    public ServiceStartTypeAccessor ServiceAccessor() => new(
        name => Services.TryGetValue(name, out var start) ? new ServiceStartConfig(start, false) : null,
        info =>
        {
            var args = info.ArgumentList.ToArray();
            Calls.Add((info.FileName, args));
            if (RefusedServices.Contains(args[1])) return 5;
            Services[args[1]] = args[3] switch { "auto" => 2, "delayed-auto" => 2, "demand" => 3, "disabled" => 4, _ => throw new InvalidOperationException() };
            return 0;
        });
}

sealed class FakePagefile : IPagefileBackend
{
    public PagefileValue Value { get; set; } = PagefileValue.Auto;
    public int Writes { get; private set; }
    public PagefileValue Read() => Value;
    public void Write(PagefileValue value) { Writes++; Value = value; }
}

/// <summary>Leitores do aplicativo sobre os programas simulados; o resto (Registro, energia, DNS) em memória.</summary>
sealed class FakeMachine
{
    public FakeTools Tools { get; } = new();
    public FakePagefile Pagefile { get; } = new();
    public FakeSystemState State { get; } = new();
    public CompositeStateAccessor Accessor { get; }
    public const string SystemDirectory = @"C:\Windows\System32";

    public FakeMachine()
    {
        string trim = "1";
        Accessor = new CompositeStateAccessor()
            .Register(ChangeKind.NtfsTrim, new TrimAccessor(args =>
            {
                if (args.SequenceEqual(new[] { "behavior", "query", "DisableDeleteNotify" }))
                    return new ProcessResult(0, $"ReFS DisableDeleteNotify = 0\r\nNTFS DisableDeleteNotify = {trim}  (TRIM)");
                if (args.Length != 5 || !args.Take(4).SequenceEqual(new[] { "behavior", "set", "DisableDeleteNotify", "NTFS" }))
                    return new ProcessResult(1, "");
                trim = args[4];
                return new ProcessResult(0, "");
            }))
            .Register(ChangeKind.RegistryValue, State)
            .Register(ChangeKind.PolicyValue, State)
            .Register(ChangeKind.IfeoPerfOptions, State)
            .Register(ChangeKind.PowerScheme, State)
            .Register(ChangeKind.PowerSetting, State)
            .Register(ChangeKind.Dns, State)
            .Register(ChangeKind.ServiceStartType, Tools.ServiceAccessor())
            .Register(ChangeKind.BootSetting, new BootSettingAccessor(Tools.Run, SystemDirectory))
            .Register(ChangeKind.WindowsFeature, new WindowsFeatureAccessor(Tools.Run, SystemDirectory))
            .Register(ChangeKind.ScheduledTaskState, new ScheduledTaskAccessor(Tools.Run, SystemDirectory))
            .Register(ChangeKind.PagefileSetting, new PagefileAccessor(Pagefile));
    }
}

/// <summary>Programas e ações do Windows simulados para as etapas; guarda a ordem das chamadas.</summary>
sealed class FakeTweakSystem : ITweakSystem
{
    public List<string> Calls { get; } = new();
    public HashSet<string> Installed { get; } = new(StringComparer.Ordinal);
    public string? Winget { get; set; } = @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.24.0.0_x64__8wekyb3d8bbwe\winget.exe";
    public bool InstallSucceeds { get; set; } = true;
    public RestorePointResult RestorePoint { get; set; } = RestorePointResult.Created;
    public Dictionary<string, long?> LogSizes { get; } = new() { ["Application"] = 20_000_000, ["System"] = 10_000_000, ["Setup"] = 1_000_000 };
    public HashSet<string> FailExport { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, double?> Latency { get; } = new() { ["cloudflare"] = 12, ["google"] = 18, ["quad9"] = null };
    public CleanupSummary Temporary { get; set; } = new(12, 5_000_000, 0);
    public int IntegrityExitCode { get; set; }
    public int BaselineAdded { get; set; } = 1;
    public IReadOnlyList<PlannedChange>? BaselineRequest { get; private set; }
    public Action? OnCall { get; set; }

    private void Log(string call) { Calls.Add(call); OnCall?.Invoke(); }

    public int CaptureBaseline(IReadOnlyList<PlannedChange> targets) { Log("baseline"); BaselineRequest = targets; return BaselineAdded; }
    public RestorePointOutcome CreateRestorePoint(string description) { Log("restore-point:" + description); return new(RestorePoint, "ponto"); }
    public bool IsRuntimeInstalled(string runtimeId) => Installed.Contains(runtimeId);
    public string? FindWinget() => Winget;
    /// <summary>Um winget preso atrás de outra instalação: a chamada passa do tempo limite.</summary>
    public bool InstallTimesOut { get; set; }
    /// <summary>Um winget que, ao instalar o pacote (chave), tira outro componente do PC (valor = id do catálogo).</summary>
    public Dictionary<string, string> RemovesOnInstall { get; } = new(StringComparer.Ordinal);
    public int InstallPackage(string wingetPath, string packageId)
    {
        Log("winget:" + packageId);
        if (RemovesOnInstall.TryGetValue(packageId, out var removed)) Installed.Remove(removed);
        if (InstallTimesOut) throw new TimeoutException("winget.exe não terminou no tempo limite.");
        if (!InstallSucceeds) return 1;
        Installed.Add(TweakCatalog.RuntimePackages.Single(package => package.PackageId == packageId).Id);
        return 0;
    }
    public CleanupSummary QuarantineTemporaryFiles(ChangeRecorder recorder) { Log("quarantine"); return Temporary; }
    public CleanupSummary DeleteUpdateDownloadCache() { Log("wu-cache"); return new(3, 1_000_000, 0); }
    public IReadOnlyDictionary<string, double?> MeasureDnsLatency(IReadOnlyCollection<string> providerIds) { Log("dns-measure"); return Latency; }
    public bool FlushDnsCache() { Log("dns-flush"); return true; }
    public bool CreatePowerScheme(string schemeGuid) { Log("create-scheme:" + schemeGuid); return true; }
    public ProcessResult RunIntegrityScan() { Log("sfc"); return new(IntegrityExitCode, ""); }
    public long? EventLogBytes(string log) => LogSizes.GetValueOrDefault(log);
    public string PrepareLogFolder(DateTimeOffset now) { Log("log-folder"); return @"C:\ProgramData\BlackHole\Logs\" + now.ToString("yyyy-MM-dd"); }
    public long? ExportEventLog(string log, string destination) { Log("export:" + log); return FailExport.Contains(log) ? null : LogSizes[log]; }
    public bool ClearEventLog(string log) { Log("clear:" + log); return true; }
}

static class TweakTestData
{
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    public static MachineProfile Desktop(params string[] vendors) => new()
    {
        HasBattery = false,
        GpuVendors = vendors.Length == 0 ? new[] { "NVIDIA" } : vendors,
        WindowsBuild = 26100,
        SystemProtectionOn = true,
        HagsSupported = true,
        BitLockerOn = false,
        RamBytes = 16L * 1024 * 1024 * 1024,
        LogicalProcessors = 8,
        SystemDrive = "C:",
        SystemDriveTotalBytes = 500L * 1024 * 1024 * 1024,
        SystemDriveFreeBytes = 200L * 1024 * 1024 * 1024,
        SystemPagefileAllocatedBytes = 4L * 1024 * 1024 * 1024,
        ActivePowerScheme = Balanced,
        HighPerformanceSchemeExists = true,
        UltimatePerformanceSchemeExists = true,
        ActiveInterfaceGuids = new[] { "{11111111-2222-3333-4444-555555555555}" },
        DnsAdapters = new[] { "Ethernet" },
        AmdDisplayIndexes = vendors.Contains("AMD") ? new[] { "0000" } : Array.Empty<string>(),
        PhysicalNetworkIndexes = new[] { "0001" },
        GameExecutables = new[] { "cs2.exe", "FortniteClient-Win64-Shipping.exe", "VALORANT-Win64-Shipping.exe", "javaw.exe", "launcher.exe" },
    };

    public static MachineProfile Notebook() => Desktop("Intel") with { HasBattery = true, PhysicalNetworkIndexes = new[] { "0002" } };

    /// <summary>Estado de partida plausível para um PC limpo.</summary>
    public static FakeMachine Machine(MachineProfile profile)
    {
        var machine = new FakeMachine();
        machine.State[WindowsTweaks.ActivePowerSchemeTarget] = ChangeValue.Of(profile.ActivePowerScheme ?? Balanced, ChangeDataKinds.PowerScheme);
        machine.State[new ChangeTarget(ChangeKind.PowerSetting, CatalogTargets.HibernateLocation)] = ChangeValue.Of("on");
        foreach (var scheme in new[] { profile.ActivePowerScheme ?? Balanced, CatalogTargets.HighPerformanceScheme, CatalogTargets.UltimatePerformanceScheme })
        foreach (var (subgroup, setting) in CatalogTargets.PowerSettings.Values)
            machine.State[new ChangeTarget(ChangeKind.PowerSetting, CatalogTargets.PowerSettingLocation(scheme, subgroup, setting), "AC")] = ChangeValue.Of("600");
        foreach (var adapter in profile.DnsAdapters) machine.State[DnsStateAccessor.TargetFor(adapter)] = DnsStateAccessor.ValueOf(Array.Empty<string>());
        foreach (var service in CatalogTargets.Services) machine.Tools.Services[service] = service == "WaaSMedicSvc" ? 3 : 2;
        foreach (var task in CatalogTargets.ScheduledTasks) machine.Tools.Tasks[task] = true;
        machine.Tools.Features["NetFx3"] = "Disabled";
        machine.Tools.Features["LegacyComponents"] = "Disabled";
        machine.Tools.Features["DirectPlay"] = "Disabled with Payload Removed";
        machine.Tools.Bcd["useplatformclock"] = "Sim";
        return machine;
    }
}
