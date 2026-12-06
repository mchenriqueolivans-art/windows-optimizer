using ResetExplode;
using static RestoreTestData;

static class RestoreEngineTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        var a = Reg("A");
        var b = Reg("B");
        var c = Reg("C");

        (ChangeJournal Journal, FakeSystemState State, RestoreEngine Engine) Arrange(string name)
        {
            var journal = new ChangeJournal(Path.Combine(root, name));
            var state = new FakeSystemState();
            journal.Append(Applied("a", a, Dword(1), Dword(0), 0));
            journal.Append(Applied("b", b, ChangeValue.Missing, Dword(0), 1));
            journal.Append(Applied("c", c, ChangeValue.Of("texto", ChangeDataKinds.String), ChangeValue.Of("novo", ChangeDataKinds.String), 2));
            state[a] = Dword(0);
            state[b] = Dword(0);
            state[c] = ChangeValue.Of("novo", ChangeDataKinds.String);
            return (journal, state, new RestoreEngine(journal, state, () => T0.AddHours(2), TestPolicy.Any));
        }

        // --- everything still as the app left it ------------------------------------------
        var clean = Arrange("engine-clean");
        var cleanResult = clean.Engine.Run("pedido de restauração completa");
        check(cleanResult.Succeeded && cleanResult.Restored.Count == 3 && cleanResult.Kept.Count == 0 && cleanResult.Failed.Count == 0 &&
              clean.State[a].SameAs(Dword(1)) && clean.State[c].SameAs(ChangeValue.Of("texto", ChangeDataKinds.String)),
            "Values still equal to what the app applied are restored to their before and verified");
        check(clean.State.Writes.SequenceEqual(new[] { c.Key, b.Key, a.Key }),
            "The journal is replayed newest-first");
        check(!clean.State[b].Exists, "A value that did not exist before is restored by deleting it");
        check(cleanResult.ArchivePath is not null && File.Exists(cleanResult.ArchivePath) &&
              clean.Journal.Load().Entries.Count == 0 && !File.Exists(clean.Journal.MainPath),
            "After a fully successful restore the journal is archived, not deleted");

        var report = cleanResult.ToReport();
        check(report.Contains("RELATÓRIO DE RESTAURAÇÃO", StringComparison.Ordinal) &&
              report.Contains("Motivo: pedido de restauração completa", StringComparison.Ordinal) &&
              report.Contains("Resultado: restauração completa", StringComparison.Ordinal) &&
              report.Contains("23 Nov 2026 14:00", StringComparison.Ordinal) &&
              report.Contains("RESTAURADOS (3)", StringComparison.Ordinal) &&
              report.Contains("MANTIDOS — ALTERADOS FORA DO APLICATIVO (0)", StringComparison.Ordinal) &&
              report.Contains("FALHARAM (0)", StringComparison.Ordinal) &&
              report.Contains("Ajuste a", StringComparison.Ordinal) && report.Contains("(não existia)", StringComparison.Ordinal),
            "The plain-text report lists restored, kept and failed items in Portuguese");

        var again = clean.Engine.Run("segunda execução");
        check(again.Succeeded && again.Items.Count == 0 && clean.State.Writes.Count == 3 &&
              again.ToReport().Contains("nada a restaurar", StringComparison.Ordinal),
            "Running again after a complete restore changes nothing");

        // --- changed outside the app --------------------------------------------------------
        var outside = Arrange("engine-outside");
        outside.State[a] = Dword(7);
        var outsideResult = outside.Engine.Run("assinatura vencida");
        var keptItem = outsideResult.Kept.Single();
        check(outsideResult.Succeeded && keptItem.Entry.Target == a && outside.State[a].SameAs(Dword(7)) &&
              !outside.State.Writes.Contains(a.Key) && outsideResult.Restored.Count == 2 &&
              keptItem.Entry.Status == ChangeStatus.Kept &&
              outsideResult.ToReport().Contains("MANTIDOS — ALTERADOS FORA DO APLICATIVO (1)", StringComparison.Ordinal) &&
              outsideResult.ToReport().Contains("\"7\"", StringComparison.Ordinal),
            "A value changed outside the app is left alone and reported as kept");
        check(outsideResult.ArchivePath is not null && outside.Journal.Load().Entries.Count == 0,
            "Kept values do not block the archive of a finished restore");

        // --- partial failure, then convergence ------------------------------------------------
        var partial = Arrange("engine-partial");
        partial.State.FailWritesFor.Add(b.Key);
        var partialResult = partial.Engine.Run("pedido de restauração completa");
        var saved = partial.Journal.Load().Entries;
        check(!partialResult.Succeeded && partialResult.Failed.Single().Entry.Target == b &&
              partialResult.Failed.Single().Detail.Contains("escrita simulada negada", StringComparison.Ordinal) &&
              partialResult.Restored.Count == 2 && partial.State[a].SameAs(Dword(1)) &&
              partial.State[c].SameAs(ChangeValue.Of("texto", ChangeDataKinds.String)),
            "A failing item is recorded and does not stop the rest");
        check(partialResult.ArchivePath is null && saved.Count == 3 &&
              saved.Single(entry => entry.Target == b) is { Status: ChangeStatus.Failed, Note: not null } &&
              saved.Count(entry => entry.Status == ChangeStatus.Restored) == 2 &&
              partialResult.ToReport().Contains("Resultado: restauração incompleta", StringComparison.Ordinal),
            "An incomplete restore keeps the journal with each item's status for another attempt");
        partial.State.FailWritesFor.Clear();
        var writesBeforeRetry = partial.State.Writes.Count;
        var retry = partial.Engine.Run("pedido de restauração completa");
        check(retry.Succeeded && retry.Restored.Count == 3 && !partial.State[b].Exists &&
              partial.State.Writes.Count == writesBeforeRetry + 1 && retry.ArchivePath is not null &&
              retry.Items.Count(item => item.Outcome == RestoreOutcome.AlreadyOriginal) == 2,
            "A second run converges: restored items are left alone and the failed one is retried");

        // --- the write is accepted but does not stick ------------------------------------------
        var unverified = Arrange("engine-unverified");
        unverified.State.IgnoreWritesFor.Add(c.Key);
        var unverifiedResult = unverified.Engine.Run("teste");
        check(!unverifiedResult.Succeeded && unverifiedResult.Failed.Single().Entry.Target == c &&
              unverifiedResult.Failed.Single().Detail.Contains("releitura", StringComparison.OrdinalIgnoreCase),
            "A restore that the re-read does not confirm is a failure, never a silent success");

        // --- interrupted in the middle -----------------------------------------------------------
        var interrupted = Arrange("engine-interrupted");
        var journalBeforeCrash = File.ReadAllText(interrupted.Journal.MainPath);
        var writesSeen = 0;
        interrupted.State.BeforeWrite = _ => { if (++writesSeen == 2) throw new OperationCanceledException("processo encerrado"); };
        var crashed = false;
        try { interrupted.Engine.Run("teste"); } catch (OperationCanceledException) { crashed = true; }
        check(crashed && interrupted.State[c].SameAs(ChangeValue.Of("texto", ChangeDataKinds.String)) && interrupted.State[b].SameAs(Dword(0)) &&
              File.ReadAllText(interrupted.Journal.MainPath) == journalBeforeCrash,
            "An interruption mid-restore leaves the journal intact");
        interrupted.State.BeforeWrite = null;
        var resumed = interrupted.Engine.Run("teste");
        check(resumed.Succeeded && resumed.Restored.Count == 3 && interrupted.State[a].SameAs(Dword(1)) && !interrupted.State[b].Exists &&
              resumed.Items.Single(item => item.Entry.Target == c).Outcome == RestoreOutcome.AlreadyOriginal && resumed.ArchivePath is not null,
            "Running again after an interruption converges to the original state");

        // --- an apply that was interrupted before its result was confirmed ------------------------
        var pendingJournal = new ChangeJournal(Path.Combine(root, "engine-pending"));
        var pendingState = new FakeSystemState();
        pendingJournal.Append(new ChangeEntry("a", "Ajuste a", a, Dword(1), null, T0, ChangeStatus.Pending));
        pendingJournal.Append(new ChangeEntry("b", "Ajuste b", b, Dword(1), null, T0, ChangeStatus.Pending));
        pendingState[a] = Dword(0);
        pendingState[b] = Dword(1);
        var pendingResult = new RestoreEngine(pendingJournal, pendingState, () => T0, TestPolicy.Any).Run("teste");
        check(pendingResult.Succeeded && pendingState[a].SameAs(Dword(1)) && pendingState.Writes.SequenceEqual(new[] { a.Key }) &&
              pendingResult.Items.Single(item => item.Entry.Target == b).Outcome == RestoreOutcome.AlreadyOriginal,
            "A change journaled but never confirmed is undone when the value moved and ignored when it did not");

        // --- corrupt journal -------------------------------------------------------------------------
        var fallback = Arrange("engine-fallback");
        File.WriteAllText(fallback.Journal.MainPath, "{ broken");
        var fallbackResult = fallback.Engine.Run("teste");
        check(fallbackResult.Succeeded && fallbackResult.JournalRecoveredFromBackup && fallbackResult.Restored.Count == 3 &&
              fallback.State[a].SameAs(Dword(1)) &&
              fallbackResult.ToReport().Contains("cópia de recuperação", StringComparison.Ordinal),
            "A corrupt journal is restored from its recovery copy and the report says so");
        var unreadable = Arrange("engine-unreadable");
        File.WriteAllText(unreadable.Journal.MainPath, "x");
        File.WriteAllText(unreadable.Journal.BackupPath, "y");
        var unreadableResult = unreadable.Engine.Run("teste");
        check(!unreadableResult.Succeeded && unreadableResult.JournalFailure is not null && unreadable.State.Writes.Count == 0 &&
              unreadableResult.ToReport().Contains("nada foi alterado", StringComparison.Ordinal),
            "With no readable journal the engine changes nothing and reports the reason");

        // --- Windows Update block: service start type + policy value --------------------------------
        var service = new ChangeTarget(ChangeKind.ServiceStartType, "wuauserv");
        var policy = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate");
        var info = new ChangeTarget(ChangeKind.NonRestorable, "limpeza-temporarios");
        var bcd = new ChangeTarget(ChangeKind.BootSetting, "{current}", "disabledynamictick");
        var services = new FakeSystemState();
        var registry = new FakeSystemState();
        services[service] = ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart);
        registry[policy] = Dword(1);
        var composite = new CompositeStateAccessor()
            .Register(ChangeKind.ServiceStartType, services)
            .Register(ChangeKind.RegistryValue, registry);
        var updateJournal = new ChangeJournal(Path.Combine(root, "engine-windows-update"));
        updateJournal.Append(Applied("windows-update", service, ChangeValue.Of("demand", ChangeDataKinds.ServiceStart), ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart), 0));
        updateJournal.Append(Applied("windows-update", policy, ChangeValue.Missing, Dword(1), 1));
        updateJournal.Append(new ChangeEntry("limpeza-temporarios", "Arquivos temporários apagados", info, ChangeValue.Missing,
            ChangeValue.Of("312 arquivos apagados", ChangeDataKinds.Info), T0.AddMinutes(2), ChangeStatus.Applied));
        updateJournal.Append(Applied("boot", bcd, ChangeValue.Missing, ChangeValue.Of("Yes"), 3));
        var updateEngine = new RestoreEngine(updateJournal, composite, () => T0, TestPolicy.Any);
        var updateResult = updateEngine.Run("teste");
        check(services[service].SameAs(ChangeValue.Of("demand", ChangeDataKinds.ServiceStart)) && !registry[policy].Exists &&
              updateResult.Restored.Count == 2,
            "A blocked Windows Update is restorable: service start type returns and the policy value is removed");
        check(updateResult.NotRestorable.Single().Entry.Target == info &&
              updateResult.ToReport().Contains("NÃO RESTAURÁVEIS — EXCEÇÕES DECLARADAS (1)", StringComparison.Ordinal) &&
              updateResult.ToReport().Contains("312 arquivos apagados", StringComparison.Ordinal),
            "Declared non-restorable actions are reported honestly instead of being claimed as restored");
        // Sem leitor registrado a leitura falha: "não lido" (contrato da auditoria), nunca pulado em silêncio.
        check(!updateResult.Succeeded && updateResult.Unreadable.Single().Entry.Target == bcd &&
              updateResult.Unreadable.Single().Detail.Contains("BootSetting", StringComparison.Ordinal) && updateResult.ArchivePath is null,
            "A kind with no restorer yet is reported as failed, never skipped silently");
        var bootState = new FakeSystemState();
        bootState[bcd] = ChangeValue.Of("Yes");
        composite.Register(ChangeKind.BootSetting, bootState);
        var updateRetry = updateEngine.Run("teste");
        check(updateRetry.Succeeded && !bootState[bcd].Exists && updateRetry.NotRestorable.Count == 1 && updateRetry.ArchivePath is not null,
            "Non-restorable entries do not block a successful restore or its archive");
    }
}
