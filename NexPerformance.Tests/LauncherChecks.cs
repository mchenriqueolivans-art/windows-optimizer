using ResetExplode;
using System.Diagnostics;
using System.Security.Cryptography;

/// <summary>
/// Auditoria R5: o lançador nativo. A parte de C# (contrato, instalação) é conferida em memória; o lançador de VERDADE
/// é compilado com o MSVC na variante de teste (manifesto asInvoker, sem janelas) e roda SEM administrador contra um
/// filho de teste numa pasta temporária. Nada roda elevado e nada fora da pasta temporária é tocado.
/// </summary>
static class LauncherChecks
{
    public static void Run(Action<bool, string> check)
    {
        ContractChecks(check);
        PayloadChecks(check);
        RealLauncherChecks(check);
    }

    private static void ContractChecks(Action<bool, string> check)
    {
        const string core = @"C:\Program Files\BLACK HOLE\BlackHole.Core.exe";
        var none = Array.Empty<string>();
        check(LauncherContract.Decide(core, elevated: true, isSystem: false, launchedByLauncher: true, none, true) == LaunchDecision.Continue &&
              LauncherContract.Decide(core, elevated: true, isSystem: false, launchedByLauncher: false, none, true) == LaunchDecision.Refuse &&
              LauncherContract.Decide(core, elevated: true, isSystem: false, launchedByLauncher: true, new[] { "CORECLR_PROFILER" }, true) == LaunchDecision.Refuse,
            "R5: the published core does elevated work only when opened by the launcher with a clean environment");
        check(LauncherContract.Decide(core, elevated: false, isSystem: false, launchedByLauncher: false, none, true) == LaunchDecision.RelaunchThroughLauncher &&
              LauncherContract.Decide(core, elevated: false, isSystem: false, launchedByLauncher: false, none, false) == LaunchDecision.Continue,
            "R5: the core opened directly (asInvoker, no admin) hands over to the launcher next to it");
        check(LauncherContract.Decide(@"C:\ProgramData\BlackHole\Restauracao\restaurador\BlackHole.Core.exe", elevated: true, isSystem: true,
                  launchedByLauncher: false, none, false) == LaunchDecision.Continue &&
              LauncherContract.Decide(@"C:\dev\ResetExplode.exe", elevated: true, isSystem: false, launchedByLauncher: false, none, false) == LaunchDecision.Continue,
            "R5: the SYSTEM logon task runs the core directly (its environment is SYSTEM's, not the person's HKCU); the dev build is unchanged");
        check(new[] { "CORECLR_ENABLE_PROFILING", "coreclr_profiler_path_64", "DOTNET_STARTUP_HOOKS", "dotnet_gcServer", "COMPlus_EnableDiagnostics",
                      "COREHOST_TRACEFILE" }.All(LauncherContract.IsDangerous) &&
              !LauncherContract.IsDangerous("PATH") && !LauncherContract.IsDangerous("DOTNETX") && !LauncherContract.IsDangerous("MY_DOTNET_"),
            "R5: CORECLR_*, COREHOST_*, DOTNET_* and COMPlus_* (any case) are the variables the launcher removes");
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { core };
        check(LauncherProcesses.IsLauncher(@"C:\Program Files\BLACK HOLE\BlackHole.exe", installed.Contains) &&
              !LauncherProcesses.IsLauncher(core, installed.Contains) &&
              !LauncherProcesses.IsLauncher(@"C:\Program Files\Antigo\BlackHole.exe", installed.Contains),
            "R5: closing open copies (install/uninstall) waits for the cores, not for their windowless launchers (an old single-exe install still counts)");
        var task = RestoreTaskPlanner.Define(@"C:\ProgramData\BlackHole\Restauracao\restaurador\BlackHole.Core.exe", RestoreTestData.UserSid).ToXml();
        check(task.Contains("<UserId>S-1-5-18</UserId>", StringComparison.Ordinal) && task.Contains("BlackHole.Core.exe", StringComparison.Ordinal),
            "R5: the logon task runs the deployed core as SYSTEM (S-1-5-18), whose environment no unprivileged program can write");
    }

    private static void PayloadChecks(Action<bool, string> check)
    {
        const string downloads = @"C:\Users\Fulano\Downloads\BlackHole";
        var core = downloads + @"\BlackHole.Core.exe";
        var present = new HashSet<string>(InstallPayload.Companions.Select(name => downloads + "\\" + name)
            .Append(core).Append(downloads + @"\BlackHole.exe"), StringComparer.OrdinalIgnoreCase);
        var selection = InstallPayload.Select(core, present.Contains);
        check(selection.IsComplete && selection.Files[0] == new PayloadFile(core, SetupPaths.CoreExecutableName) &&
              selection.Files[1] == new PayloadFile(downloads + @"\BlackHole.exe", SetupPaths.ExecutableName) &&
              selection.Files.Count == 2 + InstallPayload.Companions.Count,
            "R5: the install copies the .NET core as BlackHole.Core.exe and the native launcher next to it as BlackHole.exe");
        present.Remove(downloads + @"\BlackHole.exe");
        check(InstallPayload.Select(core, present.Contains).Missing.SequenceEqual(new[] { SetupPaths.ExecutableName }),
            "R5: an install without the launcher is incomplete (reported by name)");
        var layout = SetupLayout.For(@"C:\Program Files", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs", @"C:\Users\Public\Desktop");
        var plan = InstallPlanner.Plan(layout, core, selection.Files, 1, new Version(1, 0, 0), new DateTime(2026, 11, 23), false);
        check(plan.Shortcuts.All(shortcut => shortcut.TargetPath == layout.InstalledExecutable) &&
              layout.InstalledExecutable.EndsWith(@"\BlackHole.exe", StringComparison.Ordinal) &&
              layout.InstalledCore.EndsWith(@"\BlackHole.Core.exe", StringComparison.Ordinal) &&
              plan.UninstallValues.Single(value => value.Name == "UninstallString").Value is string uninstall &&
              uninstall == "\"" + layout.InstalledExecutable + "\" --uninstall",
            "R5: shortcuts and Add/Remove Programs point at the launcher (which elevates and cleans the environment)");
        var publish = Fix2Checks.Source("publish.ps1");
        var profile = Fix2Checks.Source(Path.Combine("Properties", "PublishProfiles", "BlackHole.pubxml"));
        check(publish.Contains("build-launcher.ps1", StringComparison.Ordinal) && publish.Contains("BlackHole.Core.exe", StringComparison.Ordinal) &&
              profile.Contains("<AssemblyName>BlackHole.Core</AssemblyName>", StringComparison.Ordinal) &&
              profile.Contains("app.core.manifest", StringComparison.Ordinal) &&
              Fix2Checks.Source("app.core.manifest").Contains("level=\"asInvoker\"", StringComparison.Ordinal) &&
              Fix2Checks.Source(Path.Combine("Launcher", "launcher.manifest")).Contains("level=\"requireAdministrator\"", StringComparison.Ordinal) &&
              Fix2Checks.Source(Path.Combine("Launcher", "launcher.test.manifest")).Contains("level=\"asInvoker\"", StringComparison.Ordinal) &&
              Fix2Checks.Source("Elevation.cs").Contains("Verb = \"runas\"", StringComparison.Ordinal) &&
              Fix2Checks.Source("Elevation.cs").Contains("SetupPaths.ExecutableName", StringComparison.Ordinal),
            "R5: publish.ps1 ships the launcher as BlackHole.exe (requireAdministrator) and the .NET app as BlackHole.Core.exe (asInvoker); a non-elevated copy reopens through the launcher");

        // I6 com o app elevado: link, atalho do Diagnóstico e reabertura do próprio app nunca por ShellExecute elevado.
        var link = LinkOpener.StartInfo("https://blackholecup.com.br/loja?produto=hermes,mensal");
        bool LinkRejected(string url)
        {
            try { LinkOpener.StartInfo(url); return false; }
            catch (ArgumentException) { return true; }
        }
        check(!link.UseShellExecute && link.FileName.EndsWith(@"\rundll32.exe", StringComparison.OrdinalIgnoreCase) &&
              Path.IsPathFullyQualified(link.FileName) && link.ArgumentList.Count == 2 && link.ArgumentList[0] == "url.dll,FileProtocolHandler" &&
              link.ArgumentList[1] == "https://blackholecup.com.br/loja?produto=hermes%2Cmensal" &&
              LinkRejected("file:///C:/Windows/System32/cmd.exe") && LinkRejected("ms-settings:") && LinkRejected(@"C:\x.exe") &&
              LinkRejected("https://a.com/\" /select") && LinkRejected("https://a.com/ x") && LinkRejected(""),
            "I6: links open through rundll32 url.dll (full path, URL as its own argument), only http/https");
        var urlCallers = new[] { "HermesAuth.cs", "LoginWindow.xaml.cs", "MainWindow.Plans.cs", "MainWindow.Parts.cs", "ActivationWindow.xaml.cs", "MainWindow.Dash.cs" };
        check(urlCallers.All(file => !Fix2Checks.Source(file).Contains("UseShellExecute = true", StringComparison.Ordinal)) &&
              Fix2Checks.Source("MainWindow.Update.cs").Contains("UseShellExecute = !Elevation.IsElevated", StringComparison.Ordinal) &&
              Fix2Checks.Source("SetupCommands.cs").Contains("UseShellExecute = !Elevation.IsElevated", StringComparison.Ordinal),
            "I6: no ShellExecute for links and Windows screens; the update and the installer reopen the app with CreateProcess when already elevated");
        var system = Environment.SystemDirectory;
        ProcessStartInfo Shortcut(string id) =>
            DiagnosticShortcuts.StartInfo(DiagnosticShortcuts.For(new DiagnosticFinding(id, "t", "NVIDIA GeForce", DiagnosticSeverity.Warning, DiagnosticFix.Guide))!);
        var settings = Shortcut("monitor-low-hz");
        var devices = Shortcut("devices-error");
        var mouse = Shortcut("mouse-acceleration");
        var nvidia = Shortcut("gpu-old-driver");
        bool ShortcutRejected(string file, string args)
        {
            try { DiagnosticShortcuts.StartInfo(new DiagnosticShortcut("X", file, args, "w")); return false; }
            catch (ArgumentException) { return true; }
        }
        check(new[] { settings, devices, mouse, nvidia }.All(info => !info.UseShellExecute && Path.IsPathFullyQualified(info.FileName)) &&
              settings.FileName.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) && settings.ArgumentList.Single() == "ms-settings:display-advanced" &&
              devices.FileName == Path.Combine(system, "mmc.exe") && devices.ArgumentList.Single() == Path.Combine(system, "devmgmt.msc") &&
              mouse.FileName == Path.Combine(system, "control.exe") && mouse.Arguments == "main.cpl,,2" &&
              nvidia.FileName.EndsWith(@"\rundll32.exe", StringComparison.OrdinalIgnoreCase) && nvidia.ArgumentList.Last().StartsWith("https://www.nvidia.com/", StringComparison.Ordinal) &&
              ShortcutRejected(@"C:\Users\x\evil.exe", "") && ShortcutRejected(@"..\cmd.exe", "") && ShortcutRejected("evil:payload", "") &&
              ShortcutRejected("devmgmt.msc", "/x") && ShortcutRejected("ms-settings:x y", ""),
            "I6: Diagnóstico shortcuts open ms-settings via explorer.exe, https via rundll32 url.dll, .msc in System32 mmc.exe and System32 .exe only");
    }


    private static void RealLauncherChecks(Action<bool, string> check)
    {
        var sandbox = Fix2Checks.Sandbox("r5");
        try
        {
            var script = Path.Combine(Path.GetDirectoryName(Fix2Checks.SourcePath("ResetExplode.csproj"))!, "Launcher", "build-launcher.ps1");
            var build = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-OutputDirectory", sandbox, "-Test",
                                 "-BuildDirectory", Path.Combine(sandbox, "obj") },
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            var buildLog = build.StandardOutput.ReadToEnd() + build.StandardError.ReadToEnd();
            build.WaitForExit(240_000);
            var launcher = Path.Combine(sandbox, "BlackHole.exe");
            var child = Path.Combine(sandbox, "BlackHole.Core.exe");
            check(build.ExitCode == 0 && File.Exists(launcher) && File.Exists(child),
                "R5: the test variant of the native launcher (asInvoker, no UI) and the dummy child build with MSVC" +
                (build.ExitCode == 0 ? "" : " — " + buildLog[Math.Max(0, buildLog.Length - 600)..]));

            int Launch(string output, out string[] lines, params string[] arguments)
            {
                var start = new ProcessStartInfo(launcher) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = sandbox };
                start.ArgumentList.Add(output);
                foreach (var argument in arguments) start.ArgumentList.Add(argument);
                start.Environment["CORECLR_ENABLE_PROFILING"] = "1";
                start.Environment["CORECLR_PROFILER"] = "{00000000-0000-0000-0000-000000000001}";
                start.Environment["CORECLR_PROFILER_PATH"] = @"C:\malware\profiler.dll";
                start.Environment["CORECLR_PROFILER_PATH_64"] = @"C:\malware\profiler.dll";
                start.Environment["DOTNET_STARTUP_HOOKS"] = @"C:\malware\hook.dll";
                start.Environment["dotnet_gcServer"] = "1";
                start.Environment["COMPlus_EnableDiagnostics"] = "1";
                start.Environment["complus_lowercase"] = "1";
                start.Environment["COREHOST_TRACE"] = "1";
                start.Environment["COREHOST_TRACEFILE"] = @"C:\Windows\System32\x.log";
                start.Environment["BH_KEEP_ME"] = "fica";
                using var process = Process.Start(start)!;
                process.WaitForExit(30_000);
                lines = File.Exists(output) ? File.ReadAllLines(output) : Array.Empty<string>();
                return process.ExitCode;
            }

            var arguments = new[] { @"C:\pasta com espaço\x.txt", "--flag", "aspas \"dentro\" aqui", @"barra\final\", "" };
            var exit = Launch(Path.Combine(sandbox, "saida.txt"), out var seen, arguments);
            var environment = seen.Where(line => line.StartsWith("ENV:", StringComparison.Ordinal))
                .Select(line => line[4..]).Select(entry => entry[..Math.Max(0, entry.IndexOf('='))]).ToArray();
            check(exit == 42 && environment.Length > 0 && !environment.Any(LauncherContract.IsDangerous) &&
                  seen.Contains("ENV:BH_KEEP_ME=fica") && seen.Contains("ENV:" + LauncherContract.MarkerVariable + "=1"),
                "R5 (launcher real, sem administrador): the child sees none of CORECLR_*/COREHOST_*/DOTNET_*/COMPlus_*, keeps the rest, gets the marker and its exit code comes back");
            check(seen.Where(line => line.StartsWith("ARG:", StringComparison.Ordinal)).Select(line => line[4..]).SequenceEqual(arguments),
                "R5 (launcher real): arguments with spaces, quotes, a trailing backslash and an empty one pass through unchanged");

            // Núcleo trocado depois da publicação (hash embutido não confere): o lançador não abre nada.
            File.AppendAllText(child, "x");
            var tampered = Launch(Path.Combine(sandbox, "trocado.txt"), out var none);
            check(tampered == 13 && none.Length == 0 && !File.Exists(Path.Combine(sandbox, "trocado.txt")),
                "R5 (launcher real): a core whose SHA-256 differs from the published one is never started");
        }
        finally { Fix2Checks.Cleanup(sandbox); }
    }
}
