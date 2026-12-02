using ResetExplode;
using static RestoreTestData;

/// <summary>
/// Ligação dos motores à interface: desinstalação sobre a restauração, "Religar" só do Windows Update,
/// relatório lido do diário, escolha do jogo do Modo de Jogo e a limpeza final do restaurador. Tudo em memória
/// ou em pasta temporária; nada toca o Windows.
/// </summary>
static class WiringChecks
{
    public static void Run(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "NexPerformance.Tests", "wiring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            UninstallOutcome(check);
            WindowsUpdateScope(check);
            ScopedRestore(check, root);
            JournalReport(check);
            AccountActions(check);
            AppGone(check);
            RestorerFiles(check, root);
            Picker(check, root);
            GameModeLines(check);
            check(SetupCommands.Parse(new[] { "--uninstall", "--test-mode" }).Action == SetupAction.Invalid &&
                  SetupCommands.Parse(new[] { "--test-mode" }).Action == SetupAction.None &&
                  AppGoneCleanup.Command is { Action: SetupAction.Uninstall, Quiet: true },
                "Test mode never reaches the installer, and the restorer's final cleanup is a quiet uninstall");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static RestoreResult Result(IReadOnlyList<RestoreItem> items, string? archive, string? journalFailure = null) =>
        new(T0, "teste", items, false, journalFailure, archive);

    private static RestoreItem Item(RestoreOutcome outcome, ChangeKind kind = ChangeKind.RegistryValue, string name = "Valor") =>
        new(Applied(name, kind == ChangeKind.RegistryValue ? Reg(name) : new ChangeTarget(kind, name), Dword(0), Dword(1)), outcome, "detalhe");

    private static void UninstallOutcome(Action<bool, string> check)
    {
        var complete = UninstallOutcomeMapper.From(Result(new[] { Item(RestoreOutcome.Restored), Item(RestoreOutcome.Kept, name: "B") }, @"C:\x\diario.bhse"));
        var failed = UninstallOutcomeMapper.From(Result(new[] { Item(RestoreOutcome.Restored), Item(RestoreOutcome.Failed, name: "B"), Item(RestoreOutcome.Rejected, name: "C") }, null));
        var notArchived = UninstallOutcomeMapper.From(Result(new[] { Item(RestoreOutcome.Restored) }, null));
        var unreadable = UninstallOutcomeMapper.From(Result(Array.Empty<RestoreItem>(), null, "diário ilegível"));
        var empty = UninstallOutcomeMapper.From(Result(Array.Empty<RestoreItem>(), null));
        check(complete.Complete && complete.RemainingEntries == 0 && complete.ReportText.Contains("RESTAURADOS (1)") &&
              !failed.Complete && failed.RemainingEntries == 2 &&
              !notArchived.Complete && notArchived.RemainingEntries == -1 &&
              !unreadable.Succeeded && unreadable.RemainingEntries == -1 &&
              empty.Complete,
            "Restore results map to the uninstaller: only a full, archived (or empty) restore lets the journal go");
    }

    private static void WindowsUpdateScope(Action<bool, string> check)
    {
        const string au = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
        const string wu = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        bool M(ChangeKind kind, string location, string? name = null) => WindowsUpdateRestoreScope.Matches(new ChangeTarget(kind, location, name));
        check(M(ChangeKind.ServiceStartType, "wuauserv") && M(ChangeKind.ServiceStartType, "usosvc") && M(ChangeKind.ServiceStartType, "WaaSMedicSvc") &&
              M(ChangeKind.PolicyValue, au, "NoAutoUpdate") && M(ChangeKind.PolicyValue, au, "AUOptions") &&
              M(ChangeKind.PolicyValue, wu, "DoNotConnectToWindowsUpdateInternetLocations") && M(ChangeKind.PolicyValue, wu, "SetDisableUXWUAccess") &&
              M(ChangeKind.RegistryValue, @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU\", "noautoupdate") &&
              M(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WaaSMedicSvc", "Start"),
            "Religar recognises every Windows Update service and policy target");
        check(!M(ChangeKind.ServiceStartType, "DiagTrack") && !M(ChangeKind.ServiceStartType, "wuauserv2") &&
              !M(ChangeKind.PolicyValue, au, "OutroValor") && !M(ChangeKind.PolicyValue, au) &&
              !M(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate") &&
              !M(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR") &&
              !M(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\DiagTrack", "Start") &&
              !M(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\wuauserv", "ImagePath") &&
              !M(ChangeKind.PowerSetting, "wuauserv") && !WindowsUpdateRestoreScope.Matches(null),
            "Religar leaves every other service, policy and hive alone");
    }

    private static void ScopedRestore(Action<bool, string> check, string root)
    {
        var journal = new ChangeJournal(Path.Combine(root, "religar"));
        var state = new FakeSystemState();
        var service = new ChangeTarget(ChangeKind.ServiceStartType, "wuauserv");
        var policy = new ChangeTarget(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate");
        var medic = new ChangeTarget(ChangeKind.ServiceStartType, "WaaSMedicSvc");
        var other = Reg("VisualFx");
        var demand = ChangeValue.Of("demand", ChangeDataKinds.ServiceStart);
        var disabled = ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart);
        state[service] = disabled;
        state[policy] = Dword(1);
        state[medic] = disabled;
        state[other] = Dword(2);
        journal.Append(new[]
        {
            Applied("windows-update", service, demand, disabled, 1),
            Applied("windows-update", policy, ChangeValue.Missing, Dword(1), 2),
            Applied("windows-update", medic, demand, disabled, 3),
            Applied("visual", other, Dword(0), Dword(2), 4),
        });
        state.FailWritesFor.Add(medic.Key);

        var engine = new RestoreEngine(journal, state, () => T0, TestPolicy.Any);
        var religar = engine.Run("Religar", WindowsUpdateRestoreScope.Matches);
        var left = journal.Load().Entries;
        check(religar.Items.Count == 3 && religar.Restored.Count == 2 && religar.Failed.Count == 1 && religar.ArchivePath is null &&
              state[service].SameAs(demand) && !state[policy].Exists && state[medic].SameAs(disabled) && state[other].SameAs(Dword(2)) &&
              !state.Writes.Contains(other.Key),
            "Religar restores only the Windows Update entries and never touches the rest of the optimization");
        check(left.Count == 2 && left.Any(entry => entry.Target.Key == other.Key && entry.Status == ChangeStatus.Applied) &&
              left.Any(entry => entry.Target.Key == medic.Key && entry.Status == ChangeStatus.Failed) &&
              !left.Any(entry => entry.Target.Key == service.Key || entry.Target.Key == policy.Key) &&
              !Directory.Exists(journal.ArchiveDirectory),
            "After Religar the restored entries leave the journal, the failed one stays for a retry, and nothing is archived");

        state.FailWritesFor.Clear();
        var again = engine.Run("Religar", WindowsUpdateRestoreScope.Matches);
        var none = new RestoreEngine(new ChangeJournal(Path.Combine(root, "religar-vazio")), state, () => T0, TestPolicy.Any)
            .Run("Religar", WindowsUpdateRestoreScope.Matches);
        check(again.Items.Count == 1 && again.Restored.Count == 1 && state[medic].SameAs(demand) &&
              journal.Load().Entries.Count == 1 && none.Items.Count == 0 && none.Succeeded,
            "Religar again finishes the failed item; with nothing recorded it changes nothing");

        var full = engine.Run("Desfazer otimização");
        check(full.Restored.Count == 1 && state[other].SameAs(Dword(0)) && full.ArchivePath is not null && journal.Load().Entries.Count == 0 &&
              UninstallOutcomeMapper.From(full).Complete,
            "Desfazer afterwards restores the rest and archives the journal");
    }

    private static void JournalReport(Action<bool, string> check)
    {
        var entries = new[]
        {
            Applied("servicos", new ChangeTarget(ChangeKind.ServiceStartType, "DiagTrack"), ChangeValue.Of("auto", ChangeDataKinds.ServiceStart),
                ChangeValue.Of("demand", ChangeDataKinds.ServiceStart), 2) with { Title = "Serviço DiagTrack", Sequence = 2 },
            Applied("visual", Reg("Transparencia"), ChangeValue.Missing, Dword(0), 1) with { Title = "Transparência", Sequence = 1 },
            Applied("limpeza", new ChangeTarget(ChangeKind.FileQuarantine, @"C:\Users\Fulano\AppData\Local\Temp"), ChangeValue.Of(@"C:\Users\Fulano\AppData\Local\Temp\a.tmp"),
                ChangeValue.Of("quarentena"), 3) with { Title = @"Limpeza C:\Users\Fulano\AppData", Sequence = 3 },
            Applied("perfil", Reg("Caminho"), ChangeValue.Of(@"C:\Users\Fulano\Jogos\x.exe S-1-5-21-1111-2222-3333-1001"), ChangeValue.Of(new string('x', 80)), 4) with { Title = "Caminho", Sequence = 4 },
            Applied("temporarios", new ChangeTarget(ChangeKind.NonRestorable, "temp"), ChangeValue.Of("info"), ChangeValue.Of("120 MB apagados"), 5) with { Sequence = 5 },
            Applied("restaurado", Reg("Voltou"), Dword(0), Dword(1), 6) with { Status = ChangeStatus.Restored, Sequence = 6 },
            Applied("pendente", Reg("Pendente"), Dword(0), Dword(1), 7) with { Status = ChangeStatus.Pending, Sequence = 7 },
            Applied("mantido", Reg("Mantido"), Dword(0), Dword(1), 8) with { Status = ChangeStatus.Kept, Sequence = 8 },
        };
        var rows = JournalReportMapper.From(entries);
        var text = ReportBuilder.Text(new ReportData { Date = T0.DateTime, Optimizations = rows });
        check(rows.Count == 4 && rows[0].Title == "Transparência" && rows[0].Before == "não existia" && rows[0].After == "0" &&
              rows[1].Before == "Automático" && rows[1].After == "Manual" &&
              rows[2].Before == "arquivos na quarentena" && !rows[2].Title.Contains("Fulano") &&
              rows[3].Before!.StartsWith(@"%USERPROFILE%\Jogos") && rows[3].Before!.Contains("(usuário)") && !rows[3].Before!.Contains("S-1-5-21") &&
              rows[3].After!.Length == 61 && rows.All(row => row.When is not null),
            "Journal rows for the report: only applied changes, in order, readable values, no user names or SIDs");
        check(text.Contains("== OTIMIZAÇÃO APLICADA ==") && text.Contains("- Transparência") && text.Contains("Antes: Automático") &&
              text.Contains("Depois: Manual") && !text.Contains("Fulano") && !text.Contains("Voltou") &&
              JournalReportMapper.From(null).Count == 0,
            "The TXT report lists the applied journal entries with before and after");
    }

    private static void AccountActions(Action<bool, string> check)
    {
        var real = LocalAccountActions.From(testMode: false, elevated: true, WindowsUpdateState.Blocked, busy: false);
        var test = LocalAccountActions.From(testMode: true, elevated: false, WindowsUpdateState.Blocked, busy: false);
        var plain = LocalAccountActions.From(testMode: false, elevated: false, WindowsUpdateState.Active, busy: false);
        var busy = LocalAccountActions.From(testMode: false, elevated: true, WindowsUpdateState.Blocked, busy: true);
        check(real is { CanUndo: true, CanReenableWindowsUpdate: true, CanUninstall: true } &&
              test is { CanUndo: true, CanReenableWindowsUpdate: true, CanUninstall: false } &&
              plain is { CanReenableWindowsUpdate: false, CanUninstall: false } &&
              busy is { CanUndo: false, CanReenableWindowsUpdate: false, CanUninstall: false } &&
              !LocalAccountActions.From(false, true, WindowsUpdateState.Unknown, false).CanReenableWindowsUpdate,
            "Account actions: uninstall only elevated and outside test mode, Religar only while blocked, nothing while busy");

        const string installed = @"C:\Program Files\BLACK HOLE\BlackHole.exe";
        const string current = @"C:\Users\Fulano\Downloads\BlackHole.exe";
        check(UninstallLaunch.Executable(installed, path => path == installed, current) == installed &&
              UninstallLaunch.Executable(installed, _ => false, current) == current &&
              UninstallLaunch.Executable(installed, _ => false, "BlackHole.exe") is null &&
              UninstallLaunch.Executable(installed, _ => false, @"\\servidor\x\BlackHole.exe") is null &&
              UninstallLaunch.Arguments == "--uninstall",
            "DESINSTALAR runs the installed copy with --uninstall, or this copy when it was never installed");
    }

    private sealed class Lock(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    private static void AppGone(Action<bool, string> check)
    {
        var restored = Result(new[] { Item(RestoreOutcome.Restored) }, @"C:\x\arquivo.bhse");
        var incomplete = Result(new[] { Item(RestoreOutcome.Failed) }, null);
        check(AppGoneCleanup.ShouldUninstall(AppPresence.Removed, restored, false) &&
              AppGoneCleanup.ShouldUninstall(AppPresence.Removed, Result(Array.Empty<RestoreItem>(), null), false) &&
              !AppGoneCleanup.ShouldUninstall(AppPresence.Removed, restored, installedCopyExists: true) &&
              !AppGoneCleanup.ShouldUninstall(AppPresence.Present, restored, false) &&
              !AppGoneCleanup.ShouldUninstall(AppPresence.Unknown, restored, false) &&
              !AppGoneCleanup.ShouldUninstall(AppPresence.Removed, incomplete, false) &&
              !AppGoneCleanup.ShouldUninstall(AppPresence.Removed, Result(new[] { Item(RestoreOutcome.Restored) }, null), false),
            "The restorer cleans up only when the app is gone, no installed copy remains and everything came back");

        var held = 0;
        var uninstalls = new List<int>();
        int Headless(HeadlessCommand command, AppPresence presence, SubscriptionVerdict verdict, RestoreResult result, bool throws = false, bool installed = false) =>
            HeadlessCommands.Run(command, new HeadlessEnvironment
            {
                IsElevated = true,
                TryAcquireSingleInstance = () => { held++; return new Lock(() => held--); },
                RunRestore = _ => result,
                CheckSubscription = () => new SubscriptionDecision(verdict, "teste"),
                DetectAppPresence = () => presence,
                Armed = true,
                InstalledCopyExists = () => installed,
                FinishUninstall = () =>
                {
                    uninstalls.Add(held);
                    if (throws) throw new IOException("sem disco");
                    return SetupExitCodes.Ok;
                },
            });

        var gone = Headless(HeadlessCommand.SubscriptionCheck, AppPresence.Removed, SubscriptionVerdict.Valid, restored);
        var expired = Headless(HeadlessCommand.SubscriptionCheck, AppPresence.Present, SubscriptionVerdict.Expired, restored);
        var explicitRestore = Headless(HeadlessCommand.RestoreAll, AppPresence.Removed, SubscriptionVerdict.Valid, restored);
        var partial = Headless(HeadlessCommand.SubscriptionCheck, AppPresence.Removed, SubscriptionVerdict.Valid, incomplete);
        check(gone == HeadlessExitCodes.Ok && expired == HeadlessExitCodes.Ok && explicitRestore == HeadlessExitCodes.Ok &&
              partial == HeadlessExitCodes.RestoreIncomplete && uninstalls.Count == 1 && uninstalls[0] == 0 && held == 0,
            "Logon task: app gone + full restore runs --uninstall --quiet once, after the restorer lock is released");
        var failing = Headless(HeadlessCommand.SubscriptionCheck, AppPresence.Removed, SubscriptionVerdict.Valid, restored, throws: true);
        check(failing == HeadlessExitCodes.Ok && uninstalls.Count == 2,
            "A failing final cleanup does not change the restore exit code");
        var otherCopyGone = Headless(HeadlessCommand.SubscriptionCheck, AppPresence.Removed, SubscriptionVerdict.Valid, restored, installed: true);
        check(otherCopyGone == HeadlessExitCodes.Ok && uninstalls.Count == 2,
            "A deleted downloaded copy never uninstalls the copy still installed in Program Files");
    }

    private static void RestorerFiles(Action<bool, string> check, string root)
    {
        var files = new LocalRestorerFileSystem();
        var downloads = Path.Combine(root, "Downloads");
        Directory.CreateDirectory(Path.Combine(downloads, "fotos"));
        File.WriteAllText(Path.Combine(downloads, "BlackHole.exe"), "exe");
        foreach (var companion in InstallPayload.Companions) File.WriteAllText(Path.Combine(downloads, companion), companion);
        File.WriteAllText(Path.Combine(downloads, "planilha.xlsx"), "pessoal");
        File.WriteAllText(Path.Combine(downloads, "fotos", "ferias.jpg"), "pessoal");
        var selected = RestorerDeployment.FilesToCopy(files, downloads, "BlackHole.exe");
        var protectedRoot = Path.Combine(root, "ProgramData", "BlackHole", "Restauracao");
        var deployed = RestorerDeployment.Deploy(files, downloads, "BlackHole.exe", protectedRoot, T0);
        var restorer = Path.Combine(protectedRoot, RestoreStorage.RestorerFolderName);
        check(selected.Count == 1 + InstallPayload.Companions.Count && deployed.CopiedFiles == selected.Count &&
              InstallPayload.Companions.All(name => File.Exists(Path.Combine(restorer, name))) &&
              File.Exists(Path.Combine(restorer, "BlackHole.exe")) &&
              !File.Exists(Path.Combine(restorer, "planilha.xlsx")) && !Directory.Exists(Path.Combine(restorer, "fotos")),
            "The single-file restorer copy carries the exe and its native companion DLLs, and nothing else from the folder");

        var dev = Path.Combine(root, "dev");
        Directory.CreateDirectory(Path.Combine(dev, "runtimes"));
        File.WriteAllText(Path.Combine(dev, "ResetExplode.exe"), "exe");
        File.WriteAllText(Path.Combine(dev, "ResetExplode.dll"), "dll");
        File.WriteAllText(Path.Combine(dev, "runtimes", "nativo.dll"), "nativo");
        check(RestorerDeployment.FilesToCopy(files, dev, "ResetExplode.exe").Count == 3,
            "A multi-file build still copies its whole folder");
    }

    private static void Picker(Action<bool, string> check, string root)
    {
        var valorantDir = @"C:\Riot Games\VALORANT\live";
        var library = new List<LibGame>
        {
            new() { Store = "Steam", Id = "730", Name = "Counter-Strike 2", InstallDir = @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive", ExePath = @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe" },
            new() { Store = "Riot", Id = "valorant", Name = "VALORANT", InstallDir = valorantDir },
            new() { Store = "Epic", Id = "fn", Name = "Fortnite", InstallDir = @"C:\Program Files\Epic Games\Fortnite" },
            new() { Store = "Epic", Id = "fn", Name = "Fortnite duplicado", InstallDir = @"C:\Program Files\Epic Games\Fortnite" },
            new() { Store = "Steam", Id = "", Name = "Sem id" },
        };
        ProcessSnapshot Proc(string exe) => new(4242, Path.GetFileName(exe), exe, 1, true, 1, 1_000_000_000);
        var valorantRunning = new RunningGame(Proc(valorantDir + @"\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"), "VALORANT", "Riot", 80, "pasta");
        var withRunning = GamePicker.Build(library, valorantRunning);
        check(withRunning.Count == 4 && withRunning[^1].Key == GamePicker.BrowserKey && withRunning[0] is { Key: "Riot:valorant", IsRunning: true } &&
              withRunning[0].ExePath!.EndsWith("VALORANT-Win64-Shipping.exe") &&
              withRunning[1].Name == "Counter-Strike 2" && withRunning[2].Name == "Fortnite" && withRunning.Count(item => item.IsRunning) == 1,
            "Game picker: the running library game comes first and marked, the rest by name, no duplicates or nameless entries");

        var loose = Path.Combine(root, "Jogos", "Indie", "indie.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(loose)!);
        File.WriteAllText(loose, "exe");
        var outside = GamePicker.Build(library, new RunningGame(Proc(loose), "Indie", "", 70, "conhecido"));
        check(outside.Count == 5 && outside[0].Key == GamePicker.RunningKeyPrefix + loose && outside[0].IsRunning &&
              outside[^1].Key == GamePicker.BrowserKey &&
              GamePicker.Build(null, null).Count == 1 && GamePicker.Build(null, null)[0].Key == GamePicker.BrowserKey,
            "A running game outside the library enters under its exe key; the browser-game option is always last");
        check(GamePicker.IsBrowserKey(GamePicker.BrowserKey) && !GamePicker.IsBrowserKey("steam:1") && !GamePicker.IsBrowserKey(null) &&
              GamePicker.Resolve(GamePicker.BrowserKey, withRunning, _ => false) is { Name: "Jogo de navegador", ExePath: null } b && GamePicker.IsBrowserKey(b.Key),
            "The browser-game option is recognised and resolves without needing a file");

        var resolvedLibrary = GamePicker.Resolve("riot:VALORANT", withRunning, File.Exists);
        var resolvedLoose = GamePicker.Resolve(GamePicker.RunningKeyPrefix + loose, withRunning, File.Exists);
        check(resolvedLibrary?.Name == "VALORANT" && resolvedLoose is { Name: "indie", IsRunning: false } &&
              resolvedLoose.ToIdentity().ExePath == loose &&
              GamePicker.Resolve(GamePicker.RunningKeyPrefix + Path.Combine(root, "sumiu.exe"), withRunning, File.Exists) is null &&
              GamePicker.Resolve(GamePicker.RunningKeyPrefix + "relativo.exe", withRunning, _ => true) is null &&
              GamePicker.Resolve("Steam:999", withRunning, File.Exists) is null && GamePicker.Resolve(null, withRunning, File.Exists) is null,
            "The remembered game resolves from the library or from an exe that still exists; anything else asks again");
    }

    private static void GameModeLines(Action<bool, string> check)
    {
        ProcessSnapshot P(int pid, string name) => new(pid, name, @"C:\Apps\" + name, 1, true, 1, 100);
        var plan = new GameModePlan(new[]
        {
            new ProcessDecision(P(10, "Spotify.exe"), GameModeAction.AskToClose, "lista:", "fecha"),
            new ProcessDecision(P(11, "OneDrive.exe"), GameModeAction.CloseWindowless, "lista:", "fecha"),
            new ProcessDecision(P(12, "spotify.exe"), GameModeAction.AskToClose, "lista:", "fecha"),
            new ProcessDecision(P(13, "Discord.exe"), GameModeAction.Keep, "discord-em-chamada", "fica"),
        }, new[] { new VmPlanItem(VmProduct.Wsl, "ligado") }, false, "resumo");
        var names = GameModeText.WouldClose(plan);
        check(names.Count == 3 && names[0] == "Spotify" && names.Contains("OneDrive") && !names.Contains("Discord") &&
              names.Contains(GameModeCatalog.VmLabel(VmProduct.Wsl)) &&
              GameModeText.List(names, 2).EndsWith("e mais 1") && GameModeText.List(Array.Empty<string>()) == "nada" &&
              GameModeText.PreviewLine(names) == "Simulação: 3 programas seriam fechados." &&
              GameModeText.PreviewLine(Array.Empty<string>()) == "Simulação: nada seria fechado.",
            "Test mode shows what Game Mode would close, without repeats and without what it keeps");

        GameModeItemResult R(GameModeOutcome outcome, long freed = 0) => new("x.exe", 1, GameModeAction.AskToClose, outcome, "", freed);
        var memory = new GameModeStepResult(GameModeSteps.FreeMemory, "Liberar memória", GameModeStepState.Done, "", 300L * 1024 * 1024);
        var done = new GameModeResult(new[] { R(GameModeOutcome.Closed, 212L * 1024 * 1024), R(GameModeOutcome.Closed), R(GameModeOutcome.AskedStillOpen) },
            new[] { memory }, 512L * 1024 * 1024, "resumo");
        var nothing = new GameModeResult(Array.Empty<GameModeItemResult>(),
            new[] { memory with { State = GameModeStepState.Failed, FreedBytes = 0 } }, 0, "resumo");
        check(GameModeText.ResultLine(done) == "2 programas fechados · 512 MB liberados · 1 ficou aberto." &&
              GameModeText.ResultLine(nothing) == "Nada precisou fechar · memória não liberada.",
            "Game Mode ends with one short line: programs closed and memory freed");
    }
}
