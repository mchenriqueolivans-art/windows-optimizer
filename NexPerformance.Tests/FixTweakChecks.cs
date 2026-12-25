using ResetExplode;
using static RestoreTestData;

/// <summary>
/// Correções da auditoria (AJUSTES/BUGS/SEGURANCA) nos ajustes do Windows e no Modo de Jogo. Só simulações:
/// nada aqui altera o Windows, fecha processos ou executa programas.
/// </summary>
static class FixTweakChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        Memory(check);
        WindowsUpdate(check, root);
        Privacy(check, root);
        Hardware(check, root);
        Readers(check, root);
        Cleanup(check);
        GameMode(check);
        Security(check);
    }

    private static ProcessSnapshot Proc(int pid, string name, string? path, int parent = 150, bool window = false, bool? listens = false) =>
        new(pid, name, path, parent, window, 1, 100L << 20)
        {
            Owner = ProcessOwner.CurrentUser, StartTimeUtc = new DateTime(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc).AddSeconds(pid), ListensOnTcp = listens,
        };

    private static GameModePlan PlanFor(IEnumerable<ProcessSnapshot> extra, DetectionState communicators = DetectionState.No, long freeGb = 20) =>
        GameModePlanner.Plan(new GameModeInput
        {
            Processes = new[]
            {
                Proc(150, "explorer.exe", @"C:\Windows\explorer.exe", 0, window: true),
                Proc(9000, "ResetExplode.exe", @"C:\Program Files\BLACK HOLE\ResetExplode.exe", 150, window: true),
                Proc(411, "cs2.exe", @"D:\Steam\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe", 150, window: true),
            }.Concat(extra).ToArray(),
            Game = new GameIdentity("Counter-Strike 2", "Steam", @"D:\Steam\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe", null),
            DefaultBrowserExe = @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            DiscordInCall = DetectionState.No, ObsBusy = DetectionState.No, CommunicatorsInCall = communicators,
            TotalMemoryBytes = 32L << 30, FreeMemoryBytes = freeGb << 30, SelfPid = 9000, CurrentSessionId = 1, WindowsDirectory = @"C:\Windows",
        });

    private static ProcessDecision Decision(GameModePlan plan, int pid) => plan.Decisions.Single(d => d.Process.Pid == pid);

    // --- I9: Modo de Jogo não derruba servidor local, terminal aberto, chamada nem atualização em andamento --------
    private static void GameMode(Action<bool, string> check)
    {
        var plan = PlanFor(new[]
        {
            Proc(801, "node.exe", @"C:\Program Files\nodejs\node.exe", listens: true),
            Proc(802, "python.exe", @"C:\Python312\python.exe", listens: null),
            Proc(803, "node.exe", @"C:\Program Files\nodejs\node.exe", listens: false),
            Proc(810, "WindowsTerminal.exe", @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.21\WindowsTerminal.exe", window: true),
            Proc(811, "pwsh.exe", @"C:\Program Files\PowerShell\7\pwsh.exe", 810),
            Proc(812, "python.exe", @"C:\Python312\python.exe", 811, listens: false),
            Proc(820, "java.exe", @"C:\Java\bin\java.exe", listens: false),
            Proc(821, "conhost.exe", @"C:\Windows\System32\conhost.exe", 820, window: true),
        });
        check(Decision(plan, 801).Action == GameModeAction.Keep && Decision(plan, 802).Action == GameModeAction.Keep &&
              Decision(plan, 803).Action == GameModeAction.Keep && Decision(plan, 803).Rule == GameModeRules.NotListed,
            "Fix I9: listeners, unknown TCP state and standalone Node without confirmed application origin stay open");
        check(Decision(plan, 812).Action == GameModeAction.Keep && Decision(plan, 820).Action == GameModeAction.Keep,
            "Fix I9: a dev runtime attached to a console the user has open (terminal window or visible console) stays open");

        var callers = new[]
        {
            Proc(830, "ms-teams.exe", @"C:\Program Files\WindowsApps\MSTeams_1\ms-teams.exe"),
            Proc(831, "Zoom.exe", @"C:\Users\u\AppData\Roaming\Zoom\bin\Zoom.exe"),
            Proc(832, "WhatsApp.exe", @"C:\Program Files\WindowsApps\WhatsApp\WhatsApp.exe"),
            Proc(833, "Telegram.exe", @"C:\Users\u\AppData\Roaming\Telegram Desktop\Telegram.exe"),
            Proc(834, "Signal.exe", @"C:\Users\u\AppData\Local\Programs\signal-desktop\Signal.exe"),
            Proc(835, "slack.exe", @"C:\Users\u\AppData\Local\slack\slack.exe"),
            Proc(836, "Skype.exe", @"C:\Program Files\Microsoft\Skype\Skype.exe"),
        };
        var lowUnknown = PlanFor(callers, DetectionState.Unknown, freeGb: 2);
        var lowCall = PlanFor(callers, DetectionState.Yes, freeGb: 2);
        var lowIdle = PlanFor(callers, DetectionState.No, freeGb: 2);
        check(callers.All(p => Decision(lowUnknown, p.Pid).Action == GameModeAction.Keep && Decision(lowCall, p.Pid).Action == GameModeAction.Keep) &&
              callers.All(p => Decision(lowIdle, p.Pid).Action == GameModeAction.CloseWindowless),
            "Fix I9: Teams, Zoom, WhatsApp, Telegram, Signal, Slack and Skype stay open in a call or when the call state is unknown");

        var voice = PlanFor(new[]
        {
            Proc(840, "ts3client_win64.exe", @"C:\Program Files\TeamSpeak 3 Client\ts3client_win64.exe", window: true),
            Proc(841, "TeamSpeak.exe", @"C:\Program Files\TeamSpeak\TeamSpeak.exe", window: true),
            Proc(842, "mumble.exe", @"C:\Program Files\Mumble\client\mumble.exe", window: true),
        });
        check(new[] { 840, 841, 842 }.All(pid => Decision(voice, pid).Action == GameModeAction.Keep && Decision(voice, pid).Rule.StartsWith(GameModeRules.ProtectedPrefix)),
            "Fix I9: TeamSpeak and Mumble are protected and never asked to close mid-match");

        var updaters = PlanFor(new[]
        {
            Proc(850, "Squirrel.exe", @"C:\Users\u\AppData\Local\Discord\Squirrel.exe"),
            Proc(851, "Update.exe", @"C:\Users\u\AppData\Local\Discord\Update.exe"),
            Proc(852, "DriverBooster.exe", @"C:\Program Files (x86)\IObit\Driver Booster\DriverBooster.exe", window: true),
            Proc(853, "Update.exe", @"C:\Users\u\AppData\Local\slack\Update.exe", window: true),
        });
        check(Decision(updaters, 850).Action == GameModeAction.Keep && Decision(updaters, 851).Action == GameModeAction.Keep &&
              Decision(updaters, 852) is { Action: GameModeAction.AskToClose, AllowForce: false } &&
              Decision(updaters, 853) is { Action: GameModeAction.AskToClose, AllowForce: false },
            "Fix I9: updaters that may be mid-update (Squirrel, Update.exe, Driver Booster) are only asked to close, never killed");

        check(GameModeDetectionRules.VoiceCall(true, true, null) == DetectionState.Yes && GameModeDetectionRules.VoiceCall(true, false, true) == DetectionState.Unknown &&
              GameModeDetectionRules.VoiceCall(true, false, false) == DetectionState.No && GameModeDetectionRules.VoiceCall(false, null, null) == DetectionState.No,
            "Fix I9: every communicator uses the same call rule as Discord (microphone capture = in call, unclear = unknown)");
        var collected = GameModeInputCollector.Collect(null, new ListSource(), new NoBrowser(), new ThrowingVoice(), new NoStreaming(), 9000, 1, 1, 1, @"C:\Windows");
        check(collected.CommunicatorsInCall == DetectionState.Unknown, "Fix I9: a failed call detection for communicators reads as unknown (they stay open)");
    }

    private sealed class ListSource : IProcessSource { public IReadOnlyList<ProcessSnapshot> Snapshot() => Array.Empty<ProcessSnapshot>(); }
    private sealed class NoBrowser : IDefaultBrowser { public string? ExecutablePath() => null; }
    private sealed class NoStreaming : IStreamingDetector { public DetectionState ObsLiveOrRecording(IReadOnlyList<ProcessSnapshot> processes) => DetectionState.No; }
    private sealed class ThrowingVoice : IVoiceCallDetector
    {
        public DetectionState DiscordInCall(IReadOnlyList<ProcessSnapshot> processes) => DetectionState.No;
        public DetectionState CommunicatorsInCall(IReadOnlyList<ProcessSnapshot> processes) => throw new InvalidOperationException("COM falhou");
    }

    // --- SEGURANCA I3 (steam.exe elevado), Get-VM elevado, M8 (código morto na pasta da Steam, powercfg sem caminho) ----
    private static void Security(Action<bool, string> check)
    {
        var steamPlan = PlanFor(new[] { Proc(700, "steam.exe", @"C:\Program Files (x86)\Steam\steam.exe", window: true) });
        var riotGame = GameModePlanner.Plan(new GameModeInput
        {
            Processes = new[]
            {
                Proc(150, "explorer.exe", @"C:\Windows\explorer.exe", 0, window: true),
                Proc(9000, "ResetExplode.exe", @"C:\Program Files\BLACK HOLE\ResetExplode.exe", 150, window: true),
                Proc(700, "steam.exe", @"C:\Program Files (x86)\Steam\steam.exe"),
            },
            Game = new GameIdentity("VALORANT", "Riot Games", @"C:\Riot Games\VALORANT\live\VALORANT.exe", @"C:\Riot Games\VALORANT\live"),
            DefaultBrowserExe = @"C:\Chrome\chrome.exe", DiscordInCall = DetectionState.No, ObsBusy = DetectionState.No,
            TotalMemoryBytes = 32L << 30, FreeMemoryBytes = 20L << 30, SelfPid = 9000, CurrentSessionId = 1, WindowsDirectory = @"C:\Windows",
        });
        check(Decision(steamPlan, 700).Action == GameModeAction.Keep &&
              Decision(riotGame, 700) is { Action: GameModeAction.AskToClose, AllowForce: false, GracefulExitArgs: null },
            "Fix SEGURANCA I3: another store's Steam only gets WM_CLOSE on its window (no 'steam.exe -shutdown', never forced)");
        var windows = Source("GameModeWindows.cs");
        check(!windows.Contains("\"-shutdown\"", StringComparison.Ordinal) && !windows.Contains("TrustedGracefulExit", StringComparison.Ordinal) &&
              !windows.Contains("Get-VM", StringComparison.Ordinal) && !windows.Contains("powershell.exe", StringComparison.OrdinalIgnoreCase) &&
              windows.Contains(@"root\virtualization\v2", StringComparison.Ordinal) && windows.Contains("Msvm_ComputerSystem", StringComparison.Ordinal),
            "Fix SEGURANCA I3/I2: the elevated app never starts steam.exe or PowerShell; Hyper-V is saved through WMI");
        check(GameModeVmText.HyperVAccepted(0) && GameModeVmText.HyperVAccepted(4096) && !GameModeVmText.HyperVAccepted(32775),
            "Fix Hyper-V: a save request counts only when WMI accepted it (done or job started)");
        var library = Source("GameLibrary.cs");
        var launcher = Source("GameLauncher.cs");
        check(!library.Contains("SetLaunchOptions", StringComparison.Ordinal) && !library.Contains("-shutdown", StringComparison.Ordinal) &&
              !library.Contains("WriteAllText", StringComparison.Ordinal) && !library.Contains("File.Copy", StringComparison.Ordinal) &&
              !launcher.Contains("new ProcessStartInfo(\"powercfg.exe\"", StringComparison.Ordinal),
            "Fix SEGURANCA M8: no code writes into the Steam folder, and every powercfg runs by its System32 path");
        var tweaks = Source("WindowsTweaks.cs");
        check(PowerCommands.SetActive("8C5E7FDA-E8BF-4A96-9A85-A6E23A8C635C").SequenceEqual(new[] { "/setactive", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" }) &&
              Throws(() => PowerCommands.SetActive("381b4222-f694-41f0-9685-ff5bb260df2e /hibernate off")) &&
              !tweaks.Contains("PowerCfg($\"/setactive {prev}\")", StringComparison.Ordinal) && tweaks.Contains("PowerCommands.SetActive(prev)", StringComparison.Ordinal),
            "Fix SEGURANCA M2: a power plan read from settings.json must be a bare GUID and goes to powercfg as a separate argument");
    }

    private sealed class FakeServiceControl : IServiceControl
    {
        public Dictionary<string, bool> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> RefuseStop { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Log { get; } = new();
        public bool? IsRunning(string service) => Running.TryGetValue(service, out var running) ? running : null;
        public bool Stop(string service) { Log.Add("stop:" + service); if (RefuseStop.Contains(service)) return false; Running[service] = false; return true; }
        public bool Start(string service) { Log.Add("start:" + service); Running[service] = true; return true; }
    }

    // --- cache do Windows Update com wuauserv e BITS parados; pasta Logs sem redirecionamento ----------------
    private static void Cleanup(Action<bool, string> check)
    {
        var services = new FakeServiceControl { Running = { ["wuauserv"] = true, ["BITS"] = true } };
        var deletedWhile = new List<string>();
        var summary = UpdateCacheCleanup.Run(services, () =>
        {
            deletedWhile.Add($"wuauserv={services.Running["wuauserv"]},BITS={services.Running["BITS"]}");
            return new CleanupSummary(3, 100, 0);
        });
        check(summary.Files == 3 && deletedWhile.SequenceEqual(new[] { "wuauserv=False,BITS=False" }) &&
              services.Log.SequenceEqual(new[] { "stop:wuauserv", "stop:BITS", "start:BITS", "start:wuauserv" }),
            "Fix WU cache: wuauserv and BITS are stopped before the download cache is cleared and started again afterwards");
        var idle = new FakeServiceControl { Running = { ["wuauserv"] = false, ["BITS"] = true } };
        UpdateCacheCleanup.Run(idle, () => new CleanupSummary(0, 0, 0));
        check(idle.Log.SequenceEqual(new[] { "stop:BITS", "start:BITS" }), "Fix WU cache: a service that was already stopped is not started");
        var stuck = new FakeServiceControl { Running = { ["wuauserv"] = true, ["BITS"] = true }, RefuseStop = { "BITS" } };
        var called = false;
        var refused = UpdateCacheCleanup.Run(stuck, () => { called = true; return new CleanupSummary(1, 1, 0); });
        check(!called && refused.Files == 0 && refused.Failures == 1 && refused.Detail!.Contains("BITS") && stuck.Running["wuauserv"],
            "Fix WU cache: if a service does not stop, nothing is deleted and the stopped one is started again");

        // A pasta dos logs é a da API protegida (ProtectedFolders.Ensure, conferida em FixSecurityChecks C2); a guarda
        // provisória que só os testes usavam foi removida (REVISAO-FINAL: testava código morto).
        check(Source("WindowsTweakSystem.cs").Contains("ProtectedFolders.EnsureLogsFolder()", StringComparison.Ordinal) &&
              !Source("UpdateCacheCleanup.cs").Contains("LogsFolderGuard", StringComparison.Ordinal),
            "Fix Logs folder: the event-log copies use the protected folder API (junction-checked Ensure), not a test-only guard");
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (InvalidOperationException) { return true; }
    }

    // --- BUGS 3 (lado dos leitores) e BUGS 9: leitura que falha lança; BCD só volta sem BitLocker -----------
    private static void Readers(Action<bool, string> check, string root)
    {
        const string system32 = @"C:\Windows\System32";
        var tools = new FakeTools();
        tools.Features["NetFx3"] = "Disabled";
        var features = new WindowsFeatureAccessor(tools.Run, system32);
        var busyDism = new WindowsFeatureAccessor((_, _) => new ProcessResult(1726, "Error: 1726\r\nThe remote procedure call failed."), system32);
        check(features.Read(WindowsFeatureAccessor.TargetFor("DirectPlay")) is { Exists: false } &&
              Throws(() => busyDism.Read(WindowsFeatureAccessor.TargetFor("NetFx3"))),
            "Fix BUGS 3: DISM 'unknown feature' reads as missing, any other DISM failure throws (never a fake 'missing')");

        var task = CatalogTargets.ScheduledTasks[0];
        ProcessResult Fails(System.Diagnostics.ProcessStartInfo _, TimeSpan __) => new(1, "ERRO: acesso negado.");
        check(Throws(() => new ScheduledTaskAccessor(Fails, system32).Read(ScheduledTaskAccessor.TargetFor(task))) &&
              Throws(() => new ScheduledTaskAccessor(Fails, system32, _ => true).Read(ScheduledTaskAccessor.TargetFor(task))) &&
              Throws(() => new ScheduledTaskAccessor(Fails, system32, _ => null).Read(ScheduledTaskAccessor.TargetFor(task))) &&
              new ScheduledTaskAccessor(Fails, system32, _ => false).Read(ScheduledTaskAccessor.TargetFor(task)) is { Exists: false },
            "Fix BUGS 3: a schtasks failure is 'missing' only when the task is confirmed absent; otherwise the read throws");

        const string sid = "S-1-5-21-1111-2222-3333-1001";
        var userValue = @"HKEY_USERS\" + sid + @"\Software\Microsoft\GameBar";
        check(Throws(() => RegistryReadRules.RequireLoadedHive(userValue, _ => false)) &&
              RegistryReadRules.RequireLoadedHive(userValue, s => s == sid) is null &&
              RegistryReadRules.RequireLoadedHive(@"HKEY_LOCAL_MACHINE\SOFTWARE\X", _ => false) is null &&
              Source("WindowsStateAccessors.cs").Contains("RegistryReadRules.RequireLoadedHive", StringComparison.Ordinal),
            "Fix BUGS 3: a value under another user's hive that is not loaded is a read failure, not 'kept by the user'");
        check(PowerCommands.HibernateState(0, null) == "off" && PowerCommands.HibernateState(1, null) == "on" && PowerCommands.HibernateState(null, 1) == "on" &&
              Throws(() => PowerCommands.HibernateState(null, null)) &&
              PowerCommands.ActiveScheme("381B4222-F694-41F0-9685-FF5BB260DF2E") == "381b4222-f694-41f0-9685-ff5bb260df2e" &&
              Throws(() => PowerCommands.ActiveScheme(null)) && Throws(() => PowerCommands.ActiveScheme("lixo")),
            "Fix BUGS 3: unreadable hibernation or active power plan throws instead of reading as 'on' or missing");

        // BCD: a restauração confere o BitLocker como a aplicação.
        var bcdTools = new FakeTools();
        bcdTools.Bcd["disabledynamictick"] = "Sim";
        var dynamicTick = BootSettingAccessor.TargetFor("disabledynamictick");
        var locked = new BootSettingAccessor(bcdTools.Run, system32, () => true);
        var unknown = new BootSettingAccessor(bcdTools.Run, system32, () => null);
        var noProbe = new BootSettingAccessor(bcdTools.Run, system32);
        var before = bcdTools.Calls.Count;
        check(Throws(() => locked.Write(dynamicTick, ChangeValue.Missing)) && Throws(() => unknown.Write(dynamicTick, ChangeValue.Missing)) &&
              Throws(() => noProbe.Write(dynamicTick, ChangeValue.Missing)) && bcdTools.Calls.Count == before &&
              bcdTools.Bcd.ContainsKey("disabledynamictick"),
            "Fix BUGS 9: the BCD writer refuses (without running bcdedit) while BitLocker is on or unconfirmed");
        var journal = new ChangeJournal(Path.Combine(root, "fix-bcd-bitlocker"));
        journal.Append(new[] { Applied("boot", dynamicTick, ChangeValue.Missing, ChangeValue.Of("Yes")) });
        var accessor = new CompositeStateAccessor().Register(ChangeKind.BootSetting, locked);
        var restore = new RestoreEngine(journal, accessor, () => T0, RestoreAllowList.ForApp(Path.Combine(root, "fix-bcd-q"))).Run("teste");
        check(!restore.Succeeded && restore.Failed.Count == 1 && restore.Failed[0].Detail.Contains("BitLocker") &&
              journal.Load().Entries.Any(e => e.Target.Key == dynamicTick.Key) && bcdTools.Bcd.ContainsKey("disabledynamictick"),
            "Fix BUGS 9: with BitLocker on, the BCD entry stays in the journal for a later restore and is reported");
        var open = new BootSettingAccessor(bcdTools.Run, system32, () => false);
        open.Write(dynamicTick, ChangeValue.Missing);
        check(!bcdTools.Bcd.ContainsKey("disabledynamictick"), "Fix BUGS 9: with BitLocker confirmed off, the BCD value is restored");
    }

    // --- I6 pagefile, I7 ULPS, energia de notebook, powercfg, TDR, TCP, Wake-on-LAN, Game Bar ------------------
    private static void Hardware(Action<bool, string> check, string root)
    {
        const long gb = 1024L * 1024 * 1024;
        var desktop = TweakTestData.Desktop();
        check(PagefilePlanner.SizesFor(8 * gb) == (8192, 24576) && PagefilePlanner.SizesFor(16 * gb) == (16384, 49152) &&
              PagefilePlanner.SizesFor(4 * gb) == (4096, 16384),
            "Fix I6: pagefile initial = RAM and maximum = max(3x RAM, 16 GB), so the commit limit can still grow");
        var plan = PagefilePlanner.Plan(PagefileValue.Auto, desktop);
        var capped = PagefilePlanner.Plan(PagefileValue.Auto, desktop with
        {
            RamBytes = 16 * gb, SystemDriveTotalBytes = 200 * gb, SystemDriveFreeBytes = 60 * gb, SystemPagefileAllocatedBytes = 0,
        });
        var tight = PagefilePlanner.Plan(PagefileValue.Auto, desktop with
        {
            SystemDriveTotalBytes = 100 * gb, SystemDriveFreeBytes = 25 * gb, SystemPagefileAllocatedBytes = 0,
        });
        // 200 GB, 60 GB livres: 15% = 30 GB; cabem 30 GB de paginação → máximo 30720 MB (menor que 48 GB), inicial 16 GB.
        check(plan.Desired!.Serialize() == @"manual|C:\pagefile.sys=16384-49152" &&
              capped.Desired!.Serialize() == @"manual|C:\pagefile.sys=16384-30720" && tight.Desired is null && tight.Skip!.Contains("15%"),
            "Fix I6: the 15% free-space guard still holds (it caps the maximum, and skips when even the initial size does not fit)");
        check(PagefileValue.Parse(plan.Desired.Serialize()).Entries.Single().MaximumMb > PagefileValue.Parse(plan.Desired.Serialize()).Entries.Single().InitialMb,
            "Fix I6: the pagefile is never fixed at a single size and never removed");

        // Só vídeo integrado (dono, 14 Dez 2026: 5600GT com CPU alta e mouse engasgando): versão leve.
        check(IntegratedGraphics.Only(new[] { "AMD Radeon(TM) Graphics" }) && IntegratedGraphics.Only(new[] { "Intel(R) UHD Graphics 770", "Microsoft Basic Render Driver" })
              && IntegratedGraphics.Only(new[] { "AMD Radeon 780M Graphics" }) && IntegratedGraphics.Only(new[] { "AMD Radeon(TM) Vega 8 Graphics" })
              && !IntegratedGraphics.Only(new[] { "AMD Radeon(TM) Graphics", "NVIDIA GeForce RTX 4060" })
              && !IntegratedGraphics.Only(new[] { "AMD Radeon RX 7600" }) && !IntegratedGraphics.Only(new[] { "Intel(R) Arc(TM) A750 Graphics" })
              && !IntegratedGraphics.Only(Array.Empty<string>()) && !IntegratedGraphics.Only(new[] { "Microsoft Basic Render Driver" })
              // APUs que ficavam de fora (14 Dez 2026)
              && IntegratedGraphics.Only(new[] { "Radeon RX Vega 11 Graphics" }) && IntegratedGraphics.Only(new[] { "AMD Radeon(TM) RX Vega 10 Graphics" })
              && IntegratedGraphics.Only(new[] { "AMD Radeon R7 Graphics" }) && IntegratedGraphics.Only(new[] { "AMD Radeon(TM) R5 Graphics" })
              && IntegratedGraphics.Only(new[] { "AMD Radeon(TM) 8060S Graphics" }) && IntegratedGraphics.Only(new[] { "Intel(R) Graphics" })
              && IntegratedGraphics.Only(new[] { "Intel(R) Arc(TM) Graphics" }) && IntegratedGraphics.Only(new[] { "Intel(R) Arc(TM) 140V GPU (16GB)" })
              && IntegratedGraphics.Only(new[] { "Intel(R) Arc(TM) B390 GPU" }) && IntegratedGraphics.Only(new[] { "AMD Radeon HD 8670D" })
              && IntegratedGraphics.Only(new[] { "AMD Radeon (TM) R7 Graphics" }) && IntegratedGraphics.Only(new[] { "Intel(R) Iris(R) Xe Graphics" })
              && !IntegratedGraphics.Only(new[] { "Intel(R) Iris(R) Xe Graphics", "Intel(R) Iris(R) Xe MAX Graphics" })
              && !IntegratedGraphics.Only(new[] { "AMD Radeon HD 7750" }) && !IntegratedGraphics.Only(new[] { "AMD Radeon HD 8670M" })
              && !IntegratedGraphics.Only(new[] { "Intel(R) Arc(TM) B570 Graphics" })
              // placas separadas continuam com o pacote completo
              && !IntegratedGraphics.Only(new[] { "Radeon RX Vega 56 Graphics" }) && !IntegratedGraphics.Only(new[] { "Radeon RX Vega" })
              && !IntegratedGraphics.Only(new[] { "AMD Radeon R7 200 Series" }) && !IntegratedGraphics.Only(new[] { "AMD Radeon R7 250" })
              && !IntegratedGraphics.Only(new[] { "Intel(R) Arc(TM) B580 Graphics" }) && !IntegratedGraphics.Only(new[] { "Intel(R) Arc(TM) A370M Graphics" })
              && !IntegratedGraphics.Only(new[] { "AMD Radeon RX 6500 XT" }) && !IntegratedGraphics.Only(new[] { "Intel(R) Graphics", "NVIDIA GeForce RTX 3050 Laptop GPU" }),
            "Integrated-only graphics is detected by adapter name (Radeon Graphics / 780M / Vega, Intel UHD/Iris), never with a discrete card");
        var apu = TweakTestData.Desktop("AMD") with { GpuNames = new[] { "AMD Radeon(TM) Graphics" } };
        var dedicated = TweakTestData.Desktop("NVIDIA") with { GpuNames = new[] { "NVIDIA GeForce RTX 3060" } };
        TweakItem ItemOf(MachineProfile m, string id) =>
            TweakCatalog.All(m).SelectMany(st => st.Items).First(i => i.Id == id || i.Id.StartsWith(id, StringComparison.Ordinal));
        var lightIds = new[] { "disabledynamictick", "timer-global", "mmcss-nolazy" };
        check(lightIds.All(id => ItemOf(apu, id).Precondition(apu) == IntegratedGraphics.SkipReason)
              && lightIds.All(id => ItemOf(dedicated, id).Precondition(dedicated) != IntegratedGraphics.SkipReason)
              && ItemOf(apu, "plano-desempenho").Title == "Plano Alto desempenho" && ItemOf(dedicated, "plano-desempenho").Title == "Plano Desempenho máximo",
            "Integrated-only PC gets the light package: no dynamic-tick/global-timer/no-lazy MMCSS, High performance instead of Ultimate");
        var apuGame = apu with { GameExecutables = new[] { "cs2.exe" } };
        check(ItemOf(apuGame, "prioridade-cs2.exe").Precondition(apuGame) == IntegratedGraphics.SkipReason
              && ItemOf(dedicated with { GameExecutables = new[] { "cs2.exe" } }, "prioridade-cs2.exe").Precondition(dedicated) is null,
            "Integrated-only PC does not force High priority on games");

        var amdDesktop = TweakTestData.Desktop("AMD");
        var amdItem = TweakCatalog.Finish(amdDesktop).Single(s => s.Id == "2.4").Items.Single(i => i.Id == "amd-ulps");
        var twoAmd = amdDesktop with { AmdDisplayIndexes = new[] { "0000", "0001" } };
        var twoAmdItem = TweakCatalog.Finish(twoAmd).Single(s => s.Id == "2.4").Items.Single(i => i.Id == "amd-ulps");
        var amdLaptop = twoAmd with { HasBattery = true };
        var laptopItem = TweakCatalog.Finish(amdLaptop).Single(s => s.Id == "2.4").Items.Single(i => i.Id == "amd-ulps");
        check(amdItem.Precondition(amdDesktop) is not null && twoAmdItem.Precondition(twoAmd) is null && laptopItem.Precondition(amdLaptop) is not null,
            "Fix I7: AMD ULPS is only turned off on a desktop with two or more AMD GPUs (never on a notebook or a single GPU)");

        var laptop = TweakTestData.Notebook();
        var power = TweakCatalog.Prepare(laptop).Single(s => s.Id == "1.8").Items;
        check(power.Single(i => i.Id == "tela-nunca").Precondition(laptop) is not null && power.Single(i => i.Id == "suspensao-nunca").Precondition(laptop) is not null &&
              power.Single(i => i.Id == "tela-nunca").Precondition(desktop) is null,
            "Fix notebook: screen and sleep are never set to 'never' on a notebook, not even on AC");

        check(PowerCommands.SetIndex("381b4222-f694-41f0-9685-ff5bb260df2e", "7516b95f-f776-4464-8c53-06167f40cc99", "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", dc: false, 0)
                  .Select(args => string.Join(' ', args)).SequenceEqual(new[]
                  {
                      "/setacvalueindex 381b4222-f694-41f0-9685-ff5bb260df2e 7516b95f-f776-4464-8c53-06167f40cc99 3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e 0",
                      "/setactive SCHEME_CURRENT",
                  }),
            "Fix powercfg: a power index change is followed by /setactive SCHEME_CURRENT so it takes effect at once");
        check(PowerCommands.Hibernate("on", hiberFileType: 1).Select(args => string.Join(' ', args)).SequenceEqual(new[] { "/hibernate on", "/hibernate /type reduced" }) &&
              PowerCommands.Hibernate("on", hiberFileType: 2).Select(args => string.Join(' ', args)).SequenceEqual(new[] { "/hibernate on", "/hibernate /type full" }) &&
              PowerCommands.Hibernate("on", hiberFileType: null).Select(args => string.Join(' ', args)).SequenceEqual(new[] { "/hibernate on" }) &&
              PowerCommands.Hibernate("off", hiberFileType: 1).Select(args => string.Join(' ', args)).SequenceEqual(new[] { "/hibernate off" }),
            "Fix hibernation: turning it back on also restores the hibernation file type (reduced or full)");
        var accessors = Source("WindowsStateAccessors.cs");
        check(accessors.Contains("PowerCommands.SetIndex", StringComparison.Ordinal) && accessors.Contains("PowerCommands.Hibernate", StringComparison.Ordinal),
            "Fix powercfg: the real power accessor uses those command plans");

        var finish = TweakCatalog.Finish(desktop);
        var tdr = finish.Single(s => s.Id == "2.4").Items.Single(i => i.Id == "tdr");
        var tdrValues = tdr.Desired!(TweakSimulation.Context(desktop)).Values;
        check(tdrValues.All(v => int.Parse(v.Value.Data!) <= 5) && tdrValues.Any(v => v.Target.Name == "TdrDelay"),
            "Fix TDR: a GPU hang freezes the screen at most 5 s before Windows recovers it");
        var names = AllTargets(desktop).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        check(!names.Contains("TCPNoDelay") && !names.Contains("TcpDelAckTicks") && !names.Contains("MaxUserPort") && names.Contains("TcpAckFrequency") &&
              names.Contains("UseNexusForGameBarEnabled"),
            "Fix TCP/Game Bar: values ignored since Vista are gone, and the Game Bar is fully off (the Xbox button and Win+G no longer open it)");

        var wol = desktop with { PhysicalNetworkIndexes = new[] { "0001", "0002" }, WakeOnLanNetworkIndexes = new[] { "0002" } };
        var nicTargets = TweakCatalog.Finish(wol).Single(s => s.Id == "2.5").Items.Single(i => i.Id == "placa-de-rede").Targets;
        var allWol = desktop with { WakeOnLanNetworkIndexes = desktop.PhysicalNetworkIndexes };
        var allWolItem = TweakCatalog.Finish(allWol).Single(s => s.Id == "2.5").Items.Single(i => i.Id == "placa-de-rede");
        check(nicTargets.Select(t => t.Location).SequenceEqual(new[] { CatalogTargets.NetworkClass + @"\0001" }) && allWolItem.Precondition(allWol)!.Contains("Wake-on-LAN"),
            "Fix Wake-on-LAN: network adapters with Wake-on-LAN enabled keep their power settings");
        _ = root;
    }

    private static IReadOnlyList<ChangeTarget> AllTargets(MachineProfile profile) =>
        TweakCatalog.All(profile).SelectMany(step => step.PlannedChanges()).Select(change => change.Target).ToArray();

    private static ItemOutcome RunItem(MachineProfile profile, string stepId, string itemId, FakeMachine machine, string root, string name)
    {
        var step = TweakCatalog.All(profile).Single(s => s.Id == stepId);
        var journal = new ChangeJournal(Path.Combine(root, name));
        var context = new TweakContext(machine.Accessor, new ChangeRecorder(journal, machine.Accessor, () => T0, UserSid), profile, new FakeTweakSystem(), () => T0);
        return TweakRunner.RunStep(step, context).Single(o => o.ItemId == itemId);
    }

    // --- I4, I5, telemetria, Copilot/Bing, tarefas do 24H2 ------------------------------------------------
    private static void Privacy(Action<bool, string> check, string root)
    {
        var w11 = TweakTestData.Desktop();
        var targets = AllTargets(w11);
        check(!targets.Any(t => t.Name == "LetAppsRunInBackground") &&
              targets.Any(t => t.Name == "GlobalUserDisabled" && t.Location.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.Ordinal)),
            "Fix I4: background apps are turned off only in the user's own preference, never by the machine-wide Force Deny policy");
        check(!targets.Any(t => t.Location.Contains("FirewallPolicy", StringComparison.OrdinalIgnoreCase)) &&
              TweakCatalog.Prepare(w11).Single(s => s.Id == "1.7").Items.All(i => i.Id != "firewall-avisos"),
            "Fix I5: firewall notifications stay on (a new program that listens still gets the 'Allow' prompt)");
        check(TweakSafety.Forbidden(new ChangeTarget(ChangeKind.RegistryValue,
                  @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile", "DisableNotifications")) is not null &&
              TweakSafety.Forbidden(new ChangeTarget(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground")) is not null,
            "Fix I4/I5: the safety guard now refuses firewall-notification and machine-wide background-app targets");

        var manufacturer = w11 with { AmdSurveyVerified = true, EdgeInstalled = true };
        var amd = TweakTestData.Machine(manufacturer);
        var edge = new ChangeTarget(ChangeKind.PolicyValue, CatalogTargets.EdgePolicy, "StartupBoostEnabled");
        amd.State[edge] = ChangeValue.Of("1", ChangeDataKinds.DWord);
        RunItem(w11, "1.6", "servico-aueplauncher", amd, root, "unverified-amd");
        check(amd.Tools.Services["AUEPLauncher"] == 2, "Unverified AMD program stays automatic");
        RunItem(manufacturer, "1.6", "servico-aueplauncher", amd, root, "verified-amd");
        check(amd.Tools.Services["AUEPLauncher"] == 4 && amd.State[edge].Data == "1", "Only confirmed AMD survey disabled and explicit Edge policy preserved");
        amd.State[edge] = ChangeValue.Missing;
        RunItem(manufacturer, "1.6", "edge-boost", amd, root, "edge-boost");
        check(amd.State[edge].Data == "0", "Existing Edge install gets startup boost disabled");
        var verified = w11 with { IntelAgentVerified = true, CoworkVerified = true, AppleTaskVerified = true };
        var services = TweakTestData.Machine(verified);
        RunItem(w11, "1.6", "servico-inteltelemetryagent", services, root, "unverified-intel");
        check(services.Tools.Services["IntelTelemetryAgent"] == 2, "Unknown Intel service is preserved");
        RunItem(verified, "1.6", "servico-inteltelemetryagent", services, root, "verified-intel");
        RunItem(verified, "1.6", "servico-coworkvmservice", services, root, "verified-cowork");
        check(services.Tools.Services["IntelTelemetryAgent"] == 4 && services.Tools.Services["CoworkVMService"] == 3 &&
            !CatalogTargets.Services.Contains("dptftcs"), "Only the dedicated Intel agent is disabled, Claude is manual");
        var state = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\" + CatalogTargets.StoreState + CatalogTargets.AppleTask, "State");
        foreach (var initial in new[] { "0", "1", "2", "3", "4" })
        {
            services.State[state] = ChangeValue.Of(initial, ChangeDataKinds.DWord);
            RunItem(verified, "1.6", "apple-devices", services, root, "apple-start-" + initial);
            check(services.State[state].Data == (initial == "2" ? "1" : initial), "Apple task respects state " + initial);
        }
        var telemetry = new ChangeTarget(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
        var enterprise = TweakTestData.Machine(w11);
        enterprise.State[telemetry] = ChangeValue.Of("0", ChangeDataKinds.DWord);
        var kept = RunItem(w11, "1.6", "telemetria", enterprise, root, "fix-telemetry-0");
        var full = TweakTestData.Machine(w11);
        full.State[telemetry] = ChangeValue.Of("3", ChangeDataKinds.DWord);
        var lowered = RunItem(w11, "1.6", "telemetria", full, root, "fix-telemetry-3");
        var missing = RunItem(w11, "1.6", "telemetria", TweakTestData.Machine(w11), root, "fix-telemetry-missing");
        check(kept.Kind == ItemOutcomeKind.AlreadySet && enterprise.State[telemetry].Data == "0" &&
              lowered.Kind == ItemOutcomeKind.Applied && full.State[telemetry].Data == "1" && missing.Kind == ItemOutcomeKind.Applied,
            "Fix telemetry: a stricter value (0) is never raised; only a higher or missing value becomes 1");

        var w10 = w11 with { WindowsBuild = 19045 };
        var w11Prepare = TweakCatalog.Prepare(w11).Single(s => s.Id == "1.6");
        check(w11Prepare.Items.Single(i => i.Id == "copilot").Precondition(w11) is not null &&
              w11Prepare.Items.Single(i => i.Id == "bing").Precondition(w11) is not null &&
              w11Prepare.Items.Single(i => i.Id == "bing").Precondition(w10) is null &&
              w11Prepare.Items.Single(i => i.Id == "copilot").Precondition(w11 with { WindowsBuild = 22631 }) is null &&
              w11Prepare.Items.Single(i => i.Id == "busca").Targets.Select(t => t.Name).SequenceEqual(new[] { "DisableSearchBoxSuggestions" }),
            "Fix Copilot/Bing: values that do nothing on 24H2 are skipped there; Bing only on Windows 10, Copilot only before 24H2");

        check(CatalogTargets.ScheduledTasks.Contains(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp") &&
              TweakCatalog.Prepare(w11).Single(s => s.Id == "1.6").Items.Count(i => i.Targets.Any(t => t.Kind == ChangeKind.ScheduledTaskState)) == CatalogTargets.ScheduledTasks.Count,
            "Fix tasks: the 24H2 'Compatibility Appraiser Exp' task is in the list (missing tasks are skipped)");
        var noUpdater = TweakTestData.Machine(w11);
        noUpdater.Tools.Tasks.Remove(@"\Microsoft\Windows\Application Experience\ProgramDataUpdater");
        noUpdater.Accessor.Register(ChangeKind.ScheduledTaskState,
            new ScheduledTaskAccessor(noUpdater.Tools.Run, FakeMachine.SystemDirectory, task => noUpdater.Tools.Tasks.ContainsKey(task)));
        var skipped = RunItem(w11, "1.6", "tarefa-programdataupdater", noUpdater, root, "fix-task-missing");
        check(skipped.Kind == ItemOutcomeKind.Skipped,
            "Fix tasks: a task that does not exist on this Windows (ProgramDataUpdater on 24H2) is skipped, not failed");
    }

    private const string WuPolicies = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";

    /// <summary>Serviços em memória com o atraso do início automático (o FakeTools não guarda o "delayed").</summary>
    private sealed class FakeServices
    {
        public Dictionary<string, ServiceStartConfig> Configs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ServiceStartTypeAccessor Accessor() => new(name => Configs.GetValueOrDefault(name), info =>
        {
            var args = info.ArgumentList.ToArray();
            if (Refused.Contains(args[1])) return 5;
            Configs[args[1]] = args[3] switch
            {
                "auto" => new ServiceStartConfig(2, false), "delayed-auto" => new ServiceStartConfig(2, true),
                "demand" => new ServiceStartConfig(3, false), "disabled" => new ServiceStartConfig(4, false),
                _ => throw new InvalidOperationException(),
            };
            return 0;
        });
    }

    private static (CompositeStateAccessor Accessor, FakeSystemState State, FakeServices Services) WuMachine()
    {
        var state = new FakeSystemState();
        var services = new FakeServices();
        var accessor = new CompositeStateAccessor()
            .Register(ChangeKind.RegistryValue, state).Register(ChangeKind.PolicyValue, state)
            .Register(ChangeKind.ServiceStartType, services.Accessor());
        return (accessor, state, services);
    }

    // --- I2 / I3: Windows Update sem quebrar Store, Xbox, Game Pass e Defender; Religar volta ao padrão --------
    private static void WindowsUpdate(Action<bool, string> check, string root)
    {
        var desktop = TweakTestData.Desktop();
        var step = TweakCatalog.Prepare(desktop).Single(s => s.Id == "1.11");
        var targets = step.PlannedChanges().Select(change => change.Target).ToArray();
        check(targets.Where(t => t.Kind == ChangeKind.ServiceStartType).Select(t => t.Location).SequenceEqual(new[] { "wuauserv" }) &&
              targets.Where(t => t.Kind == ChangeKind.PolicyValue).Select(t => t.Name).OrderBy(n => n).SequenceEqual(new[] { "AUOptions", "NoAutoUpdate" }) &&
              TweakCatalog.All(desktop).SelectMany(s => s.PlannedChanges()).All(change =>
                  change.Target.Name is not ("DoNotConnectToWindowsUpdateInternetLocations" or "SetDisableUXWUAccess") &&
                  !(change.Target.Kind == ChangeKind.ServiceStartType && change.Target.Location is "UsoSvc" or "WaaSMedicSvc")),
            "Fix I2: step 1.11 blocks automatic updates only by policy (NoAutoUpdate, AUOptions) and never disables UsoSvc or WaaSMedicSvc");

        var (accessor, state, services) = WuMachine();
        services.Configs["wuauserv"] = new ServiceStartConfig(4, false); // desligado por outro otimizador
        var journal = new ChangeJournal(Path.Combine(root, "fix-wu-block"));
        var context = new TweakContext(accessor, new ChangeRecorder(journal, accessor, () => T0, UserSid), desktop, new FakeTweakSystem(), () => T0);
        var outcomes = TweakRunner.RunStep(step, context);
        check(outcomes.All(o => o.Kind == ItemOutcomeKind.Applied) && services.Configs["wuauserv"].Start == 3 &&
              state[new ChangeTarget(ChangeKind.PolicyValue, WuPolicies + @"\AU", "NoAutoUpdate")].Data == "1" &&
              state[new ChangeTarget(ChangeKind.PolicyValue, WuPolicies + @"\AU", "AUOptions")].Data == "1",
            "Fix I2: the update service stays (or goes back to) Manual so the Store, Xbox app, Game Pass and Defender definitions keep working");
        var allow = RestoreAllowList.ForApp(Path.Combine(root, "fix-wu-quarantine"));
        check(allow.Reject(new ChangeTarget(ChangeKind.PolicyValue, WuPolicies, "DoNotConnectToWindowsUpdateInternetLocations"), ChangeValue.Missing) is null &&
              allow.Reject(new ChangeTarget(ChangeKind.ServiceStartType, "UsoSvc"), ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart)) is null,
            "Fix I2: journals written by older versions (UsoSvc, extra policies) can still be restored");

        // Religar num PC que outro otimizador já tinha travado.
        var (machine, values, configs) = WuMachine();
        configs.Configs["wuauserv"] = new ServiceStartConfig(4, false);
        configs.Configs["UsoSvc"] = new ServiceStartConfig(4, false);
        configs.Configs["WaaSMedicSvc"] = new ServiceStartConfig(4, false);
        var pause = new ChangeTarget(ChangeKind.RegistryValue, WindowsUpdateReenable.UxSettings, "PauseUpdatesExpiryTime");
        var pauseQuality = new ChangeTarget(ChangeKind.RegistryValue, WindowsUpdateReenable.UxSettings, "PauseQualityUpdatesStartTime");
        values[pause] = ChangeValue.Of("2036-01-01T00:00:00Z", ChangeDataKinds.String);
        values[pauseQuality] = ChangeValue.Of("2026-11-01T00:00:00Z", ChangeDataKinds.String);
        var noAuto = new ChangeTarget(ChangeKind.PolicyValue, WuPolicies + @"\AU", "NoAutoUpdate");
        var foreign = new ChangeTarget(ChangeKind.PolicyValue, WuPolicies, "ExcludeWUDriversInQualityUpdate");
        values[noAuto] = ChangeValue.Of("1", ChangeDataKinds.DWord);
        values[foreign] = ChangeValue.Of("1", ChangeDataKinds.DWord);
        IReadOnlyList<string> Names(string location) => location.Equals(WuPolicies, StringComparison.OrdinalIgnoreCase)
            ? new[] { "ExcludeWUDriversInQualityUpdate" }
            : location.Equals(WuPolicies + @"\AU", StringComparison.OrdinalIgnoreCase) ? new[] { "NoAutoUpdate" } : Array.Empty<string>();
        var religarJournal = new ChangeJournal(Path.Combine(root, "fix-wu-religar"));
        var reenabled = WindowsUpdateReenable.Run(machine, new ChangeRecorder(religarJournal, machine, () => T0, UserSid), Names);
        check(configs.Configs["wuauserv"] is { Start: 3 } && configs.Configs["UsoSvc"] is { Start: 2, DelayedAutoStart: true } &&
              configs.Configs["WaaSMedicSvc"] is { Start: 3 } && !values[pause].Exists && !values[pauseQuality].Exists && !values[noAuto].Exists &&
              values[foreign].Exists && reenabled.Failed.Count == 0,
            "Fix I3: Religar sets Windows defaults (wuauserv Manual, UsoSvc delayed-auto, WaaSMedicSvc Manual), clears the pause and removes the app's policies");
        check(reenabled.ForeignPolicies.SequenceEqual(new[] { WuPolicies + @"\ExcludeWUDriversInQualityUpdate" }),
            "Fix I3: Religar reports, and leaves alone, an update policy the app did not set");
        var religarEntries = religarJournal.Load().Entries;
        check(religarEntries.Count == 1 && religarEntries[0].Target.Kind == ChangeKind.NonRestorable &&
              religarEntries[0].ActionId.StartsWith(WindowsUpdateReenable.ActionId, StringComparison.Ordinal) &&
              religarEntries[0].Applied!.Data!.Contains("escolha da pessoa", StringComparison.Ordinal),
            "R8: Religar records its defaults in the journal BEFORE writing, as the person's own choice (not restorable)");
        var undo = new RestoreEngine(religarJournal, machine, () => T0, allow).Run("Desinstalar");
        check(undo.Succeeded && undo.NotRestorable.Count == 1 && undo.ArchivePath is not null &&
              configs.Configs["UsoSvc"] is { Start: 2 } && configs.Configs["wuauserv"] is { Start: 3 } && !values[pause].Exists && !values[noAuto].Exists,
            "R8: uninstall/expiry/Desfazer after Religar leave Windows Update enabled (the Religar entry is archived, never undone)");

        // Ciclo completo: o app bloqueia (1.11), a pessoa religa, depois desinstala — o Windows Update continua ligado.
        var (pc, pcValues, pcServices) = WuMachine();
        pcServices.Configs["wuauserv"] = new ServiceStartConfig(4, false); // outro otimizador já tinha travado
        pcValues[pause] = ChangeValue.Of("2036-01-01T00:00:00Z", ChangeDataKinds.String);
        var cycleJournal = new ChangeJournal(Path.Combine(root, "fix-wu-cycle"));
        var cycleRecorder = new ChangeRecorder(cycleJournal, pc, () => T0, UserSid);
        TweakRunner.RunStep(step, new TweakContext(pc, cycleRecorder, desktop, new FakeTweakSystem(), () => T0));
        var cycleEngine = new RestoreEngine(cycleJournal, pc, () => T0, allow);
        cycleEngine.Run("Religar", WindowsUpdateRestoreScope.Matches);
        WindowsUpdateReenable.Run(pc, cycleRecorder, _ => Array.Empty<string>());
        var uninstall = cycleEngine.Run("Desinstalar");
        check(uninstall.Succeeded && pcServices.Configs["wuauserv"].Start == 3 && !pcValues[pause].Exists &&
              !pcValues[new ChangeTarget(ChangeKind.PolicyValue, WuPolicies + @"\AU", "NoAutoUpdate")].Exists,
            "R8: block → Religar → uninstall leaves Windows Update on the Windows defaults (the foreign block is not brought back)");

        var blocked = WuMachine();
        blocked.Services.Configs["wuauserv"] = new ServiceStartConfig(4, false);
        var refusedByJournal = false;
        try { WindowsUpdateReenable.Run(blocked.Accessor, ChangeRecorder.Blocked("Diário bloqueado."), _ => Array.Empty<string>()); }
        catch (InvalidOperationException) { refusedByJournal = true; }
        check(refusedByJournal && blocked.Services.Configs["wuauserv"].Start == 4,
            "R7/R8: with the journal blocked, Religar writes nothing (the caller reports it, never silently)");

        var (refusing, _, refusedServices) = WuMachine();
        refusedServices.Configs["wuauserv"] = new ServiceStartConfig(4, false);
        refusedServices.Configs["WaaSMedicSvc"] = new ServiceStartConfig(4, false);
        refusedServices.Refused.Add("WaaSMedicSvc");
        var partial = WindowsUpdateReenable.Run(refusing, new ChangeRecorder(new ChangeJournal(Path.Combine(root, "fix-wu-refused")), refusing, () => T0, UserSid),
            _ => Array.Empty<string>());
        check(partial.Failed.Count == 1 && partial.Failed[0].Contains("WaaSMedicSvc") && refusedServices.Configs["wuauserv"].Start == 3,
            "Fix I3: a protected service that refuses is reported and does not stop the rest of Religar");
    }

    /// <summary>Pasta do código (onde está o ResetExplode.csproj), para conferir o que não dá para exercitar sem o Windows.</summary>
    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ResetExplode.csproj"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Pasta do código não encontrada.");
    }

    private static string Source(string file) => File.ReadAllText(Path.Combine(SourceRoot(), file));

    // --- C1 / BUGS 8: liberar memória sem abrir processo nenhum ------------------------------------
    private sealed class FakeMemory : IMemoryBackend
    {
        public long Available { get; set; } = 1000;
        public int Purges { get; private set; }
        public int Status { get; set; }
        public long AvailableBytes() => Available;
        public int PurgeStandbyList() { Purges++; Available += 500; return Status; }
        public void Settle() { }
    }

    private static void Memory(Action<bool, string> check)
    {
        var memory = new FakeMemory();
        var result = Optimizer.CleanMemory(memory);
        var refused = Optimizer.CleanMemory(new FakeMemory { Status = unchecked((int)0xC0000061) });
        check(memory.Purges == 1 && result.StandbyPurged && result.Trimmed == 0 && result.FreedBytes == 500 &&
              !refused.StandbyPurged && refused.StandbyError!.Contains("C0000061"),
            "Fix C1: freeing memory only purges the standby list and reports a refused purge");
        var optimizer = Source("Optimizer.cs");
        check(!optimizer.Contains("EmptyWorkingSet", StringComparison.Ordinal) && !optimizer.Contains("GetProcesses", StringComparison.Ordinal) &&
              !optimizer.Contains("OpenProcess(", StringComparison.Ordinal) && !optimizer.Contains("p.Handle", StringComparison.Ordinal),
            "Fix C1: the memory step never opens another process (no working-set trim of the game, anti-cheat or audio)");
    }
}
