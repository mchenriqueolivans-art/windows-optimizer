using ResetExplode;
using static RestoreTestData;

static class BaselineTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        // --- the tweak list is the catalog of what the app knows how to change ----------
        var tweaks = WindowsTweaks.All();
        check(tweaks.All(tweak => tweak.Targets.Count > 0 &&
                                  tweak.Targets.All(target => !string.IsNullOrWhiteSpace(target.BackupKey) &&
                                                              !string.IsNullOrWhiteSpace(target.Target.Location))),
            "Every Windows tweak declares the exact targets it changes");
        var emptySettings = new AppSettings();
        var catalog = WindowsTweaks.KnownTargets(emptySettings);
        check(catalog.Count == tweaks.Sum(tweak => tweak.Targets.Count) &&
              catalog.Select(change => change.Target.Key).Distinct().Count() == catalog.Count &&
              catalog.Any(change => change.ActionId == "hags" && change.Target.Kind == ChangeKind.RegistryValue &&
                                    change.Target.Location == @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers" &&
                                    change.Target.Name == "HwSchMode") &&
              catalog.Any(change => change.ActionId == "power" && change.Target.Kind == ChangeKind.PowerSetting) &&
              catalog.Count(change => change.ActionId == "nex-animations") == 3 &&
              catalog.All(change => change.KnownBefore is null),
            "The baseline catalog is derived from the tweak list, one distinct target per changed value");

        var legacySettings = new AppSettings();
        legacySettings.TweakBackup["nex-transparency"] = "1";
        legacySettings.TweakBackup["nex-startup-delay"] = "<ausente>";
        legacySettings.TweakBackup["power"] = null;
        legacySettings.TweakBackup["mouse.MouseSpeed"] = "1";
        var legacyCatalog = WindowsTweaks.KnownTargets(legacySettings);
        check(legacyCatalog.Single(change => change.ActionId == "nex-transparency").KnownBefore!.SameAs(Dword(1)) &&
              legacyCatalog.Single(change => change.ActionId == "nex-startup-delay").KnownBefore is { Exists: false } &&
              legacyCatalog.Single(change => change.ActionId == "power").KnownBefore is null &&
              legacyCatalog.Single(change => change.Target.Name == "MouseSpeed").KnownBefore!.SameAs(ChangeValue.Of("1", ChangeDataKinds.String)),
            "Originals already saved by earlier versions are honoured as the true before");

        // --- first run captures everything -----------------------------------------------
        var state = new FakeSystemState();
        foreach (var change in catalog) state[change.Target] = ChangeValue.Of("original", ChangeDataKinds.String);
        var absentTarget = catalog.Single(change => change.ActionId == "nex-startup-delay").Target;
        state[absentTarget] = ChangeValue.Missing;
        var summaryCalls = 0;
        IReadOnlyDictionary<string, string> Summary()
        {
            summaryCalls++;
            return new Dictionary<string, string> { ["Processador"] = "CPU de teste", ["Memória RAM"] = "16 GB" };
        }

        var store = new MachineBaselineStore(Path.Combine(root, "baseline"));
        check(store.Load() is null, "No baseline exists before the first run");
        var first = store.CaptureIfMissing(catalog, state, Summary, T0, UserSid);
        var saved = new MachineBaselineStore(Path.Combine(root, "baseline")).Load()!;
        check(first.Created && first.AddedTargets == catalog.Count && saved.Entries.Count == catalog.Count &&
              saved.CapturedAtUtc == T0 && saved.Machine["Processador"] == "CPU de teste" && summaryCalls == 1 &&
              saved.Entries.Where(entry => entry.Target.Key != absentTarget.ForUser(UserSid).Key)
                  .All(entry => entry.Original!.SameAs(ChangeValue.Of("original", ChangeDataKinds.String))),
            "First run stores the original value of every known target plus the machine summary");
        check(saved.Entries.Single(entry => entry.Target.Key == absentTarget.ForUser(UserSid).Key).Original is { Exists: false } &&
              saved.Entries.Count(entry => entry.Target.Location.StartsWith(@"HKEY_USERS\" + UserSid, StringComparison.Ordinal)) ==
                  catalog.Count(change => change.Target.Location.StartsWith("HKEY_CURRENT_USER", StringComparison.Ordinal)) &&
              !saved.Entries.Any(entry => entry.Target.Location.StartsWith("HKEY_CURRENT_USER", StringComparison.Ordinal)),
            "The baseline records absent values and pins current-user targets to the exact user hive");

        // --- idempotent --------------------------------------------------------------------
        foreach (var change in catalog) state[change.Target] = ChangeValue.Of("changed-by-app", ChangeDataKinds.String);
        var second = store.CaptureIfMissing(catalog, state, Summary, T0.AddDays(3), UserSid);
        var afterSecond = store.Load()!;
        check(!second.Created && second.AddedTargets == 0 && summaryCalls == 1 && afterSecond.CapturedAtUtc == T0 &&
              afterSecond.Entries.Count == catalog.Count &&
              afterSecond.Entries.All(entry => entry.Original is { } original && !original.SameAs(ChangeValue.Of("changed-by-app", ChangeDataKinds.String))),
            "A second run never overwrites the first baseline");

        // --- a tweak added later extends the baseline ---------------------------------------
        var newTarget = new ChangeTarget(ChangeKind.ServiceStartType, "wuauserv");
        state[newTarget] = ChangeValue.Of("demand", ChangeDataKinds.ServiceStart);
        var extended = store.CaptureIfMissing(
            catalog.Append(new PlannedChange("windows-update", "Bloquear Windows Update", newTarget)).ToArray(),
            state, Summary, T0.AddDays(4), UserSid);
        var afterExtension = store.Load()!;
        check(!extended.Created && extended.AddedTargets == 1 && afterExtension.Entries.Count == catalog.Count + 1 &&
              afterExtension.Entries.Single(entry => entry.Target == newTarget).Original!.SameAs(ChangeValue.Of("demand", ChangeDataKinds.ServiceStart)) &&
              afterExtension.CapturedAtUtc == T0,
            "A target added to the catalog later is appended without touching earlier originals");

        // --- known originals win over the current reading ------------------------------------
        var priorityState = new FakeSystemState();
        var legacyTarget = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\Legacy", "Value");
        var journaledTarget = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\Journaled", "Value");
        priorityState[legacyTarget] = Dword(0);
        priorityState[journaledTarget] = Dword(0);
        var priorityJournal = new ChangeJournal(Path.Combine(root, "baseline-journal"));
        priorityJournal.Append(Applied("journaled", journaledTarget.ForUser(UserSid), Dword(5), Dword(0)));
        var priorityStore = new MachineBaselineStore(Path.Combine(root, "baseline-priority"));
        priorityStore.CaptureIfMissing(new[]
        {
            new PlannedChange("legacy", "Legado", legacyTarget, Dword(9)),
            new PlannedChange("journaled", "No diário", journaledTarget, Dword(7)),
        }, priorityState, Summary, T0, UserSid, priorityJournal.Load());
        var priority = priorityStore.Load()!;
        check(priority.Entries.Single(entry => entry.ActionId == "legacy").Original!.SameAs(Dword(9)) &&
              priority.Entries.Single(entry => entry.ActionId == "journaled").Original!.SameAs(Dword(5)),
            "An already-changed target takes its original from the journal or the saved backup, not from the changed value");

        // --- a failed reading is recorded and retried ----------------------------------------
        var flakyState = new FakeSystemState();
        var flakyTarget = new ChangeTarget(ChangeKind.Dns, "Ethernet");
        flakyState[flakyTarget] = ChangeValue.Of("192.0.2.53", ChangeDataKinds.DnsIpv4);
        flakyState.FailReadsFor.Add(flakyTarget.Key);
        var flakyStore = new MachineBaselineStore(Path.Combine(root, "baseline-flaky"));
        var flakyPlan = new[] { new PlannedChange("dns", "DNS IPv4", flakyTarget) };
        flakyStore.CaptureIfMissing(flakyPlan, flakyState, Summary, T0);
        var failedEntry = flakyStore.Load()!.Entries.Single();
        flakyState.FailReadsFor.Clear();
        var retried = flakyStore.CaptureIfMissing(flakyPlan, flakyState, Summary, T0.AddDays(1));
        check(failedEntry.Original is null && !string.IsNullOrWhiteSpace(failedEntry.ReadFailure) &&
              retried.AddedTargets == 1 && flakyStore.Load()!.Entries.Single() is { ReadFailure: null, Original.Data: "192.0.2.53" },
            "A target that could not be read is recorded as unread and captured on a later run");

        // --- corruption ----------------------------------------------------------------------
        File.WriteAllText(store.MainPath, "{ broken");
        check(store.Load()!.Entries.Count == catalog.Count + 1, "A corrupt baseline falls back to its recovery copy");
        File.WriteAllText(store.BackupPath, "also broken");
        var refused = false;
        try { store.CaptureIfMissing(catalog, state, Summary, T0.AddDays(9), UserSid); }
        catch (InvalidDataException) { refused = true; }
        check(refused && File.ReadAllText(store.MainPath) == "{ broken" && File.ReadAllText(store.BackupPath) == "also broken",
            "An unreadable baseline is never silently replaced by a later reading");
    }
}
