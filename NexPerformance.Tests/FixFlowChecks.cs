using ResetExplode;

/// <summary>Fluxo dos três botões: ciclo ligado ao diário, conclusão só limpa, recuperação das configurações e afins.</summary>
public static class FixFlowChecks
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-23T12:00:00Z");

    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        JournalBindingChecks(check, root);
        CompletionChecks(check);
        SettingsRecoveryChecks(check, root);
        CrashLogChecks(check, root);
        StartupRemovalChecks(check);
        BootIdentityChecks(check);
        SmallRuleChecks(check);
    }

    private static OptimizationLifecycle Completed(string? journal = "diario-1") =>
        new OptimizationLifecycle().Prepare(Now.AddHours(-2), "boot-1", "snap") with { JournalIdentity = journal } is var prepared
            ? prepared.Complete(Now.AddHours(-1), "boot-2", "report", verified: true)
            : throw new InvalidOperationException();

    // --- 5: o ciclo segue o diário ----------------------------------------------------------
    private static void JournalBindingChecks(Action<bool, string> check, string root)
    {
        var completed = Completed();
        check(completed.JournalIdentity == "diario-1", "The journal identity survives completion");
        check(JournalBinding.Reconcile(completed, new JournalState(JournalPresence.Active, "diario-1")) == completed,
            "The cycle stays while its own journal is active");
        check(JournalBinding.Reconcile(completed, new JournalState(JournalPresence.None, "sem-diario")).PreparedAtUtc is null,
            "No active journal (uninstalled and reinstalled): the cycle returns to button 1");
        check(JournalBinding.Reconcile(completed, new JournalState(JournalPresence.Active, "diario-2")).PreparedAtUtc is null,
            "A cycle older than the current journal returns to button 1");
        check(JournalBinding.Reconcile(completed, new JournalState(JournalPresence.Unknown, null)) == completed,
            "An unreadable journal never resets the cycle");
        var legacy = completed with { JournalIdentity = null };
        check(JournalBinding.Reconcile(legacy, new JournalState(JournalPresence.None, "diario-9")).PreparedAtUtc is null,
            "A cycle saved before the binding resets when there is no active journal");
        check(JournalBinding.Reconcile(legacy, new JournalState(JournalPresence.Active, "diario-9")) == legacy,
            "A cycle saved before the binding stays while a journal is active");
        check(JournalBinding.Reconcile(completed, new JournalState(JournalPresence.None, "diario-1")) == completed,
            "Same journal that never received an entry keeps the cycle (no loop at button 1)");
        var fresh = new OptimizationLifecycle();
        check(JournalBinding.Reconcile(fresh, new JournalState(JournalPresence.None, "x")) == fresh,
            "An empty cycle is left alone");

        var journalRoot = Path.Combine(root, "binding");
        var query = new RestoreJournalQuery(journalRoot);
        var missing = query.Read();
        check(missing.Presence == JournalPresence.None && missing.Identity is not null,
            "Missing restore folder reads as no journal, with an identity");
        Directory.CreateDirectory(journalRoot);
        File.WriteAllText(Path.Combine(journalRoot, ChangeJournal.SealedMainFileName), "x");
        var active = query.Read();
        check(active.Presence == JournalPresence.Active, "A sealed journal file reads as an active journal");
        File.Delete(Path.Combine(journalRoot, ChangeJournal.SealedMainFileName));
        Directory.CreateDirectory(Path.Combine(journalRoot, ChangeJournal.ArchiveFolderName));
        File.WriteAllText(Path.Combine(journalRoot, ChangeJournal.ArchiveFolderName, "diario-1.bhse"), "x");
        var archived = query.Read();
        check(archived.Presence == JournalPresence.None && archived.Identity != active.Identity,
            "Archiving the journal changes its identity");
    }

    // --- 6: "Concluído" só sem falhas -------------------------------------------------------
    private static void CompletionChecks(Action<bool, string> check)
    {
        static ItemOutcome O(ItemOutcomeKind kind, string detail = "motivo") => new("2.1", "x", "Item", kind, detail);
        check(StageVerdict.FailedItems(new[] { O(ItemOutcomeKind.Applied), O(ItemOutcomeKind.AlreadySet), O(ItemOutcomeKind.Skipped) }) == 0,
            "Applied, already set and skipped with a reason make a clean stage");
        check(StageVerdict.FailedItems(new[] { O(ItemOutcomeKind.Applied), O(ItemOutcomeKind.Failed), O(ItemOutcomeKind.Failed) }) == 2,
            "Each failed item is counted");
        check(StageVerdict.FailedItems(new[] { O(ItemOutcomeKind.Skipped, " ") }) == 1,
            "A skip without a reason is not a clean result");

        var prepared = new OptimizationLifecycle().Prepare(Now.AddHours(-2), "boot-1", "snap");
        var retry = prepared.RecordFinishAttempt("report-a", 3);
        check(retry.CompletedAtUtc is null && retry.FinishFailedItems == 3 && retry.CanFinish("boot-2", Now),
            "A stage 2 with failures is not completed and can run again");
        check(!retry.HasGameAccess(Now) && retry.CanStartNewCycle(Now) == true,
            "Failures never start the seven-day window");
        var page = OptimizationPageState.From(retry, Now, canFinish: true, currentBootId: "boot-2");
        check(page.Stage == OptimizationStage.Finish && page.Buttons.Finish == StageButtonState.Available && page.FinishFailedItems == 3,
            "Button 2 stays available and shows how many items failed");
        var done = retry.Complete(Now, "boot-2", "report-b", verified: true);
        check(done.FinishFailedItems == 0 && done.CompletedAtUtc == Now, "A clean retry completes and clears the failure count");
    }

    // --- 10: settings.json corrompido -------------------------------------------------------
    private static void SettingsRecoveryChecks(Action<bool, string> check, string root)
    {
        var folder = Path.Combine(root, "settings-recovery");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "settings.json");
        var settings = AppSettings.LoadFrom(path);
        settings.GameModeGameKey = "first";
        settings.Save();
        settings.GameModeGameKey = "second";
        settings.Save();
        check(File.Exists(AppSettings.BackupPathFor(path)), "Each successful save keeps a backup copy");

        File.WriteAllText(path, "{ broken");
        var recovered = AppSettings.LoadFrom(path);
        check(recovered.LoadFailure is null && recovered.GameModeGameKey == "first" && recovered.RecoveryNote is not null,
            "A corrupt settings file is recovered from the backup");
        check(Directory.GetFiles(folder, "settings.json.corrompido-*").Length == 1,
            "The corrupt file is kept aside, not deleted");
        recovered.Save();
        check(AppSettings.LoadFrom(path).GameModeGameKey == "first", "The recovered settings can be saved again");

        File.WriteAllText(path, "{ broken");
        File.WriteAllText(AppSettings.BackupPathFor(path), "{ broken too");
        var fresh = AppSettings.LoadFrom(path);
        check(fresh.LoadFailure is null && fresh.OptimizationWorkflow.PreparedAtUtc is null && fresh.RecoveryNote is not null,
            "Without a usable backup the settings start fresh at button 1");
        var freshPage = OptimizationPageState.From(fresh.OptimizationWorkflow, Now, workflowPersistenceAvailable: fresh.LoadFailure is null);
        check(freshPage.Buttons.Prepare == StageButtonState.Available, "After recovery the buttons are never all locked");
        fresh.Save();
        check(AppSettings.LoadFrom(path).LoadFailure is null, "Fresh settings save normally");
    }

    // --- 11: registro de falhas ---------------------------------------------------------------
    private static void CrashLogChecks(Action<bool, string> check, string root)
    {
        var folder = Path.Combine(root, "crash");
        Exception error;
        try { throw new InvalidOperationException("falha de teste"); } catch (Exception ex) { error = ex; }
        var path = CrashLog.Write(folder, error, "Dispatcher", Now);
        var text = path is null ? "" : File.ReadAllText(path);
        check(path is not null && text.Contains("falha de teste") && text.Contains("InvalidOperationException") && text.Contains("Dispatcher"),
            "An unexpected error is written to the crash log with its type, message and source");
        check(CrashLog.Write(folder, error, "Task", Now) != path, "Two crashes in the same second do not overwrite each other");
        check(CrashLog.DefaultFolder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), StringComparison.OrdinalIgnoreCase),
            "The crash log lives under the user's local app data");
    }

    // --- 12: backup antes de remover da inicialização ----------------------------------------
    private static void StartupRemovalChecks(Action<bool, string> check)
    {
        var list = new List<StartupBackup>();
        var saved = new List<int>();
        var provisional = new StartupBackup { Kind = "Run" };
        var removedBeforeSave = false;
        StartupRemoval.Run(list, provisional,
            remove: () => { removedBeforeSave = saved.Count == 0; return new StartupBackup { Kind = "Run" }; },
            save: () => saved.Add(list.Count));
        check(!removedBeforeSave && saved.Count == 2 && list.Count == 1, "The backup is saved before the program is removed");

        var blocked = new List<StartupBackup>();
        var removeCalled = false;
        var failure = Catch(() => StartupRemoval.Run(blocked, provisional,
            remove: () => { removeCalled = true; return provisional; }, save: () => throw new IOException("disco cheio")));
        check(failure is IOException && !removeCalled && blocked.Count == 0, "When the backup cannot be saved nothing is removed");

        var failing = new List<StartupBackup>();
        var saves = 0;
        var removeFailure = Catch(() => StartupRemoval.Run(failing, provisional,
            remove: () => throw new UnauthorizedAccessException("negado"), save: () => saves++));
        check(removeFailure is UnauthorizedAccessException && failing.Count == 0 && saves == 2,
            "A failed removal takes its provisional backup out again");
    }

    // --- menor: identidade da inicialização ----------------------------------------------------
    private static void BootIdentityChecks(Action<bool, string> check)
    {
        check(BootIdentity.ToUtc("20261123083015.500000-180") == BootIdentity.ToUtc("20261123113015.500000+000"),
            "The same boot read in two time zones (old WMI text) is the same instant");
        check(BootIdentity.ToUtc("20261123083015.500000-180") != BootIdentity.ToUtc("20261123093015.500000-180"),
            "A later boot is a different instant");
        check(BootIdentity.ToUtc("garbage") is null, "An unreadable boot time gives no instant");

        // Boot às 11:30:15 UTC; o app lê "agora" e o tempo ligado.
        var boot = DateTimeOffset.Parse("2026-11-23T11:30:15Z");
        string Read(OptimizationLifecycle? cycle, DateTimeOffset now) => BootIdentity.Current(cycle, now, (long)(now - boot).TotalMilliseconds);
        var first = Read(null, boot.AddMinutes(5));
        check(BootIdentity.ToUtc(first) == boot, "The current boot comes from the uptime, in UTC");
        var prepared = new OptimizationLifecycle().Prepare(boot.AddMinutes(10), first, "snap");
        check(Read(prepared, boot.AddHours(3)) == first, "Reading the same boot later gives the same identity");
        check(BootIdentity.Current(prepared, boot.AddHours(3).AddSeconds(40), (long)TimeSpan.FromHours(3).TotalMilliseconds) == first,
            "A small clock correction is still the same boot");
        // Inicialização Rápida: "desligar e ligar" retoma o kernel; o tempo ligado continua contando.
        check(Read(prepared, boot.AddHours(14)) == first, "Fast Startup power-off and power-on is not a restart");
        var restarted = BootIdentity.Current(prepared, boot.AddHours(3), (long)TimeSpan.FromMinutes(2).TotalMilliseconds);
        check(restarted != first && OptimizationPageState.From(prepared, boot.AddHours(3), canFinish: true, currentBootId: restarted).Stage == OptimizationStage.Finish,
            "A real restart has a new identity and unlocks button 2");

        var legacy = new OptimizationLifecycle().Prepare(boot.AddMinutes(10), "20261123083015.500000-180", "snap");
        var sameBoot = Read(legacy, boot.AddHours(1));
        check(sameBoot == "20261123083015.500000-180" &&
              OptimizationPageState.From(legacy, boot.AddHours(1), currentBootId: sameBoot).Stage == OptimizationStage.AwaitingFirstRestart,
            "A cycle saved with the old WMI text in this boot is still this boot");
        var afterRestart = BootIdentity.Current(legacy, boot.AddDays(1), 60_000 * 5);
        check(afterRestart != "20261123083015.500000-180", "An old-format boot from before a restart still counts as restarted");
    }

    private static void SmallRuleChecks(Action<bool, string> check)
    {
        // relógio atrasado depois da conclusão
        var completed = Completed();
        var behind = OptimizationPageState.From(completed, Now.AddDays(-1), currentBootId: "boot-3");
        check(behind.Stage == OptimizationStage.ClockBehind && behind.Buttons.AvailableCount == 0,
            "A clock set back after completion has its own state and unlocks nothing");

        // aviso de reinício: fechar no X adia 10 minutos
        check(RestartPrompt.ClosedWithoutChoice == RestartChoice.Postpone, "Closing the restart notice postpones it");
        var postponed = new RestartPrompt().Apply(RestartPrompt.ClosedWithoutChoice, Now);
        check(!postponed.ShouldShow(Now.AddMinutes(9), true, false, false) && postponed.ShouldShow(Now.AddMinutes(10), true, false, false),
            "The notice closed on X comes back after ten minutes");

        // desfazer: o ciclo só volta quando a restauração rodou
        static RestoreResult R(string? journalFailure, params RestoreOutcome[] outcomes) => new(Now, "t",
            outcomes.Select(outcome => new RestoreItem(new ChangeEntry("a", "a", new ChangeTarget(ChangeKind.RegistryValue, "HKLM\\X", "v"),
                ChangeValue.Missing, ChangeValue.Of("1"), Now, ChangeStatus.Applied), outcome, "")).ToArray(), false, journalFailure, null);
        check(!CycleAfterRestore.ShouldReset(R("diário ilegível")), "An unreadable journal does not reset the cycle");
        check(!CycleAfterRestore.ShouldReset(R(null, RestoreOutcome.Failed, RestoreOutcome.Failed)), "A restore where everything failed does not reset the cycle");
        check(CycleAfterRestore.ShouldReset(R(null, RestoreOutcome.Restored, RestoreOutcome.Failed)), "A partial restore resets the cycle");
        check(CycleAfterRestore.ShouldReset(R(null)), "Nothing to restore resets the cycle");

        // fechar a janela durante uma etapa
        check(CloseGuard.ShouldBlock(stepRunning: true) && !CloseGuard.ShouldBlock(stepRunning: false),
            "Closing is refused only while a step runs");
    }

    private static Exception? Catch(Action action)
    {
        try { action(); return null; }
        catch (Exception ex) { return ex; }
    }
}
