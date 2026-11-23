using ResetExplode;
using static RestoreTestData;

/// <summary>Catálogo completo na leitura inicial e lista do que o restaurador aceita gravar.</summary>
static class AllowListTests
{
    private const string QuarantineRoot = @"C:\Users\Teste\AppData\Roaming\NexPerformance\quarantine\clean";

    public static void Run(Action<bool, string> check, string root)
    {
        Catalog(check, root);
        Rules(check);
        Engine(check, root);
    }

    private static void Catalog(Action<bool, string> check, string root)
    {
        const string balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        var machine = CatalogTargets.ForMachine(
            new[] { "{11111111-2222-3333-4444-555555555555}" }, new[] { "Ethernet" }, new[] { "0000" }, new[] { "0001" });
        var everything = CatalogTargets.ForBaseline(WindowsTweaks.KnownTargets(new AppSettings()), balanced, machine);
        var kinds = everything.Select(change => change.Target.Kind).ToHashSet();
        check(new[]
              {
                  ChangeKind.RegistryValue, ChangeKind.PolicyValue, ChangeKind.ServiceStartType, ChangeKind.PowerSetting, ChangeKind.PowerScheme,
                  ChangeKind.Dns, ChangeKind.BootSetting, ChangeKind.PagefileSetting, ChangeKind.WindowsFeature, ChangeKind.ScheduledTaskState,
              }.All(kinds.Contains) &&
              everything.Select(change => change.Target.Key).Distinct().Count() == everything.Count,
            "The first-run reading covers every kind of target in the catalog, once each");

        bool Has(ChangeKind kind, string locationEnd, string? name = null) => everything.Any(change =>
            change.Target.Kind == kind && change.Target.Location.EndsWith(locationEnd, StringComparison.OrdinalIgnoreCase) &&
            (name is null || string.Equals(change.Target.Name, name, StringComparison.OrdinalIgnoreCase)));
        check(Has(ChangeKind.PolicyValue, @"WindowsUpdate\AU", "NoAutoUpdate") && Has(ChangeKind.PolicyValue, @"WindowsUpdate", "SetDisableUXWUAccess") &&
              new[] { "wuauserv", "UsoSvc", "WaaSMedicSvc", "DiagTrack", "dmwappushservice", "XboxGipSvc", "NvTelemetryContainer" }
                  .All(service => Has(ChangeKind.ServiceStartType, service)) &&
              Has(ChangeKind.RegistryValue, @"Tasks\Games", "SFIO Priority") && Has(ChangeKind.RegistryValue, @"SystemProfile", "NetworkThrottlingIndex") &&
              Has(ChangeKind.RegistryValue, @"PriorityControl", "Win32PrioritySeparation") && Has(ChangeKind.RegistryValue, @"GraphicsDrivers", "TdrDelay") &&
              Has(ChangeKind.RegistryValue, @"Tcpip\Parameters", "MaxUserPort") && Has(ChangeKind.RegistryValue, @"{11111111-2222-3333-4444-555555555555}", "TcpAckFrequency") &&
              Has(ChangeKind.RegistryValue, @"\0000", "EnableUlps") && Has(ChangeKind.RegistryValue, @"\0001", "PnPCapabilities") &&
              Has(ChangeKind.BootSetting, "{current}", "disabledynamictick") && Has(ChangeKind.BootSetting, "{current}", "useplatformclock") &&
              Has(ChangeKind.WindowsFeature, "DirectPlay") && Has(ChangeKind.WindowsFeature, "NetFx3") && Has(ChangeKind.PagefileSetting, "sistema") &&
              Has(ChangeKind.PowerSetting, "hibernate") && Has(ChangeKind.PowerSetting, balanced + @"\7516b95f-f776-4464-8c53-06167f40cc99\3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", "AC") &&
              Has(ChangeKind.PowerSetting, CatalogTargets.HighPerformanceScheme + @"\501a4d13-42af-4429-9fd1-a8218c268e20\ee12f906-d277-404b-b6da-e5fa1a576df5", "AC") &&
              Has(ChangeKind.ScheduledTaskState, "Consolidator") && Has(ChangeKind.Dns, "Ethernet") &&
              Has(ChangeKind.RegistryValue, @"GameConfigStore", "GameDVR_FSEBehaviorMode") && Has(ChangeKind.PolicyValue, @"GameDVR", "AllowGameDVR"),
            "Windows Update, services, priority, video, network, BCD, features, pagefile, power, tasks and DNS targets are all read first");

        var state = new FakeSystemState();
        var store = new MachineBaselineStore(Path.Combine(root, "allow-baseline"));
        var captured = store.CaptureIfMissing(everything, state, () => new Dictionary<string, string>(), T0, UserSid);
        check(captured.Created && captured.Baseline.Entries.Count == everything.Count && captured.Baseline.Entries.All(entry => entry.Original is not null),
            "The baseline stores an original for the whole catalog");

        var allow = RestoreAllowList.ForApp(QuarantineRoot);
        static ChangeValue Plausible(ChangeTarget target) => target.Kind switch
        {
            ChangeKind.ServiceStartType => ChangeValue.Of("demand", ChangeDataKinds.ServiceStart),
            ChangeKind.PowerScheme => ChangeValue.Of("381b4222-f694-41f0-9685-ff5bb260df2e", ChangeDataKinds.PowerScheme),
            ChangeKind.PowerSetting => target.Location == CatalogTargets.HibernateLocation ? ChangeValue.Of("on") : ChangeValue.Of("600"),
            ChangeKind.Dns => ChangeValue.Of("192.0.2.53", ChangeDataKinds.DnsIpv4),
            ChangeKind.BootSetting => ChangeValue.Missing,
            ChangeKind.PagefileSetting => ChangeValue.Of("automatico"),
            ChangeKind.WindowsFeature => ChangeValue.Of("Disabled"),
            ChangeKind.ScheduledTaskState => ChangeValue.Of("Ready"),
            _ => target.Name is "DirectXUserGlobalSettings" or "MinAnimate" or "MouseSpeed" or "MouseThreshold1" or "MouseThreshold2" or "DragFullWindows" or "FontSmoothing"
                ? ChangeValue.Of("1", ChangeDataKinds.String)
                : target.Name == "UserPreferencesMask" ? ChangeValue.Of("9012038010000000", ChangeDataKinds.Binary) : Dword(1),
        };
        var refused = everything.Select(change => change.Target.ForUser(UserSid))
            .Select(target => (target, reason: allow.Reject(target, Plausible(target)))).Where(item => item.reason is not null).ToArray();
        check(refused.Length == 0,
            "Every target the app can change is on the restore allow-list" + (refused.Length > 0 ? ": " + refused[0].target.Describe() + " " + refused[0].reason : ""));
    }

    private static void Rules(Action<bool, string> check)
    {
        var allow = RestoreAllowList.ForApp(QuarantineRoot);
        bool Allowed(ChangeTarget target, ChangeValue value) => allow.Reject(target, value) is null;
        var user = @"HKEY_USERS\" + UserSid + @"\";

        check(Allowed(new(ChangeKind.RegistryValue, user + @"Software\Microsoft\GameBar", "AutoGameModeEnabled"), Dword(1)) &&
              Allowed(new(ChangeKind.RegistryValue, user + GamePreferenceRestoreService.GpuPreferenceKey, @"C:\Jogos\Jogo\jogo.exe"), ChangeValue.Missing) &&
              Allowed(CatalogTargets.IfeoCpuPriority("cs2.exe"), ChangeValue.Missing) &&
              Allowed(new(ChangeKind.StartupItem, user + @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "Discord"),
                  ChangeValue.Of("020000000000000000000000", ChangeDataKinds.Binary)) &&
              Allowed(new(ChangeKind.FileQuarantine, QuarantineRoot, "0123456789abcdef0123456789abcdef"),
                  ChangeValue.Of(NexCleanQuarantineEngine.StateInPlace, ChangeDataKinds.Quarantine)) &&
              Allowed(new(ChangeKind.Dns, "Wi-Fi"), ChangeValue.Of("", ChangeDataKinds.DnsIpv4)),
            "Targets the app itself produces are accepted, including the exact user hive");

        var rejected = new (ChangeTarget Target, ChangeValue Value, string Why)[]
        {
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Algo", "ImagePath"), ChangeValue.Of(@"C:\x.exe", ChangeDataKinds.String), "service image path"),
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Evil"), ChangeValue.Of("calc.exe", ChangeDataKinds.String), "Run key as plain registry"),
            (new(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware"), Dword(1), "Defender policy"),
            (new(ChangeKind.RegistryValue, user + @"Software\Microsoft\GameBar", "AutoGameModeEnabled"), ChangeValue.Of("abc", ChangeDataKinds.DWord), "malformed DWORD"),
            (new(ChangeKind.ServiceStartType, "WinDefend"), ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart), "unknown service"),
            (new(ChangeKind.ServiceStartType, "wuauserv"), ChangeValue.Of("boot", ChangeDataKinds.ServiceStart), "boot start type"),
            (CatalogTargets.IfeoCpuPriority("vgc.exe"), Dword(3), "anti-cheat IFEO"),
            (new(ChangeKind.IfeoPerfOptions, CatalogTargets.IfeoRoot + @"\jogo.exe", "Debugger"), ChangeValue.Of("cmd.exe", ChangeDataKinds.String), "IFEO debugger"),
            (new(ChangeKind.Dns, "Ethernet"), ChangeValue.Of("evil.example", ChangeDataKinds.DnsIpv4), "non-IPv4 DNS"),
            (new(ChangeKind.FileQuarantine, @"C:\Windows\System32", "0123456789abcdef0123456789abcdef"), ChangeValue.Of(NexCleanQuarantineEngine.StateInPlace), "foreign quarantine root"),
            (new(ChangeKind.BootSetting, "{current}", "testsigning"), ChangeValue.Of("Yes"), "BCD testsigning"),
            (new(ChangeKind.StartupItem, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", "Evil"), ChangeValue.Of("calc.exe", ChangeDataKinds.String), "RunOnce"),
            (new(ChangeKind.Other, "qualquer"), ChangeValue.Of("x"), "Other kind"),
            (new(ChangeKind.RegistryValue, user + @"Software\Microsoft\GameBar" + "\n", "AutoGameModeEnabled"), Dword(1), "control character"),
        };
        var slipped = rejected.Where(item => Allowed(item.Target, item.Value)).Select(item => item.Why).ToArray();
        check(slipped.Length == 0, "Targets and values the app never produces are refused" + (slipped.Length > 0 ? ": " + string.Join(", ", slipped) : ""));
    }

    private static void Engine(Action<bool, string> check, string root)
    {
        var gameMode = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_USERS\" + UserSid + @"\Software\Microsoft\GameBar", "AutoGameModeEnabled");
        var evil = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Algo", "ImagePath");
        var journal = new ChangeJournal(Path.Combine(root, "allow-engine"));
        journal.Append(Applied("gamemode", gameMode, Dword(0), Dword(1), 0));
        journal.Append(Applied("x", evil, ChangeValue.Of(@"C:\malicioso.exe", ChangeDataKinds.String), ChangeValue.Of(@"C:\Windows\servico.exe", ChangeDataKinds.String), 1));
        var state = new FakeSystemState();
        state[gameMode] = Dword(1);
        state[evil] = ChangeValue.Of(@"C:\Windows\servico.exe", ChangeDataKinds.String);
        var result = new RestoreEngine(journal, state, () => T0, RestoreAllowList.ForApp(QuarantineRoot)).Run("teste");
        check(state[gameMode].SameAs(Dword(0)) && state[evil].Data == @"C:\Windows\servico.exe" && !state.Writes.Contains(evil.Key) &&
              result.Rejected.Single().Entry.Target == evil && !result.Succeeded && result.ArchivePath is null &&
              journal.Load().Entries.Any(entry => entry.Target == evil) &&
              result.ToReport().Contains("RECUSADOS — FORA DA LISTA PERMITIDA (1)", StringComparison.Ordinal),
            "A journal entry outside the allow-list is never written, is reported, and stays for inspection while the rest is restored");
    }
}
