using ResetExplode;
using System.Diagnostics;
using static RestoreTestData;

/// <summary>Leitores e gravadores novos (BCD, pagefile, recursos, tarefas) e a localização segura de programas.</summary>
static class TweakAccessorChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        // --- programas sempre pelo caminho absoluto do sistema ------------------------------
        check(SystemTools.SystemDirectory(@"C:\Windows", is64BitOs: true, is64BitProcess: false) == @"C:\Windows\Sysnative" &&
              SystemTools.SystemDirectory(@"C:\Windows", is64BitOs: true, is64BitProcess: true) == @"C:\Windows\System32" &&
              SystemTools.SystemDirectory(@"C:\Windows", is64BitOs: false, is64BitProcess: false) == @"C:\Windows\System32",
            "System tools resolve through Sysnative only for a 32-bit process on 64-bit Windows");
        var refused = new[] { "cmd.exe", "powershell.exe", @"..\bcdedit.exe", "reg.exe", "netsh.exe", "" }.All(name =>
        {
            try { SystemTools.PathOf(name, @"C:\Windows\System32"); return false; }
            catch (ArgumentException) { return true; }
        });
        var info = SystemTools.StartInfo("bcdedit.exe", new[] { "/enum", "{current}" }, @"C:\Windows\System32");
        check(refused && info.FileName == @"C:\Windows\System32\bcdedit.exe" && !info.UseShellExecute && info.CreateNoWindow &&
              info.ArgumentList.SequenceEqual(new[] { "/enum", "{current}" }) && string.IsNullOrEmpty(info.Arguments),
            "Only allow-listed system programs start, by absolute path, with list arguments and no shell");

        // --- BCD --------------------------------------------------------------------------------
        const string english = "Windows Boot Loader\r\n-------------------\r\nidentifier              {current}\r\nuseplatformclock        Yes\r\nnx                      OptIn\r\n";
        const string portuguese = "Carregador\r\nidentificador           {current}\r\ndisabledynamictick      Não\r\n";
        check(BootSettingAccessor.Parse(english, "useplatformclock").SameAs(ChangeValue.Of("Yes")) &&
              BootSettingAccessor.Parse(english, "disabledynamictick") is { Exists: false } &&
              BootSettingAccessor.Parse(portuguese, "disabledynamictick").SameAs(ChangeValue.Of("No")),
            "BCD values parse in English and Portuguese, absent means not set");
        var unknownBool = false;
        try { BootSettingAccessor.Parse("useplatformclock   Talvez\r\n", "useplatformclock"); }
        catch (InvalidOperationException) { unknownBool = true; }
        check(unknownBool, "An unrecognised BCD value is a read failure, never a guess");

        var tools = new FakeTools();
        tools.Bcd["useplatformclock"] = "Yes";
        // BitLocker confirmado desligado: sem isso o gravador do BCD recusa (auditoria BUGS 9).
        var bcd = new BootSettingAccessor(tools.Run, @"C:\Windows\System32", () => false);
        var clock = BootSettingAccessor.TargetFor("useplatformclock");
        bcd.Write(clock, ChangeValue.Missing);
        bcd.Write(BootSettingAccessor.TargetFor("disabledynamictick"), ChangeValue.Of("Yes"));
        check(!tools.Bcd.ContainsKey("useplatformclock") && bcd.Read(BootSettingAccessor.TargetFor("disabledynamictick")).SameAs(ChangeValue.Of("Yes")) &&
              tools.Calls.Any(call => call.Args.SequenceEqual(new[] { "/deletevalue", "{current}", "useplatformclock" })) &&
              tools.Calls.Any(call => call.Args.SequenceEqual(new[] { "/set", "{current}", "disabledynamictick", "yes" })) &&
              tools.Calls.All(call => call.File == @"C:\Windows\System32\bcdedit.exe"),
            "BCD writes use /set and /deletevalue on {current} only");
        var callsBefore = tools.Calls.Count;
        var forbiddenBcd = new[] { "hypervisorlaunchtype", "testsigning", "nointegritychecks", "nx" }.All(name =>
        {
            try { bcd.Write(new ChangeTarget(ChangeKind.BootSetting, "{current}", name), ChangeValue.Of("No")); return false; }
            catch (InvalidOperationException) { return true; }
        });
        var otherEntry = false;
        try { bcd.Write(new ChangeTarget(ChangeKind.BootSetting, "{bootmgr}", "useplatformclock"), ChangeValue.Missing); }
        catch (InvalidOperationException) { otherEntry = true; }
        check(forbiddenBcd && otherEntry && tools.Calls.Count == callsBefore,
            "The BCD writer refuses hypervisor, signing, integrity and nx values and other entries without running bcdedit");

        // --- pagefile ------------------------------------------------------------------------------
        var manual = PagefileValue.Parse(@"manual|D:\pagefile.sys=0-0|C:\pagefile.sys=8192-8192");
        check(PagefileValue.Parse("auto").Automatic && manual.Serialize() == @"manual|C:\pagefile.sys=8192-8192|D:\pagefile.sys=0-0" &&
              PagefileValue.Parse(manual.Serialize()).Serialize() == manual.Serialize() && manual.Entries.Count == 2,
            "Pagefile state round-trips through its journal text");
        check(new[] { "manual", "manual|", "none", "", @"manual|C:\other.sys=1-1", @"manual|C:\pagefile.sys=9-1", @"manual|C:\pagefile.sys=1-1|c:\pagefile.sys=2-2" }
                  .All(text => !PagefileValue.TryParse(text, out _)),
            "Pagefile text outside the strict format (or with no pagefile at all) is refused");

        const long gb = 1024L * 1024 * 1024;
        var profile = TweakTestData.Desktop();
        // Antes: tamanho fixo = RAM entre 8 e 16 GB. Agora (auditoria I6): inicial = RAM, máximo = max(3x RAM, 16 GB).
        check(PagefilePlanner.SizesFor(4 * gb) == (4096, 16384) && PagefilePlanner.SizesFor(12 * gb) == (12288, 36864) && PagefilePlanner.SizesFor(64 * gb) == (16384, 196608),
            "Pagefile initial size is the RAM (capped at 16 GB) and the maximum three times the RAM (at least 16 GB)");
        var planned = PagefilePlanner.Plan(PagefileValue.Auto, profile with { RamBytes = 32 * gb });
        check(planned.Skip is null && planned.Desired!.Serialize() == @"manual|C:\pagefile.sys=16384-98304",
            "Automatic pagefile becomes a RAM-sized pagefile that can grow on the system drive");
        var keepsOthers = PagefilePlanner.Plan(PagefileValue.Parse(@"manual|C:\pagefile.sys=2048-4096|D:\pagefile.sys=1024-1024"), profile);
        check(keepsOthers.Desired!.Serialize() == @"manual|C:\pagefile.sys=16384-49152|D:\pagefile.sys=1024-1024",
            "Only the system drive pagefile changes; other drives keep theirs");
        // 100 GB de disco, 20 GB livres + 2 GB de paginação atual - 16 GB novos = 6 GB < 15 GB.
        var tight = PagefilePlanner.Plan(PagefileValue.Auto, profile with
        {
            SystemDriveTotalBytes = 100 * gb, SystemDriveFreeBytes = 20 * gb, SystemPagefileAllocatedBytes = 2 * gb,
        });
        var roomy = PagefilePlanner.Plan(PagefileValue.Auto, profile with
        {
            SystemDriveTotalBytes = 100 * gb, SystemDriveFreeBytes = 40 * gb, SystemPagefileAllocatedBytes = 2 * gb,
        });
        check(tight.Desired is null && tight.Skip!.Contains("15%") && roomy.Desired is not null,
            "Pagefile stays automatic when the system drive would drop below 15% free");

        var backend = new FakePagefile();
        var pagefile = new PagefileAccessor(backend);
        var removal = new[] { ChangeValue.Missing, ChangeValue.Of("manual"), ChangeValue.Of("none") }.All(value =>
        {
            try { pagefile.Write(PagefileAccessor.Target, value); return false; }
            catch (InvalidOperationException) { return true; }
        });
        check(removal && backend.Writes == 0, "The pagefile writer never removes the pagefile");

        // --- recursos do Windows (DISM) -------------------------------------------------------
        check(WindowsFeatureAccessor.Parse("State : Enable Pending").SameAs(ChangeValue.Of("Enabled")) &&
              WindowsFeatureAccessor.Parse("Feature Name : NetFx3\r\nState : Disabled with Payload Removed\r\n").SameAs(ChangeValue.Of("Disabled")),
            "DISM feature state maps pending and payload-removed states to Enabled/Disabled");
        tools.Features["NetFx3"] = "Disabled";
        var features = new WindowsFeatureAccessor(tools.Run, @"C:\Windows\System32");
        var netFx = WindowsFeatureAccessor.TargetFor("NetFx3");
        features.Write(netFx, ChangeValue.Of("Enabled"));
        var enableCall = tools.Calls.Last();
        check(features.Read(netFx).SameAs(ChangeValue.Of("Enabled")) && enableCall.File == @"C:\Windows\System32\dism.exe" &&
              enableCall.Args.Contains("/English") && enableCall.Args.Contains("/NoRestart") && enableCall.Args.Contains("/FeatureName:NetFx3") &&
              !enableCall.Args.Contains("/All"),
            "Enabling a feature runs DISM in English, without restart and without /All, and treats 3010 as success");
        var hyperV = false;
        try { features.Write(WindowsFeatureAccessor.TargetFor("Microsoft-Hyper-V-All"), ChangeValue.Of("Disabled")); }
        catch (InvalidOperationException) { hyperV = true; }
        check(hyperV && features.Read(WindowsFeatureAccessor.TargetFor("DirectPlay")) is { Exists: false },
            "Features outside the catalog are refused; an absent feature reads as missing");

        // --- tarefas agendadas -----------------------------------------------------------------
        var consolidator = CatalogTargets.ScheduledTasks[2];
        tools.Tasks[consolidator] = true;
        // A ausência só vale confirmada pelo Agendador (auditoria BUGS 3).
        var tasks = new ScheduledTaskAccessor(tools.Run, @"C:\Windows\System32", task => tools.Tasks.ContainsKey(task));
        var taskTarget = ScheduledTaskAccessor.TargetFor(consolidator);
        var wasEnabled = tasks.Read(taskTarget);
        tasks.Write(taskTarget, ChangeValue.Of("Disabled"));
        var disableCall = tools.Calls.Last();
        check(wasEnabled.SameAs(ChangeValue.Of("Enabled")) && tasks.Read(taskTarget).SameAs(ChangeValue.Of("Disabled")) &&
              disableCall.Args.SequenceEqual(new[] { "/Change", "/TN", consolidator, "/DISABLE" }) &&
              disableCall.File == @"C:\Windows\System32\schtasks.exe",
            "Scheduled task state is read from the task XML (trigger flags ignored) and changed with schtasks");
        var unknownTask = false;
        try { tasks.Write(ScheduledTaskAccessor.TargetFor(@"\Microsoft\Windows\Defender\Scan"), ChangeValue.Of("Disabled")); }
        catch (InvalidOperationException) { unknownTask = true; }
        check(unknownTask && tasks.Read(ScheduledTaskAccessor.TargetFor(CatalogTargets.ScheduledTasks[0])) is { Exists: false },
            "Tasks outside the catalog are refused; a task that does not exist reads as missing");

        // --- winget ----------------------------------------------------------------------------
        var files = new FakeFiles();
        files.Dirs[@"C:\Program Files\WindowsApps"] = new[]
        {
            @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.21.0.0_x64__8wekyb3d8bbwe",
            @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.24.3.0_x64__8wekyb3d8bbwe",
            @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_9.9.9.9_x64__evilpublisher",
        };
        foreach (var directory in files.Dirs[@"C:\Program Files\WindowsApps"]) files.Files.Add(directory + @"\winget.exe");
        check(WingetLocator.Find(files, @"C:\Program Files", @"C:\Users\u\AppData\Local") ==
              @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.24.3.0_x64__8wekyb3d8bbwe\winget.exe",
            "winget is the newest Microsoft-published App Installer package, never another publisher");
        var planted = new FakeFiles();
        planted.Files.Add(@"C:\Users\u\AppData\Local\Microsoft\WindowsApps\winget.exe");
        var alias = new FakeFiles();
        alias.Files.Add(@"C:\Users\u\AppData\Local\Microsoft\WindowsApps\winget.exe");
        alias.Reparse.Add(@"C:\Users\u\AppData\Local\Microsoft\WindowsApps\winget.exe");
        check(WingetLocator.Find(planted, @"C:\Program Files", @"C:\Users\u\AppData\Local") is null &&
              WingetLocator.Find(alias, @"C:\Program Files", @"C:\Users\u\AppData\Local") == @"C:\Users\u\AppData\Local\Microsoft\WindowsApps\winget.exe",
            "A plain winget.exe planted in the user's folder is ignored; only the app execution alias is accepted");
        var install = WingetLocator.InstallStartInfo(@"C:\x\winget.exe", "Microsoft.VCRedist.2015+.x64");
        var otherPackage = false;
        try { WingetLocator.InstallStartInfo(@"C:\x\winget.exe", "Evil.Package"); }
        catch (ArgumentException) { otherPackage = true; }
        check(otherPackage && !install.UseShellExecute && install.ArgumentList.Contains("--exact") && install.ArgumentList.Contains("--silent") &&
              install.ArgumentList[2] == "Microsoft.VCRedist.2015+.x64",
            "winget installs only catalog packages with fixed arguments");
    }

    private sealed class FakeFiles : WingetLocator.IFileSystem
    {
        public Dictionary<string, string[]> Dirs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Reparse { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IEnumerable<string> Directories(string path) =>
            Dirs.TryGetValue(path, out var list) ? list : throw new UnauthorizedAccessException("sem acesso");
        public bool FileExists(string path) => Files.Contains(path);
        public bool IsReparsePoint(string path) => Reparse.Contains(path);
    }
}
