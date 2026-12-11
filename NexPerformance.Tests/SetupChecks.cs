using ResetExplode;

/// <summary>Instalador e desinstalador com falsos em memória. Nada aqui toca o PC de verdade.</summary>
static class SetupChecks
{
    const string ProgramFiles = @"C:\Program Files";
    const string ProgramData = @"C:\ProgramData";
    const string StartMenu = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs";
    const string Desktop = @"C:\Users\Public\Desktop";
    const string Downloads = @"C:\Users\Teste\Downloads";
    const string Documents = @"C:\Users\Teste\Documents";
    const string InstallDir = @"C:\Program Files\BLACK HOLE";
    const string InstalledExe = @"C:\Program Files\BLACK HOLE\BlackHole.exe";
    const string DataRoot = @"C:\ProgramData\BlackHole";
    const string Journal = @"C:\ProgramData\BlackHole\Restauracao\diario.json";
    const string Restorer = @"C:\ProgramData\BlackHole\Restauracao\restaurador\BlackHole.exe";
    const string Task = @"\BLACK HOLE\Restaurar";
    const string System32 = @"C:\Windows\System32";

    public static void Run(Action<bool, string> check)
    {
        Paths(check);
        Install(check);
        Uninstall(check);
        Deferred(check);
        Commands(check);
    }

    static void Paths(Action<bool, string> check)
    {
        check(SetupPaths.Quote(@"C:\Program Files\BLACK HOLE\BlackHole.exe") == "\"C:\\Program Files\\BLACK HOLE\\BlackHole.exe\"",
            "Setup: a path with spaces is wrapped in quotes");
        check(SetupPaths.Quote(@"C:\Program Files\BLACK HOLE\") == "\"C:\\Program Files\\BLACK HOLE\"",
            "Setup: a trailing backslash is dropped so it cannot escape the closing quote");
        check(Throws(() => SetupPaths.Quote("C:\\a\"b")), "Setup: a path containing a quote is refused, not escaped");
        check(SetupPaths.CommandLine(InstalledExe, "--uninstall", "--quiet") ==
              "\"C:\\Program Files\\BLACK HOLE\\BlackHole.exe\" --uninstall --quiet",
            "Setup: command line is quoted program plus bare flags");
        check(Throws(() => SetupPaths.CommandLine("BlackHole.exe", "--uninstall")) &&
              Throws(() => SetupPaths.CommandLine(InstalledExe, "--a b")),
            "Setup: command line refuses a relative program and a flag with spaces");

        check(SetupPaths.IsLocalAbsolute(InstallDir) && SetupPaths.IsLocalAbsolute(@"C:\Program Files (x86)\X"),
            "Setup: local absolute paths are accepted");
        check(new[] { "cmd.exe", @"System32\cmd.exe", @"\\servidor\share\x.exe", @"\\?\C:\x", "C:pasta", @"C:\a\..\Windows",
                      @"C:\a\.\b", @"C:\a\b:stream", "", "  ", @"C:\a""b", @"C:\a|b" }.All(path => !SetupPaths.IsLocalAbsolute(path)),
            "Setup: relative, network, device, drive-relative, dot-segment, stream and invalid paths are refused");

        check(SetupPaths.SystemExecutable(System32, "cmd.exe") == @"C:\Windows\System32\cmd.exe" &&
              SetupPaths.SystemExecutable(System32 + "\\", "schtasks.exe") == @"C:\Windows\System32\schtasks.exe",
            "Setup: system programs resolve to an absolute System32 path");
        check(Throws(() => SetupPaths.SystemExecutable("System32", "cmd.exe")) &&
              Throws(() => SetupPaths.SystemExecutable(System32, @"..\cmd.exe")) &&
              Throws(() => SetupPaths.SystemExecutable(System32, "cmd")) &&
              Throws(() => SetupPaths.SystemExecutable(System32, @"sub\cmd.exe")),
            "Setup: system program resolution refuses relative folders, traversal, separators and non-exe names");

        var roots = new[] { ProgramFiles, ProgramData };
        check(SetupPaths.IsSafeRemovalTarget(InstallDir, roots) && SetupPaths.IsSafeRemovalTarget(DataRoot, roots) &&
              SetupPaths.IsSafeRemovalTarget(@"C:\ProgramData\BlackHole\Restauracao\restaurador", roots) &&
              SetupPaths.IsSafeRemovalTarget(@"c:\program files\black hole\", roots),
            "Setup: our own folders under Program Files and ProgramData may be removed");
        check(new[] { ProgramFiles, ProgramData, @"C:\", @"C:\Windows", System32, @"C:\Program Files\Outro",
                      @"C:\Program Files\BLACK HOLE\..\Outro", @"C:\Users\Teste\BLACK HOLE", @"C:\Program Files\BLACK HOLEX", "BLACK HOLE" }
                  .All(path => !SetupPaths.IsSafeRemovalTarget(path, roots)),
            "Setup: roots, system folders, other programs, traversal, look-alikes and relative paths are never removal targets");
        check(SetupPaths.IsCmdSafe(InstallDir) && !SetupPaths.IsCmdSafe(@"C:\Program Files\50%off") &&
              !SetupPaths.IsCmdSafe(@"C:\a!b") && !SetupPaths.IsCmdSafe(@"C:\a&b") && !SetupPaths.IsCmdSafe(@"C:\a^b"),
            "Setup: paths with characters cmd.exe would reinterpret are not cmd-safe");
    }

    static void Install(Action<bool, string> check)
    {
        var layout = Layout();
        check(layout.InstallDirectory == InstallDir && layout.InstalledExecutable == InstalledExe &&
              layout.StartMenuShortcut == StartMenu + @"\HIDRA Optimizer.lnk" && layout.DesktopShortcut == Desktop + @"\HIDRA Optimizer.lnk" &&
              layout.LegacyShortcuts.SequenceEqual(new[] { StartMenu + @"\BLACK HOLE.lnk", Desktop + @"\BLACK HOLE.lnk", StartMenu + @"\Hermes Optimizer.lnk", Desktop + @"\Hermes Optimizer.lnk" }),
            "Install: layout is Program Files\\BLACK HOLE with HIDRA Optimizer shortcuts (old BLACK HOLE and Hermes ones are cleaned) in the common Start menu and desktop");

        var download = Downloads + @"\BlackHole (1).exe";
        var present = new HashSet<string>(InstallPayload.Companions.Select(name => Downloads + "\\" + name)
            .Append(download).Append(Downloads + @"\BlackHole.exe").Append(Downloads + @"\outro.dll").Append(Downloads + @"\foto.png"), StringComparer.OrdinalIgnoreCase);
        var selection = InstallPayload.Select(download, present.Contains);
        check(selection.IsComplete && selection.Files[0] == new PayloadFile(download, "BlackHole.Core.exe") &&
              selection.Files[1] == new PayloadFile(Downloads + @"\BlackHole.exe", "BlackHole.exe") &&
              selection.Files.Count == 2 + InstallPayload.Companions.Count &&
              selection.Files.All(file => file.Source.StartsWith(Downloads + "\\") && !file.Source.EndsWith("outro.dll") && !file.Source.EndsWith(".png")),
            "Install: payload is the running core (as BlackHole.Core.exe), the launcher BlackHole.exe and the named native DLLs, nothing else from Downloads");
        present.Remove(Downloads + @"\wpfgfx_cor3.dll");
        check(InstallPayload.Select(download, present.Contains).Missing.SequenceEqual(new[] { "wpfgfx_cor3.dll" }),
            "Install: a missing companion DLL is reported by name");

        var values = UninstallEntry.Values(layout, new Version(1, 0, 0, 0), 10 * 1024 * 1024 + 1, new DateTime(2026, 11, 23))
            .ToDictionary(value => value.Name, value => value.Value);
        check((string)values["DisplayName"] == "HIDRA Optimizer" && (string)values["Publisher"] == "HIDRA Optimizer" &&
              (string)values["DisplayVersion"] == "1.0.0" &&
              (string)values["DisplayIcon"] == @"C:\Program Files\BLACK HOLE\BlackHole.exe,0" &&
              (string)values["InstallLocation"] == InstallDir && (string)values["InstallDate"] == "20261123" &&
              values["EstimatedSize"] is int size && size == 10 * 1024 + 1 &&
              values["NoModify"] is int noModify && noModify == 1 && values["NoRepair"] is int noRepair && noRepair == 1 &&
              (string)values["UninstallString"] == "\"C:\\Program Files\\BLACK HOLE\\BlackHole.exe\" --uninstall" &&
              (string)values["QuietUninstallString"] == "\"C:\\Program Files\\BLACK HOLE\\BlackHole.exe\" --uninstall --quiet",
            "Install: Add/Remove Programs entry has the exact name, publisher, version, icon, location, size, flags and quoted uninstall commands");
        check(UninstallEntry.EstimatedSizeKb(1) == 1 && UninstallEntry.EstimatedSizeKb(1024) == 1 &&
              UninstallEntry.EstimatedSizeKb(1025) == 2 && UninstallEntry.EstimatedSizeKb(0) == 0 &&
              UninstallEntry.FormatVersion(new Version(1, 2)) == "1.2.0",
            "Install: EstimatedSize rounds up to KB and versions always show three parts");

        // Instalação nova.
        var rig = new Rig(download);
        rig.AddPayload(Downloads, "BlackHole (1).exe", exeSize: 70_000_000);
        var fresh = SetupCommands.Run(new SetupCommand(SetupAction.Install, true), rig.Env);
        check(fresh == SetupExitCodes.Ok && rig.Fs.Size(InstallDir + @"\BlackHole.Core.exe") == 70_000_000 && rig.Fs.Size(InstalledExe) == 200 &&
              InstallPayload.Companions.All(name => rig.Fs.FileExists(InstallDir + "\\" + name)) &&
              !rig.Fs.FileExists(InstallDir + @"\outro.dll") && rig.Prompt.Messages.Count == 0,
            "Install: a quiet fresh install copies the payload into Program Files without showing anything");
        check(rig.Log.IndexOf("close") < rig.Log.FindIndex(e => e.StartsWith("copy:")) &&
              rig.Log.FindLastIndex(e => e.StartsWith("copy:")) < rig.Log.IndexOf("arp:write") &&
              rig.Log.IndexOf("arp:write") < rig.Log.FindIndex(e => e.StartsWith("shortcut:")),
            "Install: order is close running copy, copy files, write Add/Remove entry, create shortcuts");
        check(rig.Shortcuts.Created.Select(s => s.LinkPath).SequenceEqual(layout.Shortcuts) &&
              rig.Shortcuts.Created.All(s => s.TargetPath == InstalledExe && s.WorkingDirectory == InstallDir && s.IconPath == InstalledExe),
            "Install: both shortcuts point at the installed exe, never at the download");
        check(rig.Reg.Values(SetupPaths.UninstallKeyName)!["EstimatedSize"] is int estimated &&
              estimated == UninstallEntry.EstimatedSizeKb(70_000_000 + 200 + InstallPayload.Companions.Count * 1000L),
            "Install: EstimatedSize is measured from the copied payload");

        // Atualização por cima: mantém dados, troca o exe, atualiza a versão, fecha a instância aberta.
        var upgrade = new Rig(download, version: new Version(1, 1, 0));
        upgrade.Fs.AddFile(InstalledExe, 5);
        upgrade.Fs.AddFile(InstallDir + @"\dados\perfil.json", 42);
        upgrade.Reg.Entries[SetupPaths.UninstallKeyName] = new() { ["DisplayVersion"] = "1.0.0" };
        upgrade.AddPayload(Downloads, "BlackHole (1).exe", exeSize: 71_000_000);
        upgrade.Processes.Running = 1;
        var upgraded = SetupCommands.Run(new SetupCommand(SetupAction.Install, false), upgrade.Env);
        check(upgraded == SetupExitCodes.Ok && upgrade.Fs.Size(InstallDir + @"\dados\perfil.json") == 42 &&
              upgrade.Fs.Size(InstallDir + @"\BlackHole.Core.exe") == 71_000_000 &&
              (string)upgrade.Reg.Values(SetupPaths.UninstallKeyName)!["DisplayVersion"] == "1.1.0" &&
              upgrade.Processes.Closed.SequenceEqual(new[] { InstallDir }) &&
              upgrade.Prompt.Messages.Single().Contains("atualizado para a versão 1.1.0"),
            "Install: upgrade-in-place closes the running copy, replaces the exe, keeps user data and updates the version");

        var stuck = new Rig(download);
        stuck.AddPayload(Downloads, "BlackHole (1).exe", exeSize: 10);
        stuck.Processes.Running = 1;
        stuck.Processes.Unclosable = true;
        check(SetupCommands.Run(new SetupCommand(SetupAction.Install, true), stuck.Env) == SetupBusy.ExitCode &&
              !stuck.Log.Any(e => e.StartsWith("copy:") || e == "arp:write"),
            "R15: if the running copy will not close, install returns SetupBusy.ExitCode and nothing is copied or registered");

        var incomplete = new Rig(download);
        incomplete.AddPayload(Downloads, "BlackHole (1).exe", exeSize: 10);
        incomplete.Fs.Remove(Downloads + @"\PenImc_cor3.dll");
        check(SetupCommands.Run(new SetupCommand(SetupAction.Install, true), incomplete.Env) == SetupExitCodes.Failed &&
              incomplete.Log.Count == 0,
            "Install: an incomplete installer folder changes nothing");

        var self = new Rig(InstalledExe);
        self.AddPayload(InstallDir, "BlackHole.exe", exeSize: 70);
        check(SetupCommands.Run(new SetupCommand(SetupAction.Install, true), self.Env) == SetupExitCodes.Ok &&
              !self.Log.Any(e => e.StartsWith("copy:")) && self.Log.Contains("arp:write") && self.Shortcuts.Created.Count == 2,
            "Install: running --install from the installed copy re-registers without copying onto itself");

        var failingCopy = new Rig(download);
        failingCopy.AddPayload(Downloads, "BlackHole (1).exe", exeSize: 10);
        failingCopy.Fs.FailCopyTo.Add(InstallDir + @"\wpfgfx_cor3.dll");
        var copyResult = InstallExecutor.Run(failingCopy.Env);
        check(copyResult.ExitCode == SetupExitCodes.Failed && !failingCopy.Log.Contains("arp:write") &&
              copyResult.Problems.Count == 1,
            "Install: a copy failure stops before the Add/Remove entry is written");
        failingCopy.Fs.FailCopyTo.Clear();
        check(InstallExecutor.Run(failingCopy.Env).ExitCode == SetupExitCodes.Ok && failingCopy.Reg.Entries.ContainsKey(SetupPaths.UninstallKeyName),
            "Install: running the installer again after a failure finishes the job");
    }

    static void Uninstall(Action<bool, string> check)
    {
        // Sucesso total.
        var full = InstalledRig();
        full.Restore.Next = () => new UninstallRestoreOutcome(true, "12 itens voltaram ao original.", 0);
        var code = SetupCommands.Run(new SetupCommand(SetupAction.Uninstall, true), full.Env);
        var restoreAt = full.Log.IndexOf("restore");
        var firstRemoval = full.Log.FindIndex(e => e.StartsWith("task:remove") || e.StartsWith("delete") || e == "arp:delete" || e.StartsWith("deferred"));
        check(code == SetupExitCodes.Ok && full.Log.IndexOf("close") < restoreAt && restoreAt >= 0 && restoreAt < firstRemoval,
            "Uninstall: running copies are closed, then everything is restored before anything is removed");
        check(full.Log.FindIndex(e => e.StartsWith("task:remove")) < full.Log.FindIndex(e => e.StartsWith("delete-file:")) &&
              full.Log.FindLastIndex(e => e.StartsWith("delete")) < full.Log.IndexOf("arp:delete") &&
              full.Log.IndexOf("arp:delete") < full.Log.IndexOf("deferred") && full.Log.IndexOf("deferred") < full.Log.IndexOf("report"),
            "Uninstall: removal order is task, shortcuts, folders, Add/Remove entry, deferred delete, report");
        check(!full.Tasks.Names.Contains(Task) && !full.Fs.FileExists(full.Layout.StartMenuShortcut) &&
              !full.Fs.FileExists(full.Layout.DesktopShortcut) && !full.Reg.Entries.ContainsKey(SetupPaths.UninstallKeyName) &&
              !full.Fs.FileExists(Journal) && !full.Fs.FileExists(Restorer) && !full.Fs.DirectoryExists(DataRoot),
            "Uninstall: full success removes the logon task, shortcuts, Add/Remove entry, journal and outside restorer");
        check(full.Deferred.Scheduled.SequenceEqual(new[] { InstallDir }) && full.Fs.FileExists(InstalledExe),
            "Uninstall: the program folder holding the running exe is handed to the deferred delete, not deleted in-process");
        var report = full.Fs.Texts.Single();
        check(report.Key.StartsWith(Documents + @"\HIDRA Optimizer - relatório de desinstalação 2026-11-23 15h30") &&
              report.Value.Contains("12 itens voltaram ao original.") && report.Value.Contains("Data: 23 Nov 2026 15:30") &&
              report.Value.Contains("assim que esta janela fechar"),
            "Uninstall: the restore report is saved as a .txt in Documents with a short date");

        // Parcial: o programa sai, diário + restaurador + tarefa ficam.
        var partial = InstalledRig();
        partial.Restore.Next = () => new UninstallRestoreOutcome(false, "1 item não voltou: plano de energia.", 1);
        var partialResult = UninstallFlow.Run(partial.Env);
        check(partialResult.Verdict == UninstallVerdict.RemovedRestorePending && partialResult.Result.ExitCode == SetupExitCodes.RestorePending &&
              partial.Fs.FileExists(Journal) && partial.Fs.FileExists(Restorer) && partial.Tasks.Names.Contains(Task) &&
              !partial.Log.Any(e => e.StartsWith("task:remove")) &&
              !partial.Reg.Entries.ContainsKey(SetupPaths.UninstallKeyName) && !partial.Fs.FileExists(partial.Layout.DesktopShortcut) &&
              partial.Deferred.Scheduled.SequenceEqual(new[] { InstallDir }),
            "Uninstall: partial restore still removes the program but keeps the journal, the outside restorer and its logon task");
        check(partialResult.Result.Message.Contains("restaurador") && partial.Fs.Texts.Single().Value.Contains("mantidos em " + DataRoot) &&
              partial.Fs.Texts.Single().Value.Contains("Itens que ainda não voltaram: 1."),
            "Uninstall: a partial result says what stays and why");

        var noRestorer = InstalledRig();
        noRestorer.Fs.Remove(Restorer);
        noRestorer.Restore.Next = () => new UninstallRestoreOutcome(false, "falhou", 2);
        var kept = UninstallFlow.Run(noRestorer.Env);
        check(kept.Verdict == UninstallVerdict.KeptForRetry && kept.Result.ExitCode == SetupExitCodes.KeptForRetry &&
              noRestorer.Fs.FileExists(InstalledExe) && noRestorer.Reg.Entries.ContainsKey(SetupPaths.UninstallKeyName) &&
              noRestorer.Fs.FileExists(noRestorer.Layout.DesktopShortcut) && noRestorer.Fs.FileExists(Journal) &&
              noRestorer.Deferred.Scheduled.Count == 0 && noRestorer.Fs.Texts.Count == 1,
            "Uninstall: without an outside restorer a partial restore removes nothing and still writes the report");

        var noTask = InstalledRig();
        noTask.Tasks.Names.Clear();
        noTask.Restore.Next = () => new UninstallRestoreOutcome(false, "falhou", 1);
        check(UninstallFlow.Run(noTask.Env).Verdict == UninstallVerdict.KeptForRetry && noTask.Fs.FileExists(InstalledExe),
            "Uninstall: without a registered logon task a partial restore removes nothing");

        var restorerInside = InstalledRig(restorer: InstallDir + @"\restaurador\BlackHole.exe");
        restorerInside.Restore.Next = () => new UninstallRestoreOutcome(false, "falhou", 1);
        check(UninstallFlow.Run(restorerInside.Env).Verdict == UninstallVerdict.KeptForRetry,
            "Uninstall: a restorer inside the program folder does not count, since it would be deleted with it");

        var crashedRestore = InstalledRig();
        crashedRestore.Restore.Next = () => throw new InvalidOperationException("diário ilegível");
        var crashed = UninstallFlow.Run(crashedRestore.Env);
        check(crashed.Verdict == UninstallVerdict.RemovedRestorePending && crashedRestore.Fs.FileExists(Journal) &&
              crashed.Restore.ReportText.Contains("diário ilegível"),
            "Uninstall: a restore that throws counts as incomplete and the journal is kept");

        var claimsSuccess = InstalledRig();
        claimsSuccess.Restore.Next = () => new UninstallRestoreOutcome(true, "ok", 3);
        check(UninstallFlow.Run(claimsSuccess.Env).Verdict == UninstallVerdict.RemovedRestorePending && claimsSuccess.Fs.FileExists(Journal),
            "Uninstall: success with entries still remaining is not complete and never deletes the journal");

        var open = InstalledRig();
        open.Processes.Running = 1;
        open.Processes.Unclosable = true;
        check(SetupCommands.Run(new SetupCommand(SetupAction.Uninstall, true), open.Env) == SetupBusy.ExitCode &&
              open.Restore.Calls == 0 && open.Fs.FileExists(InstalledExe),
            "Uninstall: if a running copy will not close, nothing is restored or removed");

        // Rodar de novo converge.
        var twice = InstalledRig();
        twice.Restore.Next = () => new UninstallRestoreOutcome(true, "ok", 0);
        UninstallFlow.Run(twice.Env);
        twice.Fs.Remove(InstalledExe); // o apagamento adiado terminou
        var again = UninstallFlow.Run(twice.Env);
        check(again.Verdict == UninstallVerdict.Removed && again.Result.ExitCode == SetupExitCodes.Ok && again.Result.Problems.Count == 0 &&
              !twice.Reg.Entries.ContainsKey(SetupPaths.UninstallKeyName) && !twice.Fs.DirectoryExists(DataRoot),
            "Uninstall: running it again after a full uninstall is a clean no-op");

        var interrupted = InstalledRig();
        interrupted.Restore.Next = () => new UninstallRestoreOutcome(true, "ok", 0);
        interrupted.Reg.FailDelete = true;
        var first = UninstallFlow.Run(interrupted.Env);
        interrupted.Reg.FailDelete = false;
        var second = UninstallFlow.Run(interrupted.Env);
        check(first.Result.ExitCode == SetupExitCodes.Failed && second.Result.ExitCode == SetupExitCodes.Ok &&
              !interrupted.Reg.Entries.ContainsKey(SetupPaths.UninstallKeyName) && !interrupted.Fs.DirectoryExists(DataRoot),
            "Uninstall: a run that failed halfway is finished by the next run");

        // Restauração terminada depois, pelo restaurador fora da pasta (programa já removido).
        var late = InstalledRig();
        late.Restore.Next = () => new UninstallRestoreOutcome(false, "1 item não voltou.", 1);
        UninstallFlow.Run(late.Env);
        late.Fs.RemoveTree(InstallDir);
        var lateEnv = late.WithCurrentExecutable(Restorer);
        late.Restore.Next = () => new UninstallRestoreOutcome(true, "o item que faltava voltou.", 0);
        late.Deferred.Scheduled.Clear();
        var finished = UninstallFlow.Run(lateEnv);
        check(finished.Verdict == UninstallVerdict.Removed && finished.Result.ExitCode == SetupExitCodes.Ok &&
              !late.Tasks.Names.Contains(Task) && late.Deferred.Scheduled.SequenceEqual(new[] { DataRoot }) &&
              late.Fs.Texts.Count == 2,
            "Uninstall: once the outside restorer finishes, the same flow removes the task and defers deleting its own folder");

        var unsafeRoot = InstalledRig(dataRoot: ProgramData);
        unsafeRoot.Restore.Next = () => new UninstallRestoreOutcome(true, "ok", 0);
        var refused = UninstallFlow.Run(unsafeRoot.Env);
        check(refused.Result.ExitCode == SetupExitCodes.Failed && unsafeRoot.Fs.FileExists(Journal) &&
              !unsafeRoot.Log.Contains("delete-dir:" + ProgramData) && refused.Result.Problems.Any(p => p.Contains("recusada")),
            "Uninstall: a footprint pointing at a folder that is not ours is refused, never deleted");

        var lockedOutside = InstalledRig();
        lockedOutside.Restore.Next = () => new UninstallRestoreOutcome(true, "ok", 0);
        lockedOutside.Fs.Locked.Add(Journal);
        UninstallFlow.Run(lockedOutside.Env);
        check(lockedOutside.Deferred.Scheduled.SequenceEqual(new[] { InstallDir, DataRoot }),
            "Uninstall: a folder that cannot be deleted now is handed to the deferred delete");

        var noDeferred = InstalledRig();
        noDeferred.Restore.Next = () => new UninstallRestoreOutcome(true, "ok", 0);
        noDeferred.Deferred.Method = DeferredDeleteMethod.Failed;
        check(UninstallFlow.Run(noDeferred.Env).Result.ExitCode == SetupExitCodes.Failed,
            "Uninstall: failing to schedule the deferred delete is reported as a failure");
    }

    static void Deferred(Action<bool, string> check)
    {
        var launch = DeferredDelete.BuildCommand(System32, new[] { InstallDir, DataRoot }, 30);
        check(launch.FileName == @"C:\Windows\System32\cmd.exe" && launch.WorkingDirectory == System32 &&
              launch.Arguments.StartsWith("/d /q /s /c \"for /l %i in (1,1,30) do (") && launch.Arguments.EndsWith(")\""),
            "Deferred: absolute System32 cmd.exe, AutoRun disabled, working folder outside the folder it deletes");
        check(launch.Arguments.Contains("(if exist \"C:\\Program Files\\BLACK HOLE\" rmdir /s /q \"C:\\Program Files\\BLACK HOLE\" >nul 2>&1)") &&
              launch.Arguments.Contains("(if not exist \"C:\\Program Files\\BLACK HOLE\" if not exist \"C:\\ProgramData\\BlackHole\" exit /b 0)") &&
              launch.Arguments.Contains("\"C:\\Windows\\System32\\PING.EXE\" -n 2 127.0.0.1 >nul"),
            "Deferred: every folder is quoted, the loop exits once all are gone and waits with an absolute PING path");
        check(Throws(() => DeferredDelete.BuildCommand(System32, new[] { @"C:\Program Files\50%\BLACK HOLE" })) &&
              Throws(() => DeferredDelete.BuildCommand(System32, new[] { "BLACK HOLE" })) &&
              Throws(() => DeferredDelete.BuildCommand("Windows", new[] { InstallDir })) &&
              Throws(() => DeferredDelete.BuildCommand(System32, Array.Empty<string>())),
            "Deferred: unsafe or relative folders and a relative system folder are refused");
    }

    static void Commands(Action<bool, string> check)
    {
        check(SetupCommands.Parse(Array.Empty<string>()).Action == SetupAction.None &&
              SetupCommands.Parse(new[] { "--restore-all" }).Action == SetupAction.None &&
              SetupCommands.Parse(new[] { "--quiet" }).Action == SetupAction.None,
            "CLI: without --install/--uninstall the arguments belong to the rest of the app");
        check(SetupCommands.Parse(new[] { "--install" }) == new SetupCommand(SetupAction.Install, false) &&
              SetupCommands.Parse(new[] { "--uninstall" }) == new SetupCommand(SetupAction.Uninstall, false) &&
              SetupCommands.Parse(new[] { "--uninstall", "--quiet" }) == new SetupCommand(SetupAction.Uninstall, true) &&
              SetupCommands.Parse(new[] { "--QUIET", "--Uninstall" }) == new SetupCommand(SetupAction.Uninstall, true) &&
              SetupCommands.Parse(new[] { "--install", "--quiet" }) == new SetupCommand(SetupAction.Install, true),
            "CLI: --install, --uninstall and --quiet parse in any order and case");
        var both = SetupCommands.Parse(new[] { "--install", "--uninstall" });
        var unknown = SetupCommands.Parse(new[] { "--uninstall", "--force" });
        check(both.Action == SetupAction.Invalid && unknown.Action == SetupAction.Invalid && unknown.Error!.Contains("--force"),
            "CLI: both actions together or an unknown option is invalid");

        var rig = InstalledRig();
        check(SetupCommands.Run(unknown, rig.Env) == SetupExitCodes.InvalidArguments && rig.Prompt.Errors == 1 &&
              rig.Prompt.Messages.Single().Contains(SetupCommands.Usage) && rig.Log.Count == 0,
            "CLI: invalid arguments exit 87 with the usage text and touch nothing");
        check(SetupCommands.Run(new SetupCommand(SetupAction.Invalid, true, "x"), rig.Env) == SetupExitCodes.InvalidArguments &&
              rig.Prompt.Messages.Count == 1,
            "CLI: quiet invalid arguments exit 87 without a window");

        var declined = InstalledRig();
        declined.Prompt.Answer = false;
        check(SetupCommands.Run(new SetupCommand(SetupAction.Uninstall, false), declined.Env) == SetupExitCodes.Cancelled &&
              declined.Restore.Calls == 0 && declined.Log.Count == 0,
            "CLI: answering No exits 1602 before anything is restored or removed");

        var asked = InstalledRig();
        asked.Restore.Next = () => new UninstallRestoreOutcome(true, "ok", 0);
        check(SetupCommands.Run(new SetupCommand(SetupAction.Uninstall, false), asked.Env) == SetupExitCodes.Ok &&
              asked.Prompt.Confirms == 1 && asked.Prompt.Messages.Single().Contains("O relatório ficou em Documentos"),
            "CLI: interactive uninstall asks once, then shows the result");

        var quiet = InstalledRig();
        quiet.Restore.Next = () => new UninstallRestoreOutcome(false, "x", 1);
        check(SetupCommands.Run(new SetupCommand(SetupAction.Uninstall, true), quiet.Env) == SetupExitCodes.RestorePending &&
              quiet.Prompt.Confirms == 0 && quiet.Prompt.Messages.Count == 0,
            "CLI: --uninstall --quiet never asks or shows a window and exits 2 when the restore is pending");

        var layout = Layout();
        check(SetupCommands.ShouldOfferInstall(Downloads + @"\BlackHole (1).exe", layout) &&
              !SetupCommands.ShouldOfferInstall(InstalledExe, layout) &&
              !SetupCommands.ShouldOfferInstall(@"C:\dev\bin\Debug\ResetExplode.exe", layout) &&
              !SetupCommands.ShouldOfferInstall(null, layout),
            "CLI: only the published BlackHole.exe outside Program Files offers to install itself");
    }

    // ---------- montagem ----------

    static SetupLayout Layout() => SetupLayout.For(ProgramFiles, StartMenu, Desktop);

    static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (ArgumentException) { return true; }
    }

    static Rig InstalledRig(string restorer = Restorer, string dataRoot = DataRoot)
    {
        var rig = new Rig(InstalledExe, restorer: restorer, dataRoot: dataRoot);
        rig.AddPayload(InstallDir, "BlackHole.exe", exeSize: 70);
        rig.Fs.AddFile(rig.Layout.StartMenuShortcut, 1);
        rig.Fs.AddFile(rig.Layout.DesktopShortcut, 1);
        rig.Fs.AddFile(Journal, 100);
        rig.Fs.AddFile(restorer, 70);
        rig.Reg.Entries[SetupPaths.UninstallKeyName] = new() { ["DisplayVersion"] = "1.0.0" };
        rig.Tasks.Names.Add(Task);
        rig.Log.Clear();
        return rig;
    }

    sealed class Rig
    {
        public List<string> Log { get; } = new();
        public FakeFs Fs { get; }
        public FakeRegistry Reg { get; }
        public FakeShortcuts Shortcuts { get; }
        public FakeProcesses Processes { get; }
        public FakeTasks Tasks { get; }
        public FakeDeferred Deferred { get; }
        public FakePrompt Prompt { get; } = new();
        public FakeRestore Restore { get; }
        public SetupLayout Layout { get; } = SetupChecks.Layout();
        public SetupEnvironment Env { get; private set; }

        public Rig(string currentExecutable, Version? version = null, string restorer = SetupChecks.Restorer, string dataRoot = DataRoot)
        {
            Fs = new FakeFs(Log);
            Reg = new FakeRegistry(Log);
            Shortcuts = new FakeShortcuts(Log, Fs);
            Processes = new FakeProcesses(Log);
            Tasks = new FakeTasks(Log);
            Deferred = new FakeDeferred(Log);
            Restore = new FakeRestore(Log, new RecoveryFootprint(dataRoot, restorer, new[] { Task }));
            Env = Build(currentExecutable, version ?? new Version(1, 0, 0));
        }

        public SetupEnvironment WithCurrentExecutable(string path) => Env = Build(path, Env.Version);

        SetupEnvironment Build(string currentExecutable, Version version) => new()
        {
            Layout = Layout, Files = Fs, Registry = Reg, Shortcuts = Shortcuts, Processes = Processes, Tasks = Tasks,
            Deferred = Deferred, Prompt = Prompt, Restore = Restore, CurrentExecutable = currentExecutable,
            CurrentProcessId = 4242, Version = version, DocumentsDirectory = Documents,
            RemovableRoots = new[] { ProgramFiles, ProgramData }, Now = () => new DateTime(2026, 11, 23, 15, 30, 0),
        };

        public void AddPayload(string folder, string exeName, long exeSize)
        {
            Fs.AddFile(folder + "\\" + exeName, exeSize);
            // R5: o lançador nativo fica ao lado do núcleo na pasta publicada.
            if (!string.Equals(exeName, SetupPaths.ExecutableName, StringComparison.OrdinalIgnoreCase)) Fs.AddFile(folder + @"\BlackHole.exe", 200);
            foreach (var name in InstallPayload.Companions) Fs.AddFile(folder + "\\" + name, 1000);
            if (!string.Equals(folder, InstallDir, StringComparison.OrdinalIgnoreCase))
            {
                Fs.AddFile(folder + @"\outro.dll", 5);
                Fs.AddFile(folder + @"\foto.png", 5);
            }
        }
    }

    sealed class FakeFs : IFileSystem
    {
        private readonly List<string> _log;
        private readonly Dictionary<string, long> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _dirs = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Texts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Locked { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> FailCopyTo { get; } = new(StringComparer.OrdinalIgnoreCase);

        public FakeFs(List<string> log) => _log = log;

        public void AddFile(string path, long size) => _files[path] = size;
        public void Remove(string path) => _files.Remove(path);
        public long Size(string path) => _files.TryGetValue(path, out var size) ? size : -1;
        public void RemoveTree(string directory)
        {
            foreach (var file in _files.Keys.Where(f => SetupPaths.IsSameOrInside(f, directory)).ToList()) _files.Remove(file);
            _dirs.RemoveWhere(d => SetupPaths.IsSameOrInside(d, directory));
        }

        public bool FileExists(string path) => _files.ContainsKey(path);
        public bool DirectoryExists(string path) =>
            _dirs.Contains(path) || _files.Keys.Any(f => SetupPaths.IsStrictlyInside(f, path));
        public long FileSize(string path) => _files.TryGetValue(path, out var size) ? size : throw new FileNotFoundException(path);
        public void CreateDirectory(string path) { _dirs.Add(SetupPaths.TrimEnd(path)); }

        public void CopyFile(string source, string destination)
        {
            if (FailCopyTo.Contains(destination)) throw new IOException("cópia simulada falhou");
            if (!_files.TryGetValue(source, out var size)) throw new FileNotFoundException(source);
            _files[destination] = size;
            _log.Add("copy:" + destination);
        }

        public void DeleteFile(string path)
        {
            if (Locked.Contains(path)) throw new IOException("em uso");
            _files.Remove(path);
            _log.Add("delete-file:" + path);
        }

        public void DeleteDirectory(string path)
        {
            if (_files.Keys.Any(f => SetupPaths.IsStrictlyInside(f, path) && Locked.Contains(f))) throw new IOException("em uso");
            RemoveTree(path);
            _log.Add("delete-dir:" + path);
        }

        public string WriteNewTextFile(string directory, string fileName, string text)
        {
            var path = Path.Combine(directory, fileName);
            for (var n = 2; Texts.ContainsKey(path) || _files.ContainsKey(path); n++)
                path = Path.Combine(directory, Path.GetFileNameWithoutExtension(fileName) + $" ({n})" + Path.GetExtension(fileName));
            Texts[path] = text;
            _log.Add("report");
            return path;
        }
    }

    sealed class FakeRegistry : IRegistryWriter
    {
        private readonly List<string> _log;
        public Dictionary<string, Dictionary<string, object>> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool FailDelete { get; set; }
        public FakeRegistry(List<string> log) => _log = log;
        public Dictionary<string, object>? Values(string key) => Entries.TryGetValue(key, out var values) ? values : null;
        public bool UninstallEntryExists(string keyName) => Entries.ContainsKey(keyName);
        public void WriteUninstallEntry(string keyName, IReadOnlyList<RegistryValueSpec> values)
        {
            Entries[keyName] = values.ToDictionary(v => v.Name, v => v.Value);
            _log.Add("arp:write");
        }
        public void DeleteUninstallEntry(string keyName)
        {
            if (FailDelete) throw new UnauthorizedAccessException("queda simulada");
            Entries.Remove(keyName);
            _log.Add("arp:delete");
        }
    }

    sealed class FakeShortcuts : IShortcutCreator
    {
        private readonly List<string> _log;
        private readonly FakeFs _fs;
        public List<ShortcutSpec> Created { get; } = new();
        public FakeShortcuts(List<string> log, FakeFs fs) { _log = log; _fs = fs; }
        public void Create(ShortcutSpec shortcut)
        {
            Created.Add(shortcut);
            _fs.AddFile(shortcut.LinkPath, 1);
            _log.Add("shortcut:" + shortcut.LinkPath);
        }
    }

    sealed class FakeProcesses : IProcessControl
    {
        private readonly List<string> _log;
        public int Running { get; set; }
        public bool Unclosable { get; set; }
        public List<string> Closed { get; } = new();
        public FakeProcesses(List<string> log) => _log = log;
        public int CloseInstances(string directory, int exceptProcessId)
        {
            _log.Add("close");
            if (Running > 0 && !Unclosable) { Closed.Add(directory); Running = 0; }
            return Running;
        }
    }

    sealed class FakeTasks : IScheduledTasks
    {
        private readonly List<string> _log;
        public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);
        public FakeTasks(List<string> log) => _log = log;
        public bool Exists(string taskName) => Names.Contains(taskName);
        public void Remove(string taskName) { Names.Remove(taskName); _log.Add("task:remove:" + taskName); }
    }

    sealed class FakeDeferred : IDeferredDeleter
    {
        private readonly List<string> _log;
        public List<string> Scheduled { get; } = new();
        public DeferredDeleteMethod Method { get; set; } = DeferredDeleteMethod.AfterExit;
        public FakeDeferred(List<string> log) => _log = log;
        public DeferredDeleteResult Schedule(IReadOnlyList<string> directories)
        {
            _log.Add("deferred");
            if (Method == DeferredDeleteMethod.Failed) return new DeferredDeleteResult(Method, "simulado");
            Scheduled.AddRange(directories);
            return new DeferredDeleteResult(Method, "");
        }
    }

    sealed class FakePrompt : ISetupPrompt
    {
        public bool Answer { get; set; } = true;
        public int Confirms { get; private set; }
        public int Errors { get; private set; }
        public List<string> Messages { get; } = new();
        public bool Confirm(string message) { Confirms++; return Answer; }
        public void Inform(string message, bool isError) { Messages.Add(message); if (isError) Errors++; }
    }

    sealed class FakeRestore : IRestoreAll
    {
        private readonly List<string> _log;
        public RecoveryFootprint Footprint { get; }
        public Func<UninstallRestoreOutcome> Next { get; set; } = () => new UninstallRestoreOutcome(true, "ok", 0);
        public int Calls { get; private set; }
        public FakeRestore(List<string> log, RecoveryFootprint footprint) { _log = log; Footprint = footprint; }
        public UninstallRestoreOutcome RunRestoreAll() { Calls++; _log.Add("restore"); return Next(); }
    }
}
