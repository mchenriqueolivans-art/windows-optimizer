using ResetExplode;
using System.Xml.Linq;
using static RestoreTestData;

/// <summary>Tarefa de logon e cópia do restaurador (só pastas temporárias; nada é registrado no Windows).</summary>
static class RestoreTaskTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        var restorer = @"C:\ProgramData\BlackHole\Restauracao\restaurador\ResetExplode.exe";
        var definition = RestoreTaskPlanner.Define(restorer, UserSid);
        var xml = XDocument.Parse(definition.ToXml());
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        string? Value(params string[] path)
        {
            XElement? node = xml.Root;
            foreach (var name in path) node = node?.Element(ns + name);
            return node?.Value;
        }
        check(definition.Name == @"\BlackHole\Restauracao" && Value("RegistrationInfo", "URI") == definition.Name &&
              Value("Triggers", "LogonTrigger", "UserId") == UserSid && Value("Triggers", "LogonTrigger", "Enabled") == "true" &&
              Value("Principals", "Principal", "UserId") == "S-1-5-18" && Value("Principals", "Principal", "RunLevel") == "HighestAvailable" &&
              Value("Settings", "DisallowStartIfOnBatteries") == "false" && Value("Settings", "StopIfGoingOnBatteries") == "false" &&
              Value("Settings", "MultipleInstancesPolicy") == "IgnoreNew" && Value("Settings", "ExecutionTimeLimit") == "PT30M" &&
              Value("Actions", "Exec", "Command") == restorer && Value("Actions", "Exec", "Arguments") == "--subscription-check" &&
              !Value("Actions", "Exec", "Command")!.Contains(@"\Pictures\", StringComparison.OrdinalIgnoreCase),
            "The logon task runs the restorer copy with highest privileges, at logon, with no battery limits");

        var rejected = 0;
        foreach (var (path, sid) in new[] { ("relativo.exe", UserSid), (@"C:\x\a.bat", UserSid), (@"C:\x\""a"".exe", UserSid), (restorer, "S-1-5-18"), (restorer, "nada") })
        {
            try { RestoreTaskPlanner.Define(path, sid); }
            catch (ArgumentException) { rejected++; }
        }
        check(rejected == 5, "Task definitions refuse relative paths, non-executables, quotes and non-user SIDs");

        check(RestoreTaskPlanner.AfterChange(0, null, definition) == RestoreTaskAction.None &&
              RestoreTaskPlanner.AfterChange(1, null, definition) == RestoreTaskAction.Register &&
              RestoreTaskPlanner.AfterChange(3, definition.Fingerprint, definition) == RestoreTaskAction.None &&
              RestoreTaskPlanner.AfterChange(3, RestoreTaskPlanner.Define(@"D:\Outro\ResetExplode.exe", UserSid).Fingerprint, definition) == RestoreTaskAction.Register,
            "The task is created after the first restorable change and re-registered only when its definition changes");
        var entry = Applied("x", Reg("Valor"), Dword(0), Dword(1));
        RestoreResult Result(RestoreOutcome outcome, string? archive) => new(T0, "teste", new[] { new RestoreItem(entry, outcome, "") }, false, null, archive);
        check(RestoreTaskPlanner.AfterRestore(Result(RestoreOutcome.Restored, "arquivo"), definition.Fingerprint) == RestoreTaskAction.Remove &&
              RestoreTaskPlanner.AfterRestore(Result(RestoreOutcome.Failed, null), definition.Fingerprint) == RestoreTaskAction.None &&
              RestoreTaskPlanner.AfterRestore(Result(RestoreOutcome.Rejected, null), definition.Fingerprint) == RestoreTaskAction.None &&
              RestoreTaskPlanner.AfterRestore(Result(RestoreOutcome.Restored, "arquivo"), null) == RestoreTaskAction.None,
            "The task is removed only after a complete restore");

        // --- cópia do restaurador para fora da pasta do app -----------------------------------
        var sandbox = Path.Combine(root, "deploy");
        var app = Path.Combine(sandbox, "Pictures", "teste", "app");
        var protectedRoot = Path.Combine(sandbox, "ProgramData", "BlackHole", "Restauracao");
        Directory.CreateDirectory(Path.Combine(app, "runtimes"));
        File.WriteAllText(Path.Combine(app, "ResetExplode.exe"), "exe");
        File.WriteAllText(Path.Combine(app, "ResetExplode.dll"), "dll");
        File.WriteAllText(Path.Combine(app, "runtimes", "nativo.dll"), "nativo");
        var files = new LocalRestorerFileSystem();
        var first = RestorerDeployment.Deploy(files, app, "ResetExplode.exe", protectedRoot, T0);
        var second = RestorerDeployment.Deploy(files, app, "ResetExplode.exe", protectedRoot, T0);
        check(first.CopiedFiles == 3 && second.CopiedFiles == 0 && second.UnchangedFiles == 3 &&
              first.RestorerExecutable == Path.Combine(protectedRoot, "restaurador", "ResetExplode.exe") &&
              File.ReadAllText(Path.Combine(protectedRoot, "restaurador", "runtimes", "nativo.dll")) == "nativo" &&
              RestorerDeployment.IsRunningFromRestorer(Path.Combine(protectedRoot, "restaurador"), protectedRoot) &&
              !RestorerDeployment.IsRunningFromRestorer(app, protectedRoot),
            "The restorer is copied outside the app folder, and unchanged files are not copied again");
        File.WriteAllText(Path.Combine(app, "ResetExplode.dll"), "dll nova");
        check(RestorerDeployment.Deploy(files, app, "ResetExplode.exe", protectedRoot, T0).CopiedFiles == 1 &&
              File.ReadAllText(Path.Combine(protectedRoot, "restaurador", "ResetExplode.dll")) == "dll nova",
            "An updated app refreshes the restorer copy");

        var refusedInside = false;
        try { RestorerDeployment.Deploy(files, app, "ResetExplode.exe", Path.Combine(app, "restauracao"), T0); }
        catch (InvalidOperationException) { refusedInside = true; }
        check(refusedInside, "The restorer may never live inside the app folder");

        check(RestorerDeployment.DetectAppPresence(files, protectedRoot) == AppPresence.Present, "With the app in place it is reported present");
        Directory.Delete(app, recursive: true);
        check(RestorerDeployment.DetectAppPresence(files, protectedRoot) == AppPresence.Removed &&
              File.Exists(first.RestorerExecutable),
            "Deleting the app folder leaves the restorer copy and is detected as removed");
        File.WriteAllText(Path.Combine(protectedRoot, RestorerDeployment.MarkerFileName),
            System.Text.Json.JsonSerializer.Serialize(new InstallationMarker(@"Q:\NaoExiste\ResetExplode.exe", T0)));
        var missingDrive = !Directory.Exists(@"Q:\") ? RestorerDeployment.DetectAppPresence(files, protectedRoot) : AppPresence.Unknown;
        File.Delete(Path.Combine(protectedRoot, RestorerDeployment.MarkerFileName));
        check(missingDrive == AppPresence.Unknown && RestorerDeployment.DetectAppPresence(files, protectedRoot) == AppPresence.Unknown,
            "A missing drive or a missing marker is unknown, never a reason to restore");
    }
}
