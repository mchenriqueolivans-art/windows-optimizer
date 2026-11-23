using ResetExplode;
using System.Diagnostics;
using static RestoreTestData;

static class ChangeRecorderTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        var userValue = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\BlackHoleTests", "UserValue");
        var machineValue = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\BlackHoleTests", "MachineValue");

        (ChangeJournal Journal, FakeSystemState State, ChangeRecorder Recorder, Func<int> Notifications) Arrange(string name)
        {
            var journal = new ChangeJournal(Path.Combine(root, name));
            var state = new FakeSystemState();
            var notifications = 0;
            return (journal, state, new ChangeRecorder(journal, state, () => T0, UserSid, () => notifications++), () => notifications);
        }

        // --- before → journal → apply → confirm ------------------------------------------
        var basic = Arrange("recorder-basic");
        basic.State[userValue] = Dword(1);
        var plan = new[]
        {
            new PlannedChange("sample", "Ajuste de exemplo", userValue),
            new PlannedChange("sample", "Ajuste de exemplo", machineValue),
        };
        ChangeEntry[]? seenDuringApply = null;
        basic.Recorder.Run(plan, () =>
        {
            seenDuringApply = basic.Journal.Load().Entries.ToArray();
            basic.State[userValue] = Dword(0);
            basic.State[machineValue] = Dword(2);
        });
        check(seenDuringApply is { Length: 2 } && seenDuringApply.All(entry => entry.Status == ChangeStatus.Pending && entry.Applied is null) &&
              seenDuringApply.Single(entry => entry.Target.Name == "UserValue").Before.SameAs(Dword(1)) &&
              !seenDuringApply.Single(entry => entry.Target.Name == "MachineValue").Before.Exists,
            "The before value is durably journaled before the change is applied");
        var recorded = basic.Journal.Load().Entries;
        check(recorded.Count == 2 && recorded.All(entry => entry.Status == ChangeStatus.Applied && entry.ActionId == "sample") &&
              recorded.Single(entry => entry.Target.Name == "UserValue") is { } user && user.Applied!.SameAs(Dword(0)) &&
              user.Target.Location == @"HKEY_USERS\" + UserSid + @"\Software\BlackHoleTests" &&
              recorded.Single(entry => entry.Target.Name == "MachineValue").Applied!.SameAs(Dword(2)) && basic.Notifications() == 1,
            "After applying, the journal holds the value the app applied against the exact target");

        basic.Recorder.Run(plan, () => basic.State[userValue] = Dword(5));
        check(basic.Journal.Load().Entries.Single(entry => entry.Target.Name == "UserValue") is { } reapplied &&
              reapplied.Before.SameAs(Dword(1)) && reapplied.Applied!.SameAs(Dword(5)),
            "Re-applying through the recorder keeps the true original");

        basic.Recorder.Run(plan, () =>
        {
            basic.State[userValue] = Dword(1);
            basic.State[machineValue] = ChangeValue.Missing;
        });
        check(basic.Journal.Load().Entries.Count == 0,
            "Putting every value back to its original through the recorder empties the journal");

        // --- known originals ---------------------------------------------------------------
        var legacy = Arrange("recorder-legacy");
        legacy.State[userValue] = Dword(0);
        legacy.Recorder.Run(new[] { new PlannedChange("sample", "Ajuste", userValue, Dword(1)) }, () => legacy.State[userValue] = Dword(1));
        check(legacy.Journal.Load().Entries.Count == 0 && legacy.Notifications() == 0,
            "Returning a value to an original saved by an earlier version leaves nothing to undo");
        legacy.Recorder.Run(new[] { new PlannedChange("sample", "Ajuste", userValue, Dword(1)) }, () => legacy.State[userValue] = Dword(0));
        check(legacy.Journal.Load().Entries.Single().Before.SameAs(Dword(1)),
            "An original saved by an earlier version becomes the journaled before");

        // --- fail closed ----------------------------------------------------------------------
        var broken = Arrange("recorder-broken");
        broken.State[userValue] = Dword(1);
        broken.Journal.Append(Applied("other", Reg("Other"), Dword(1), Dword(0)));
        File.WriteAllText(broken.Journal.MainPath, "x");
        File.WriteAllText(broken.Journal.BackupPath, "y");
        var appliedAnyway = false;
        var refused = false;
        try { broken.Recorder.Run(new[] { new PlannedChange("sample", "Ajuste", userValue) }, () => appliedAnyway = true); }
        catch (InvalidOperationException ex) { refused = ex.Message.Contains("nada foi alterado", StringComparison.Ordinal); }
        check(refused && !appliedAnyway, "When the journal cannot be written the change is not applied");
        var restoredAnyway = false;
        broken.Recorder.Run(new[] { new PlannedChange("sample", "Ajuste", userValue) }, () => restoredAnyway = true, restoring: true);
        check(restoredAnyway, "A broken journal never blocks an action that restores a previous state");

        var blocked = ChangeRecorder.Blocked("Abra o BLACK HOLE como administrador; nada foi alterado.");
        var blockedApplied = false;
        var blockedMessage = "";
        try { blocked.Run(plan, () => blockedApplied = true); }
        catch (InvalidOperationException ex) { blockedMessage = ex.Message; }
        var blockedRestored = false;
        blocked.Run(plan, () => blockedRestored = true, restoring: true);
        check(!blockedApplied && blockedMessage.Contains("administrador", StringComparison.Ordinal) && blockedRestored,
            "A blocked recorder refuses changes but lets restorations through");

        var disabledRan = false;
        ChangeRecorder.Disabled.Run(plan, () => disabledRan = true);
        check(disabledRan && !ChangeRecorder.Disabled.IsEnabled && ChangeRecorder.Ambient is null,
            "The disabled recorder runs the action without journaling, and tests never have an ambient journal");

        // --- failures during apply --------------------------------------------------------------
        var failing = Arrange("recorder-failing");
        failing.State[userValue] = Dword(1);
        var propagated = false;
        try
        {
            failing.Recorder.Run(plan, () =>
            {
                failing.State[userValue] = Dword(0);
                throw new IOException("falha simulada no meio");
            });
        }
        catch (IOException) { propagated = true; }
        var afterFailure = failing.Journal.Load().Entries;
        check(propagated && afterFailure.Single() is { Status: ChangeStatus.Applied } partialEntry &&
              partialEntry.Target.Name == "UserValue" && partialEntry.Applied!.SameAs(Dword(0)),
            "A change that fails midway still journals exactly what was left changed");

        var unread = Arrange("recorder-unread");
        unread.State[userValue] = Dword(1);
        unread.Recorder.Run(new[] { new PlannedChange("sample", "Ajuste", userValue) }, () =>
        {
            unread.State[userValue] = Dword(0);
            unread.State.FailReadsFor.Add(userValue.Key);
        });
        check(unread.Journal.Load().Entries.Single() is { Status: ChangeStatus.Pending, Applied: null } && unread.Notifications() == 1,
            "A change whose result cannot be re-read stays journaled as pending");

        var noisy = new ChangeRecorder(new ChangeJournal(Path.Combine(root, "recorder-noisy")), basic.State, () => T0, UserSid,
            () => throw new InvalidOperationException("agendador indisponível"));
        noisy.Run(new[] { new PlannedChange("sample", "Ajuste", machineValue) }, () => basic.State[machineValue] = Dword(9));
        check(noisy.Journal!.Load().Entries.Count == 1,
            "A failure preparing the automatic restore does not undo or hide a journaled change");

        // --- non-restorable ---------------------------------------------------------------------
        var informational = Arrange("recorder-info");
        informational.Recorder.RecordNonRestorable("limpeza-temporarios", "Arquivos temporários apagados", "10 arquivos · 2 MB");
        informational.Recorder.RecordNonRestorable("limpeza-temporarios", "Arquivos temporários apagados", "25 arquivos · 9 MB");
        check(informational.Journal.Load().Entries.Single() is { Target.Kind: ChangeKind.NonRestorable, Applied.Data: "25 arquivos · 9 MB" } &&
              informational.Notifications() == 0,
            "A declared non-restorable action is journaled once as information");

        // --- service start type (Windows Update block) ---------------------------------------------
        var configs = new Dictionary<string, ServiceStartConfig?>(StringComparer.OrdinalIgnoreCase)
        {
            ["wuauserv"] = new ServiceStartConfig(3, false),
            ["UsoSvc"] = new ServiceStartConfig(2, true),
            ["Fax"] = new ServiceStartConfig(4, false),
        };
        var commands = new List<ProcessStartInfo>();
        var exitCode = 0;
        var services = new ServiceStartTypeAccessor(name => configs.GetValueOrDefault(name), startInfo => { commands.Add(startInfo); return exitCode; });
        check(services.Read(ServiceStartTypeAccessor.TargetFor("wuauserv")).SameAs(ChangeValue.Of("demand", ChangeDataKinds.ServiceStart)) &&
              services.Read(ServiceStartTypeAccessor.TargetFor("UsoSvc")).Data == "delayed-auto" &&
              services.Read(ServiceStartTypeAccessor.TargetFor("Fax")).Data == "disabled" &&
              !services.Read(ServiceStartTypeAccessor.TargetFor("NaoExiste")).Exists && commands.Count == 0,
            "Service start types are read as stable names, and a missing service reads as absent");
        services.Write(ServiceStartTypeAccessor.TargetFor("wuauserv"), ChangeValue.Of("demand", ChangeDataKinds.ServiceStart));
        var command = commands.Single();
        check(Path.GetFileName(command.FileName) == "sc.exe" &&
              Path.GetDirectoryName(command.FileName) == Environment.GetFolderPath(Environment.SpecialFolder.System) &&
              command.ArgumentList.SequenceEqual(new[] { "config", "wuauserv", "start=", "demand" }) && !command.UseShellExecute,
            "Restoring a service start type issues only the fixed sc config operation without a shell");
        var rejected = 0;
        void MustReject(Action action) { try { action(); } catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { rejected++; } }
        MustReject(() => services.Write(ServiceStartTypeAccessor.TargetFor("wuauserv & calc"), ChangeValue.Of("demand")));
        MustReject(() => services.Write(ServiceStartTypeAccessor.TargetFor("wuauserv"), ChangeValue.Of("demand & calc")));
        MustReject(() => services.Write(ServiceStartTypeAccessor.TargetFor("wuauserv"), ChangeValue.Of("boot")));
        MustReject(() => services.Write(ServiceStartTypeAccessor.TargetFor("wuauserv"), ChangeValue.Missing));
        exitCode = 5;
        MustReject(() => services.Write(ServiceStartTypeAccessor.TargetFor("wuauserv"), ChangeValue.Of("disabled")));
        check(rejected == 5 && commands.Count == 2,
            "Unsafe service names, unknown start types and a refusal by Windows are all reported as failures");
    }
}
