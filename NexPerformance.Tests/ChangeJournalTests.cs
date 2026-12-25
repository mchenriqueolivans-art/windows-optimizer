using ResetExplode;
using static RestoreTestData;

static class ChangeJournalTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        var directory = Path.Combine(root, "journal-basic");
        var journal = new ChangeJournal(directory);
        check(journal.Load().Entries.Count == 0 && !File.Exists(journal.MainPath),
            "A journal that was never written reads as empty and creates no file");

        var transparency = Reg("EnableTransparency");
        journal.Append(new ChangeEntry("nex-transparency", "Desativar transparências", transparency,
            Dword(1), Dword(0), T0, ChangeStatus.Applied));
        var reloaded = new ChangeJournal(directory).Load();
        var first = reloaded.Entries.Single();
        check(first.ActionId == "nex-transparency" && first.Title == "Desativar transparências" &&
              first.Target == transparency && first.Target.Kind == ChangeKind.RegistryValue &&
              first.Before.SameAs(Dword(1)) && first.Applied!.SameAs(Dword(0)) &&
              first.TimestampUtc == T0 && first.Status == ChangeStatus.Applied && !reloaded.RecoveredFromBackup,
            "Journal entry round-trips id, title, kind, target, before, applied, timestamp and status");
        check(File.Exists(journal.MainPath) && File.Exists(journal.BackupPath) &&
              File.ReadAllText(journal.MainPath) == File.ReadAllText(journal.BackupPath) &&
              !Directory.EnumerateFiles(directory, "*.tmp").Any(),
            "Append leaves an identical recovery copy and no temporary file behind");

        journal.Append(new ChangeEntry("nex-transparency", "Desativar transparências", transparency,
            Dword(0), null, T0.AddMinutes(1), ChangeStatus.Pending));
        var pending = journal.Load().Entries.Single();
        check(pending.Before.SameAs(Dword(1)) && pending.Status == ChangeStatus.Pending && pending.Applied!.SameAs(Dword(0)),
            "Re-applying keeps the first before ever seen and the last confirmed applied value");

        var sameTargetOtherCase = transparency with { Location = transparency.Location.ToUpperInvariant(), Name = "enabletransparency" };
        journal.Append(new ChangeEntry("nex-transparency", "Desativar transparências", sameTargetOtherCase,
            Dword(7), Dword(2), T0.AddMinutes(2), ChangeStatus.Applied));
        var merged = journal.Load().Entries;
        check(merged.Count == 1 && merged[0].Before.SameAs(Dword(1)) && merged[0].Applied!.SameAs(Dword(2)) &&
              merged[0].TimestampUtc == T0.AddMinutes(2),
            "Entries for the same target merge case-insensitively and never overwrite the true original");

        var absent = Reg("StartupDelayInMSec");
        journal.Append(Applied("nex-startup-delay", absent, ChangeValue.Missing, Dword(0), 3));
        var absentEntry = journal.Load().Entries.Single(entry => entry.Target == absent);
        check(!absentEntry.Before.Exists && absentEntry.Before.SameAs(ChangeValue.Missing) && absentEntry.Applied!.Exists,
            "A value that did not exist before is representable and survives a reload");

        journal.Append(new ChangeEntry("nex-transparency", "Desativar transparências", transparency,
            Dword(1), Dword(1), T0.AddMinutes(4), ChangeStatus.Applied));
        check(journal.Load().Entries.Select(entry => entry.Target).SequenceEqual(new[] { absent }),
            "An applied value equal to the original leaves nothing to undo and drops the entry");

        var info = new ChangeTarget(ChangeKind.NonRestorable, "limpeza-temporarios");
        journal.Append(new ChangeEntry("limpeza-temporarios", "Arquivos temporários apagados", info,
            ChangeValue.Missing, ChangeValue.Of("12 arquivos", ChangeDataKinds.Info), T0.AddMinutes(5), ChangeStatus.Applied));
        var newestFirst = journal.Load().NewestFirst;
        check(newestFirst.Count == 2 && newestFirst[0].Target == info && newestFirst[1].Target == absent &&
              newestFirst[0].Sequence > newestFirst[1].Sequence,
            "Entries are replayable newest-first by a monotonic sequence");

        journal.Update(entries => entries.Select(entry => entry.Target == absent
            ? entry with { Status = ChangeStatus.Failed, Note = "acesso negado" }
            : entry));
        var updated = journal.Load().Entries.Single(entry => entry.Target == absent);
        check(updated.Status == ChangeStatus.Failed && updated.Note == "acesso negado" && journal.Load().Entries.Count == 2,
            "Status updates are persisted without losing other entries");

        // --- corruption recovery -------------------------------------------------------
        var corruptDirectory = Path.Combine(root, "journal-corrupt");
        var corrupt = new ChangeJournal(corruptDirectory);
        corrupt.Append(Applied("one", Reg("One"), Dword(1), Dword(0)));
        File.WriteAllText(corrupt.MainPath, "{ definitely broken");
        var recovered = corrupt.Load();
        check(recovered.RecoveredFromBackup && recovered.Entries.Single().ActionId == "one" &&
              !string.IsNullOrWhiteSpace(recovered.RecoveryNote),
            "A corrupt main journal falls back to the recovery copy");
        corrupt.Append(Applied("two", Reg("Two"), Dword(1), Dword(0), 1));
        var healed = corrupt.Load();
        check(!healed.RecoveredFromBackup && healed.Entries.Count == 2,
            "The next append after a recovery rewrites a healthy main journal with every entry");

        var tampered = File.ReadAllText(corrupt.MainPath).Replace("\"one\"", "\"eno\"");
        File.WriteAllText(corrupt.MainPath, tampered);
        var checksumRecovered = corrupt.Load();
        check(checksumRecovered.RecoveredFromBackup && checksumRecovered.Entries.Any(entry => entry.ActionId == "one"),
            "A main journal that still parses but fails its checksum is treated as corrupt");

        File.Delete(corrupt.MainPath);
        check(corrupt.Load() is { RecoveredFromBackup: true, Entries.Count: 2 },
            "A missing main journal is rebuilt from the recovery copy");

        File.WriteAllText(corrupt.MainPath, "garbage-main");
        File.WriteAllText(corrupt.BackupPath, "garbage-copy");
        var unreadable = false;
        try { corrupt.Load(); } catch (ChangeJournalException) { unreadable = true; }
        var appendRefused = false;
        try { corrupt.Append(Applied("three", Reg("Three"), Dword(1), Dword(0), 2)); }
        catch (ChangeJournalException) { appendRefused = true; }
        check(unreadable && appendRefused && File.ReadAllText(corrupt.MainPath) == "garbage-main" &&
              File.ReadAllText(corrupt.BackupPath) == "garbage-copy",
            "When both copies are unreadable the journal fails closed and overwrites neither");

        // --- size ----------------------------------------------------------------------
        var sizeDirectory = Path.Combine(root, "journal-size");
        var sized = new ChangeJournal(sizeDirectory);
        for (var round = 0; round < 40; round++)
            for (var index = 0; index < 5; index++)
                sized.Append(Applied("tweak-" + index, Reg("Value" + index), Dword(1), Dword(round + 2), round));
        check(sized.Load().Entries.Count == 5 && new FileInfo(sized.MainPath).Length < 4096 &&
              sized.Load().Entries.All(entry => entry.Before.SameAs(Dword(1)) && entry.Applied!.SameAs(Dword(41))),
            "Two hundred re-applications over five targets keep five entries in a file under 4 KB");

        // --- archive -------------------------------------------------------------------
        var archivePath = sized.Archive(T0.AddHours(1));
        check(archivePath is not null && File.Exists(archivePath) &&
              Path.GetDirectoryName(archivePath) == sized.ArchiveDirectory &&
              File.ReadAllText(archivePath).Contains("tweak-4", StringComparison.Ordinal) &&
              !File.Exists(sized.MainPath) && !File.Exists(sized.BackupPath) && sized.Load().Entries.Count == 0,
            "Archiving keeps the journal content in the archive folder and leaves an empty active journal");
        check(new ChangeJournal(Path.Combine(root, "journal-never")).Archive(T0) is null,
            "Archiving a journal that was never written does nothing");

        // --- every kind of change in the tweak catalog is representable ------------------
        var catalogTargets = new (ChangeTarget Target, ChangeValue Before, ChangeValue Applied)[]
        {
            (TrimAccessor.Target, TrimAccessor.Disabled, TrimAccessor.Enabled),
            (new(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate"), ChangeValue.Missing, Dword(1)),
            (new(ChangeKind.IfeoPerfOptions, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\jogo.exe\PerfOptions", "CpuPriorityClass"), ChangeValue.Missing, Dword(3)),
            (new(ChangeKind.ServiceStartType, "wuauserv"), ChangeValue.Of("demand", ChangeDataKinds.ServiceStart), ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart)),
            (new(ChangeKind.PowerSetting, "hibernate"), ChangeValue.Of("on"), ChangeValue.Of("off")),
            (new(ChangeKind.PowerScheme, "active-scheme"), ChangeValue.Of("381b4222-f694-41f0-9685-ff5bb260df2e", ChangeDataKinds.PowerScheme), ChangeValue.Of("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", ChangeDataKinds.PowerScheme)),
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINESYSTEMCurrentControlSetControlGraphicsDrivers", "HwSchMode"), Dword(1), Dword(2)),
            (new(ChangeKind.Dns, "Ethernet"), ChangeValue.Of("", ChangeDataKinds.DnsIpv4), ChangeValue.Of("1.1.1.1,1.0.0.1", ChangeDataKinds.DnsIpv4)),
            (new(ChangeKind.StartupItem, @"HKEY_USERS\" + UserSid + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "Programa"), ChangeValue.Missing, ChangeValue.Of("030000000000000000000000", ChangeDataKinds.Binary)),
            (new(ChangeKind.FileQuarantine, @"C:\Quarentena", "0123456789abcdef0123456789abcdef"), ChangeValue.Of("no-local-original", ChangeDataKinds.Quarantine), ChangeValue.Of("em-quarentena", ChangeDataKinds.Quarantine)),
            (new(ChangeKind.BootSetting, "{current}", "disabledynamictick"), ChangeValue.Missing, ChangeValue.Of("Yes")),
            (new(ChangeKind.PagefileSetting, "C:"), ChangeValue.Of("automatico"), ChangeValue.Of("16384-16384")),
            (new(ChangeKind.WindowsFeature, "DirectPlay"), ChangeValue.Of("Disabled"), ChangeValue.Of("Enabled")),
            (new(ChangeKind.ScheduledTaskState, @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser"), ChangeValue.Of("Ready"), ChangeValue.Of("Disabled")),
            (new(ChangeKind.DeviceOption, "compression"), ChangeValue.Of("1"), ChangeValue.Of("0")),
            (new(ChangeKind.Other, "outro"), ChangeValue.Of("a"), ChangeValue.Of("b")),
            (new(ChangeKind.NonRestorable, "logs-de-eventos"), ChangeValue.Missing, ChangeValue.Of("Logs limpos; cópia exportada", ChangeDataKinds.Info)),
        };
        var kinds = new ChangeJournal(Path.Combine(root, "journal-kinds"));
        kinds.Append(catalogTargets.Select((item, index) => Applied("kind-" + index, item.Target, item.Before, item.Applied, index)));
        var kindEntries = kinds.Load().Entries;
        check(Enum.GetValues<ChangeKind>().All(kind => catalogTargets.Any(item => item.Target.Kind == kind)) &&
              kindEntries.Count == catalogTargets.Length &&
              catalogTargets.All(item => kindEntries.Single(entry => entry.Target == item.Target) is { } entry &&
                                         entry.Before.SameAs(item.Before) && entry.Applied!.SameAs(item.Applied)),
            "Registry, policy, IFEO, service, power, DNS, startup, quarantine, BCD, pagefile, feature, task and non-restorable entries all round-trip");

        // --- targets -------------------------------------------------------------------
        var currentUser = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled");
        var machine = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
        var power = new ChangeTarget(ChangeKind.PowerScheme, "active-scheme");
        check(currentUser.ForUser(UserSid).Location == @"HKEY_USERS\" + UserSid + @"\Software\Microsoft\GameBar" &&
              machine.ForUser(UserSid) == machine && power.ForUser(UserSid) == power && currentUser.ForUser(null) == currentUser,
            "Current-user registry targets are journaled against the exact user hive; machine targets are untouched");
    }
}
