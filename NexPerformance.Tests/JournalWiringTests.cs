using ResetExplode;
using static RestoreTestData;

/// <summary>Every existing apply path journals through ChangeJournal without losing its own rollback.</summary>
static class JournalWiringTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        Tweaks(check, root);
        Transactions(check, root);
        Dns(check, root);
        GamePreferences(check, root);
        Quarantine(check, root);
    }

    private static ChangeRecorder Recorder(string root, string name, FakeSystemState state, out ChangeJournal journal)
    {
        journal = new ChangeJournal(Path.Combine(root, name));
        return new ChangeRecorder(journal, state, () => T0, UserSid);
    }

    private static Tweak FakeTweak(FakeSystemState state, ChangeTarget target, string id = "fake-tweak")
    {
        ChangeValue FromSaved(string? saved) => saved is null or "<ausente>" ? ChangeValue.Missing : ChangeValue.Of(saved, ChangeDataKinds.DWord);
        string ToSaved() => state[target].Exists ? state[target].Data! : "<ausente>";
        return new Tweak
        {
            Id = id,
            Title = "Ajuste falso " + id,
            Targets = new[] { new TweakTarget(target, id, ChangeDataKinds.DWord) },
            Read = () => state[target].SameAs(Dword(0)),
            Write = (on, s) =>
            {
                if (!s.TweakBackup.ContainsKey(id)) s.TweakBackup[id] = ToSaved();
                state[target] = on ? Dword(0) : Dword(1);
            },
            Restore = s => { if (s.TweakBackup.TryGetValue(id, out var saved)) state[target] = FromSaved(saved); },
            VerifyRestore = s => !s.TweakBackup.TryGetValue(id, out var saved) || state[target].SameAs(FromSaved(saved)),
            CaptureState = ToSaved,
            RestoreState = captured => state[target] = FromSaved(captured),
        };
    }

    private static void Tweaks(Action<bool, string> check, string root)
    {
        var target = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\BlackHoleTests\Tweak", "Value");
        var state = new FakeSystemState();
        state[target] = Dword(1);
        var recorder = Recorder(root, "wiring-tweak", state, out var journal);
        var settings = AppSettings.LoadFrom(Path.Combine(root, "wiring-tweak-settings.json"));
        var tweak = FakeTweak(state, target);

        tweak.Apply(true, settings, recorder);
        var entry = journal.Load().Entries.Single();
        check(entry.ActionId == "fake-tweak" && entry.Title == tweak.Title && entry.Before.SameAs(Dword(1)) && entry.Applied!.SameAs(Dword(0)) &&
              entry.Target == target.ForUser(UserSid) && state[target].SameAs(Dword(0)),
            "Applying a tweak journals its target, before and applied value");

        var restore = new RestoreEngine(journal, state, () => T0, TestPolicy.Any).Run("teste");
        check(restore.Succeeded && state[target].SameAs(Dword(1)) && journal.Load().Entries.Count == 0,
            "A journaled tweak is undone by the restore engine alone");

        tweak.Apply(true, settings, recorder);
        WindowsTweaks.RestoreAll(new[] { tweak }, settings, recorder);
        check(state[target].SameAs(Dword(1)) && journal.Load().Entries.Count == 0 && settings.TweakBackup.Count == 0,
            "Restaurar originais keeps working and clears the journal entries it undid");

        // Ajuste aplicado por uma versão sem diário: o backup antigo guarda o original verdadeiro.
        var legacyState = new FakeSystemState();
        legacyState[target] = Dword(0);
        var legacyRecorder = Recorder(root, "wiring-tweak-legacy", legacyState, out var legacyJournal);
        var legacySettings = AppSettings.LoadFrom(Path.Combine(root, "wiring-tweak-legacy-settings.json"));
        legacySettings.TweakBackup["fake-tweak"] = "1";
        var legacyTweak = FakeTweak(legacyState, target);
        legacyTweak.Apply(true, legacySettings, legacyRecorder);
        check(legacyJournal.Load().Entries.Single().Before.SameAs(Dword(1)),
            "A tweak applied before the journal existed is journaled with its saved original, not the tweaked value");
        WindowsTweaks.RestoreAll(new[] { legacyTweak }, legacySettings, legacyRecorder);
        check(legacyState[target].SameAs(Dword(1)) && legacyJournal.Load().Entries.Count == 0,
            "Restoring such a tweak never journals the tweaked value as something to return to");

        var plain = FakeTweak(state, target);
        plain.Apply(true, AppSettings.LoadFrom(Path.Combine(root, "wiring-tweak-plain.json")));
        check(state[target].SameAs(Dword(0)), "Without a journal configured a tweak still applies as before");

        // A tela e o fluxo chamam Write/RestoreState diretamente: o diário do aplicativo entra sozinho.
        var ambientState = new FakeSystemState();
        ambientState[target] = Dword(1);
        var ambientRecorder = Recorder(root, "wiring-tweak-ambient", ambientState, out var ambientJournal);
        var ambientSettings = AppSettings.LoadFrom(Path.Combine(root, "wiring-tweak-ambient.json"));
        var ambientTweak = FakeTweak(ambientState, target);
        ChangeRecorder.Ambient = ambientRecorder;
        try
        {
            var captured = ambientTweak.CaptureState();
            ambientTweak.Write(true, ambientSettings);
            var afterWrite = ambientJournal.Load().Entries.SingleOrDefault();
            ambientTweak.RestoreState(captured);
            check(afterWrite is { Status: ChangeStatus.Applied } && afterWrite.Before.SameAs(Dword(1)) && afterWrite.Applied!.SameAs(Dword(0)) &&
                  ambientState[target].SameAs(Dword(1)) && ambientJournal.Load().Entries.Count == 0,
                "The screen's direct Write and a transaction rollback both go through the app journal");
            var otherTarget = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\BlackHoleTests\Other", "Value");
            ambientState[otherTarget] = Dword(0);
            FakeTweak(ambientState, otherTarget, "other").RestoreState("1");
            check(ambientJournal.Load().Entries.Count == 0,
                "Undoing something the journal never saw does not invent a journal entry");
        }
        finally { ChangeRecorder.Ambient = null; }
    }

    private static void Transactions(Action<bool, string> check, string root)
    {
        var first = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\BlackHoleTests\Transaction", "First");
        var second = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\BlackHoleTests\Transaction", "Second");
        var state = new FakeSystemState();
        state[first] = Dword(1);
        var recorder = Recorder(root, "wiring-transaction", state, out var journal);
        var settings = AppSettings.LoadFrom(Path.Combine(root, "wiring-transaction-settings.json"));
        var store = new OptimizationRunSnapshotStore(Path.Combine(root, "wiring-transaction-snapshots"));

        OptimizationTransactionStep Step(Tweak tweak, Func<bool>? verify = null) => new(
            tweak.Id, "test::" + tweak.Id, tweak.CaptureState, () => tweak.Write(true, settings),
            verify ?? (() => tweak.Read() == true), tweak.RestoreState,
            before => tweak.CaptureState() == before, tweak.PlanChanges(settings));

        var firstTweak = FakeTweak(state, first, "first");
        var secondTweak = FakeTweak(state, second, "second");

        var failed = OptimizationTransaction.Execute(new[] { Step(firstTweak), Step(secondTweak, () => false) }, store, recorder);
        check(!failed.Succeeded && failed.RollbackCompleted && state[first].SameAs(Dword(1)) && !state[second].Exists &&
              journal.Load().Entries.Count == 0,
            "A transaction that rolls back leaves the system original and the journal empty");

        var succeeded = OptimizationTransaction.Execute(new[] { Step(firstTweak), Step(secondTweak) }, store, recorder);
        var entries = journal.Load().Entries;
        check(succeeded.Succeeded && entries.Count == 2 &&
              entries.Single(entry => entry.ActionId == "first").Before.SameAs(Dword(1)) &&
              !entries.Single(entry => entry.ActionId == "second").Before.Exists &&
              entries.All(entry => entry.Status == ChangeStatus.Applied && entry.Applied!.SameAs(Dword(0))),
            "A verified transaction journals every step it applied");

        var again = OptimizationTransaction.Execute(new[] { Step(firstTweak), Step(secondTweak) }, store, recorder);
        check(again.Succeeded && journal.Load().Entries.Count == 2 &&
              journal.Load().Entries.Single(entry => entry.ActionId == "first").Before.SameAs(Dword(1)),
            "Running the second workflow step over the first keeps one entry per target with the true original");

        // Sem diário gravável, a ação nem começa.
        var blockedState = new FakeSystemState();
        blockedState[first] = Dword(1);
        var blockedRecorder = Recorder(root, "wiring-transaction-blocked", blockedState, out var blockedJournal);
        blockedJournal.Append(Applied("other", Reg("Other"), Dword(1), Dword(0)));
        File.WriteAllText(blockedJournal.MainPath, "x");
        File.WriteAllText(blockedJournal.BackupPath, "y");
        var blockedTweak = FakeTweak(blockedState, first, "first");
        var blockedSettings = AppSettings.LoadFrom(Path.Combine(root, "wiring-transaction-blocked-settings.json"));
        var blocked = OptimizationTransaction.Execute(new[]
        {
            new OptimizationTransactionStep("first", "test::first", blockedTweak.CaptureState, () => blockedTweak.Write(true, blockedSettings),
                () => blockedTweak.Read() == true, blockedTweak.RestoreState, before => blockedTweak.CaptureState() == before,
                blockedTweak.PlanChanges(blockedSettings)),
        }, store, blockedRecorder);
        check(!blocked.Succeeded && blocked.FailedActionId == "first" && blockedState[first].SameAs(Dword(1)) &&
              blocked.Failure!.Contains("nada foi alterado", StringComparison.Ordinal) && blocked.RollbackCompleted,
            "An unwritable journal stops a transaction step before it changes anything");

        // Preparação: a trava não salva → compensação → nada fica no diário.
        var prepareState = new FakeSystemState();
        prepareState[first] = Dword(1);
        var prepareRecorder = Recorder(root, "wiring-prepare", prepareState, out var prepareJournal);
        var prepareSettings = AppSettings.LoadFrom(Path.Combine(root, "wiring-prepare-settings.json"));
        var prepareTweak = FakeTweak(prepareState, first, "first");
        OptimizationTransactionStep PrepareStep() => new(
            "first", "test::first", prepareTweak.CaptureState, () => prepareTweak.Write(true, prepareSettings),
            () => prepareTweak.Read() == true, prepareTweak.RestoreState, before => prepareTweak.CaptureState() == before,
            prepareTweak.PlanChanges(prepareSettings));
        var compensated = OptimizationPreparationService.Execute(new OptimizationLifecycle(), T0, "boot-1", new[] { PrepareStep() },
            store, _ => throw new IOException("falha simulada ao salvar a trava"), prepareRecorder);
        check(!compensated.Succeeded && compensated.Compensation?.Succeeded == true && prepareState[first].SameAs(Dword(1)) &&
              prepareJournal.Load().Entries.Count == 0,
            "A compensated preparation leaves no journal entry behind");
        var prepared = OptimizationPreparationService.Execute(new OptimizationLifecycle(), T0, "boot-1", new[] { PrepareStep() },
            store, _ => { }, prepareRecorder);
        check(prepared.Succeeded && prepareJournal.Load().Entries.Single().Applied!.SameAs(Dword(0)),
            "A verified preparation journals what button 1 changed");
    }

    private static void Dns(Action<bool, string> check, string root)
    {
        FakeDnsBackend Backend(string? failFor = null) => new(new[]
        {
            new NexDnsAdapterState("Ethernet", new[] { "192.0.2.53" }),
            new NexDnsAdapterState("Wi-Fi", Array.Empty<string>()),
        }) { FailOnCloudflareFor = failFor };
        var unused = new FakeSystemState();

        var backend = Backend();
        var recorder = Recorder(root, "wiring-dns", unused, out var journal);
        var store = new OptimizationRunSnapshotStore(Path.Combine(root, "wiring-dns-snapshots"));
        var applied = new NexDnsOptimizationEngine(backend, store, recorder).Apply("cloudflare", confirmed: true, dryRun: false);
        var entries = journal.Load().Entries;
        check(applied.Status == NexDnsRunStatus.Applied && entries.Count == 2 && entries.All(entry => entry.Target.Kind == ChangeKind.Dns) &&
              entries.Single(entry => entry.Target.Location == "Ethernet") is { } ethernet &&
              ethernet.Before.SameAs(ChangeValue.Of("192.0.2.53", ChangeDataKinds.DnsIpv4)) &&
              ethernet.Applied!.SameAs(ChangeValue.Of("1.1.1.1,1.0.0.1", ChangeDataKinds.DnsIpv4)) &&
              entries.Single(entry => entry.Target.Location == "Wi-Fi").Before is { Exists: true, Data: "" },
            "A DNS change journals each adapter with its previous servers, automatic included");

        var restored = new RestoreEngine(journal, new DnsStateAccessor(backend), () => T0, TestPolicy.Any).Run("teste");
        check(restored.Succeeded && restored.Restored.Count == 2 &&
              backend.States.Single(adapter => adapter.InterfaceAlias == "Ethernet").ServerAddresses.SequenceEqual(new[] { "192.0.2.53" }) &&
              backend.States.Single(adapter => adapter.InterfaceAlias == "Wi-Fi").ServerAddresses.Count == 0,
            "The restore engine returns journaled DNS to static and automatic adapters");

        var secondBackend = Backend();
        var secondRecorder = Recorder(root, "wiring-dns-own-restore", unused, out var secondJournal);
        var secondEngine = new NexDnsOptimizationEngine(secondBackend, store, secondRecorder);
        var secondRun = secondEngine.Apply("google", confirmed: true, dryRun: false);
        var ownRestore = secondEngine.Restore(secondRun.SnapshotId!, confirmed: true, dryRun: false);
        check(ownRestore.Status == NexDnsRunStatus.Applied && secondJournal.Load().Entries.Count == 0,
            "The engine's own DNS restore clears the journal entries it undid");

        var legacyBackend = Backend();
        var legacyRun = new NexDnsOptimizationEngine(legacyBackend, store, ChangeRecorder.Disabled).Apply("quad9", confirmed: true, dryRun: false);
        var lateRecorder = Recorder(root, "wiring-dns-legacy", unused, out var lateJournal);
        new NexDnsOptimizationEngine(legacyBackend, store, lateRecorder).Restore(legacyRun.SnapshotId!, confirmed: true, dryRun: false);
        check(lateJournal.Load().Entries.Count == 0 &&
              legacyBackend.States.Single(adapter => adapter.InterfaceAlias == "Ethernet").ServerAddresses.SequenceEqual(new[] { "192.0.2.53" }),
            "Restoring a DNS snapshot older than the journal never journals the provider as an original");

        var failingBackend = Backend("Wi-Fi");
        var failingRecorder = Recorder(root, "wiring-dns-rollback", unused, out var failingJournal);
        var rolledBack = new NexDnsOptimizationEngine(failingBackend, store, failingRecorder).Apply("cloudflare", confirmed: true, dryRun: false);
        check(rolledBack.Status == NexDnsRunStatus.Failed && rolledBack.Transaction?.RollbackCompleted == true &&
              failingJournal.Load().Entries.Count == 0,
            "A DNS change that rolls back leaves the journal empty");

        var dryRecorder = Recorder(root, "wiring-dns-dry", unused, out var dryJournal);
        new NexDnsOptimizationEngine(Backend(), store, dryRecorder).Apply("cloudflare", confirmed: true, dryRun: true);
        new NexDnsOptimizationEngine(Backend(), store, dryRecorder).Apply("cloudflare", confirmed: false, dryRun: false);
        check(dryJournal.Load().Entries.Count == 0 && !File.Exists(dryJournal.MainPath),
            "DNS previews and unconfirmed requests never reach the journal");
    }

    private static void GamePreferences(Action<bool, string> check, string root)
    {
        const string exe = @"C:\Games\Exemplo\Exemplo.exe";
        var store = new FakeGamePreferenceStore();
        store.Write(GamePreferenceRestoreService.GpuPreferenceKey, exe, new GamePreferenceRegistryValue(true, "GpuPreference=1;", 1));
        var pending = new Dictionary<string, GamePreferenceBackup>(StringComparer.OrdinalIgnoreCase);
        var recorder = Recorder(root, "wiring-game", new FakeSystemState(), out var journal);
        var service = new GamePreferenceRestoreService(store, pending, () => { }, recorder);

        service.ApplyTemporarily(exe, () =>
        {
            store.Write(GamePreferenceRestoreService.GpuPreferenceKey, exe, new GamePreferenceRegistryValue(true, "GpuPreference=2;", 1));
            store.Write(GamePreferenceRestoreService.CompatibilityFlagsKey, exe, new GamePreferenceRegistryValue(true, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE", 1));
        });
        var entries = journal.Load().Entries;
        check(entries.Count == 2 && entries.All(entry => entry.Target.Kind == ChangeKind.RegistryValue && entry.Target.Name == exe &&
                                                         entry.Target.Location.StartsWith(@"HKEY_USERS\" + UserSid + @"\", StringComparison.Ordinal)) &&
              entries.Single(entry => entry.Target.Location.EndsWith("UserGpuPreferences", StringComparison.Ordinal)).Before
                  .SameAs(ChangeValue.Of("GpuPreference=1;", ChangeDataKinds.String)) &&
              !entries.Single(entry => entry.Target.Location.EndsWith("Layers", StringComparison.Ordinal)).Before.Exists,
            "Game-session preferences are journaled per executable with their previous values");

        // O app fechou sem desfazer a sessão: o diário sozinho devolve as preferências.
        var restored = new RestoreEngine(journal, new GamePreferenceStateAccessor(store), () => T0, TestPolicy.Any).Run("teste");
        check(restored.Succeeded && store.Read(GamePreferenceRestoreService.GpuPreferenceKey, exe).Value == "GpuPreference=1;" &&
              !store.Read(GamePreferenceRestoreService.CompatibilityFlagsKey, exe).Exists,
            "Game-session preferences left behind by a crash are undone from the journal");

        pending.Clear();
        service.ApplyTemporarily(exe, () => store.Write(GamePreferenceRestoreService.GpuPreferenceKey, exe,
            new GamePreferenceRegistryValue(true, "GpuPreference=2;", 1)));
        var failures = service.RestoreAll();
        check(failures.Count == 0 && journal.Load().Entries.Count == 0 &&
              store.Read(GamePreferenceRestoreService.GpuPreferenceKey, exe).Value == "GpuPreference=1;",
            "Ending the game session restores the preferences and clears their journal entries");
    }

    private static void Quarantine(Action<bool, string> check, string root)
    {
        var now = DateTimeOffset.Parse("2026-10-29T12:00:00Z");
        var sandbox = Path.Combine(root, "wiring-clean");
        var source = Path.Combine(sandbox, "source");
        var quarantineRoot = Path.Combine(sandbox, "quarantine");
        Directory.CreateDirectory(source);
        string OldFile(string name, string contents)
        {
            var path = Path.Combine(source, name);
            File.WriteAllText(path, contents);
            File.SetLastWriteTimeUtc(path, now.AddDays(-1).UtcDateTime);
            return path;
        }

        var originalTemp = Environment.GetEnvironmentVariable("TEMP");
        var originalTmp = Environment.GetEnvironmentVariable("TMP");
        try
        {
            Environment.SetEnvironmentVariable("TEMP", source);
            Environment.SetEnvironmentVariable("TMP", source);
            var recorder = Recorder(root, "wiring-clean-journal", new FakeSystemState(), out var journal);
            var engine = new NexCleanQuarantineEngine(quarantineRoot, recorder);
            string[] Ids(NexCleanScan scan, params string[] paths) =>
                scan.Candidates.Where(candidate => paths.Contains(candidate.Path)).Select(candidate => candidate.Id).ToArray();

            var first = OldFile("first.tmp", "primeiro");
            var scan = engine.Scan(now);
            engine.Quarantine(scan, Ids(scan, first), confirmed: false, dryRun: false, now);
            engine.Quarantine(scan, Ids(scan, first), confirmed: true, dryRun: true, now);
            check(journal.Load().Entries.Count == 0 && File.Exists(first),
                "Unconfirmed and dry-run clean-ups never reach the journal");

            var run = engine.Quarantine(scan, Ids(scan, first), confirmed: true, dryRun: false, now);
            var entry = journal.Load().Entries.Single();
            check(!File.Exists(first) && entry.Target.Kind == ChangeKind.FileQuarantine && entry.Target.Name == run.SnapshotId &&
                  entry.Target.Location == Path.GetFullPath(quarantineRoot) && entry.ActionId == "clean" &&
                  entry.Before.Data == NexCleanQuarantineEngine.StateInPlace && entry.Applied!.Data == NexCleanQuarantineEngine.StateQuarantined,
                "A quarantine run is journaled as one small entry, not one per file");

            var accessor = new QuarantineStateAccessor(() => now);
            var restored = new RestoreEngine(journal, accessor, () => T0, TestPolicy.Any).Run("teste");
            check(restored.Succeeded && restored.Restored.Count == 1 && File.ReadAllText(first) == "primeiro" && journal.Load().Entries.Count == 0,
                "The restore engine returns quarantined files to their original paths");

            scan = engine.Scan(now);
            var second = engine.Quarantine(scan, Ids(scan, first), confirmed: true, dryRun: false, now);
            engine.Restore(second.SnapshotId!, confirmed: true, now);
            check(File.Exists(first) && journal.Load().Entries.Count == 0,
                "The clean-up engine's own restore clears the journal entry it undid");

            scan = engine.Scan(now);
            var third = engine.Quarantine(scan, Ids(scan, first), confirmed: true, dryRun: false, now);
            File.WriteAllText(first, "criado depois pela pessoa");
            var conflict = new RestoreEngine(journal, accessor, () => T0, TestPolicy.Any).Run("teste");
            check(conflict.Succeeded && conflict.Kept.Single().Entry.Target.Name == third.SnapshotId &&
                  File.ReadAllText(first) == "criado depois pela pessoa" &&
                  engine.SnapshotState(third.SnapshotId!) == NexCleanQuarantineEngine.StateBlocked,
                "A path recreated after the quarantine is kept as the person left it and never overwritten");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", originalTemp);
            Environment.SetEnvironmentVariable("TMP", originalTmp);
        }
    }
}
