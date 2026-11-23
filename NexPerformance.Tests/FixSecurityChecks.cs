using ResetExplode;
using System.Text;
using static RestoreTestData;

/// <summary>Pastas protegidas em memória: nada toca ACL nem disco de verdade.</summary>
sealed class FakeProtectedFolders : IProtectedFolderSystem
{
    public sealed class Node
    {
        public bool Directory { get; init; }
        public bool Link { get; init; }
        public string? Owner { get; set; }
        public bool Protected { get; set; }
    }

    public Dictionary<string, Node> Nodes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Log { get; } = new();
    /// <summary>Simula outro usuário criando a pasta no instante da criação.</summary>
    public string? HijackOnCreate { get; set; }

    public FakeProtectedFolders Add(string path, bool directory = true, bool link = false, string? owner = RestoreFolderSecurity.AdministratorsSid)
    {
        Nodes[path] = new Node { Directory = directory, Link = link, Owner = owner };
        return this;
    }

    public bool Exists(string path) => Nodes.ContainsKey(path);
    public bool IsDirectory(string path) => Nodes.TryGetValue(path, out var node) && node.Directory;
    public bool IsReparsePoint(string path) => Nodes.TryGetValue(path, out var node) && node.Link;
    public string? OwnerSid(string path) => Nodes.TryGetValue(path, out var node) ? node.Owner : null;

    public IEnumerable<string> Children(string directory) =>
        Nodes.Keys.Where(key => string.Equals(Path.GetDirectoryName(key), directory, StringComparison.OrdinalIgnoreCase)).ToArray();

    public void CreateProtectedDirectory(string path, FolderAclDefinition definition)
    {
        Log.Add("create " + path);
        if (string.Equals(HijackOnCreate, path, StringComparison.OrdinalIgnoreCase))
        {
            Add(path, owner: "S-1-5-21-1-2-3-1002");
            return;
        }
        if (Nodes.ContainsKey(path)) throw new IOException("já existe");
        Nodes[path] = new Node { Directory = true, Owner = definition.OwnerSid, Protected = definition == RestoreFolderSecurity.Definition };
    }

    public void SetProtectedAcl(string path, FolderAclDefinition definition)
    {
        Log.Add("acl " + path);
        Nodes[path].Protected = true;
        Nodes[path].Owner = definition.OwnerSid;
    }

    public void Rename(string path, string newPath)
    {
        Log.Add("rename " + path);
        foreach (var key in Nodes.Keys.Where(key => key.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                                                    key.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            var node = Nodes[key];
            Nodes.Remove(key);
            Nodes[newPath + key[path.Length..]] = node;
        }
    }

    public void DeleteLink(string path)
    {
        if (!Nodes[path].Link) throw new InvalidOperationException("DeleteLink num item que não é link");
        Log.Add("unlink " + path);
        Nodes.Remove(path);
    }
}

/// <summary>Correções da auditoria (SEGURANCA.md, BUGS.md, AJUSTES.md) — uma conferência por achado.</summary>
static class FixSecurityChecks
{
    private const string Foreign = "S-1-5-21-1111-2222-3333-1002";
    private const string ProgramData = @"C:\ProgramData";
    private static readonly string App = Path.Combine(ProgramData, "BlackHole");
    private static readonly string Restore = Path.Combine(App, "Restauracao");
    private static readonly string Logs = Path.Combine(App, "Logs");

    public static void Run(Action<bool, string> check, string root)
    {
        ProtectedFolderChecks(check);
        StorageChecks(check, root);
        RestoreContractChecks(check, root);
        DnsChecks(check, root);
        SubscriptionChecks(check);
        PublishScriptChecks(check);
        TaskChecks(check);
        StartupChecks(check, root);
        PowerSchemeChecks(check);
        CleanupChecks(check, root);
        ReportChecks(check);
        CloseInstanceChecks(check);
        OpenerChecks(check);
        JournalLockChecks(check, root);
        GuardChecks(check, root); // por último: mexe nas travas globais e as devolve
    }

    private static void CleanupChecks(Action<bool, string> check, string root)
    {
        var allow = RestoreAllowList.ForApp(@"C:\Windows\System32\config\systemprofile\AppData\Roaming\NexPerformance\quarantine\clean");
        var state = ChangeValue.Of(NexCleanQuarantineEngine.StateInPlace, ChangeDataKinds.Quarantine);
        const string id = "0123456789abcdef0123456789abcdef";
        check(allow.Reject(new ChangeTarget(ChangeKind.FileQuarantine, @"C:\Users\Fulano\AppData\Roaming\NexPerformance\quarantine\clean", id), state) is null &&
              allow.Reject(new ChangeTarget(ChangeKind.FileQuarantine, @"C:\Users\Fulano\AppData\Roaming\Outro\quarantine\clean", id), state) is not null &&
              allow.Reject(new ChangeTarget(ChangeKind.FileQuarantine, @"C:\Users\Fulano\..\..\Windows\quarantine\clean", id), state) is not null,
            "I1/I4: the SYSTEM restorer accepts an old quarantine in the person's own profile (to empty it), nothing else");

        check(NexCleanQuarantineEngine.LocationIds.SequenceEqual(new[] { "user-temp" }),
            "AJUSTES I8: the routine clean-up touches only temporary files, never shader caches");

        var sandbox = Path.Combine(Path.GetTempPath(), "bh-fix-clean-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(sandbox, "temp");
        var outside = Path.Combine(sandbox, "fora");
        var quarantine = Path.Combine(sandbox, "quarentena");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(outside);
        var originalTemp = Environment.GetEnvironmentVariable("TEMP");
        try
        {
            Environment.SetEnvironmentVariable("TEMP", source);
            var file = Path.Combine(source, "velho.tmp");
            File.WriteAllText(file, "lixo");
            File.SetLastWriteTimeUtc(file, T0.AddDays(-2).UtcDateTime);
            var journal = FreshJournal(root, "fix-clean-journal");
            var recorder = new ChangeRecorder(journal, new FakeSystemState(), () => T0);
            var engine = new NexCleanQuarantineEngine(quarantine, recorder);
            var scan = engine.Scan(T0);
            var run = engine.DeleteTemporary(scan, scan.Candidates.Select(candidate => candidate.Id).ToArray(), confirmed: true, dryRun: false, T0);
            var entry = journal.Load().Entries.Single();
            check(!File.Exists(file) && run.Actions.Single().Status == NexCleanActionStatus.Deleted &&
                  (!Directory.Exists(quarantine) || !Directory.EnumerateFiles(quarantine, "*", SearchOption.AllDirectories).Any()) &&
                  entry.Target.Kind == ChangeKind.NonRestorable && entry.Applied!.Data!.Contains("apagados", StringComparison.Ordinal),
                "I4: temporary files are deleted in place (nothing moved as admin between user folders) and journaled as non-restorable");

            // Junção dentro do TEMP apontando para fora: o arquivo de fora nunca é apagado.
            var victim = Path.Combine(outside, "importante.dll");
            File.WriteAllText(victim, "não apagar");
            var junction = Path.Combine(source, "pasta");
            var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c mklink /J \"{junction}\" \"{outside}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            mklink.WaitForExit(10000);
            var blocked = false;
            try { SafeFileDelete.DeleteWithin(source, Path.Combine(junction, "importante.dll")); }
            catch (IOException) { blocked = true; }
            check(Directory.Exists(junction) && blocked && File.Exists(victim),
                "I4: deleting through a junction swapped into TEMP is refused by the handle check; the real target is untouched");
            Directory.Delete(junction);

            // Quarentena de versão antiga: esvaziada por idade e nunca devolvida para a pasta do usuário.
            var legacyId = Guid.NewGuid().ToString("N");
            var legacyFiles = Path.Combine(quarantine, legacyId, "files");
            Directory.CreateDirectory(legacyFiles);
            var held = Path.Combine(legacyFiles, "ABC.bin");
            File.WriteAllText(held, "antigo");
            var legacyOriginal = Path.Combine(source, "antigo.tmp");
            var manifest = new
            {
                SchemaVersion = 1, Id = legacyId, CreatedAtUtc = T0.AddDays(-10),
                Entries = new[] { new { CandidateId = "ABC", LocationId = "user-temp", Name = "antigo.tmp", OriginalPath = legacyOriginal, QuarantinePath = held, Bytes = 6L, Status = "Quarantined", Error = (string?)null } },
            };
            File.WriteAllText(Path.Combine(quarantine, legacyId, "manifest.json"), System.Text.Json.JsonSerializer.Serialize(manifest));
            var legacy = new NexCleanQuarantineEngine(quarantine, ChangeRecorder.Disabled);
            var restored = legacy.Restore(legacyId, confirmed: true, T0);
            check(!File.Exists(held) && !File.Exists(legacyOriginal) && restored.Actions.Single().Status == NexCleanActionStatus.Deleted &&
                  legacy.SnapshotState(legacyId) == NexCleanQuarantineEngine.StateInPlace,
                "I4: an old quarantine is emptied on restore, never moved back into the user's folder as admin");

            File.WriteAllText(held, "antigo");
            check(legacy.PurgeExpiredSnapshots(T0) == 0, "BUGS 22: already-purged entries are not counted twice");
            var oldId = Guid.NewGuid().ToString("N");
            var oldFiles = Path.Combine(quarantine, oldId, "files");
            Directory.CreateDirectory(oldFiles);
            var oldHeld = Path.Combine(oldFiles, "DEF.bin");
            File.WriteAllText(oldHeld, "velho");
            File.WriteAllText(Path.Combine(quarantine, oldId, "manifest.json"), System.Text.Json.JsonSerializer.Serialize(manifest with
            {
                Id = oldId,
                Entries = new[] { manifest.Entries[0] with { QuarantinePath = oldHeld } },
            }));
            check(legacy.PurgeExpiredSnapshots(T0) == 1 && !File.Exists(oldHeld),
                "BUGS 22: quarantine left by older versions is emptied after LegacySnapshotMaxAge");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", originalTemp);
            try { Directory.Delete(sandbox, recursive: true); } catch (IOException) { }
        }
    }

    private static void ReportChecks(Action<bool, string> check)
    {
        var data = new ReportData
        {
            Machine = "PC-DO-FULANO",
            AppVersion = "1.0.0",
            System = new List<ReportNode>
            {
                new("Rede", null, new List<ReportNode>
                {
                    new("Endereço MAC", "AA-BB-CC-DD-EE-FF", null),
                    new("IPv4", "192.168.0.10", null),
                    new("Adaptador", "Intel {01234567-89AB-CDEF-0123-456789ABCDEF}", null),
                    new("Velocidade", "1 Gbps", null),
                }),
            },
            Network = { new ReportDisk("Wi-Fi", "gateway 192.168.0.1", "ESTÁVEL", "ok", new List<KeyValuePair<string, string>> { new("IP", "10.0.0.5"), new("Ping", "12 ms") }) },
            Optimizations = { new ReportOptimizationEntry("DNS", "192.168.0.1", "1.1.1.1", null) },
        };
        var secrets = new[] { "PC-DO-FULANO", "AA-BB-CC-DD-EE-FF", "192.168.0.10", "01234567-89AB-CDEF-0123-456789ABCDEF", "10.0.0.5", "192.168.0.1" };
        var html = ReportBuilder.Html(data);
        var json = ReportBuilder.Json(data);
        check(secrets.All(secret => !html.Contains(secret, StringComparison.OrdinalIgnoreCase) && !json.Contains(secret, StringComparison.OrdinalIgnoreCase)) &&
              html.Contains("1 Gbps", StringComparison.Ordinal) && json.Contains("12 ms", StringComparison.Ordinal),
            "M5: HTML and JSON reports drop the machine name, MAC, IP and GUIDs, like the TXT");
    }

    private sealed class StillOpen : IProcessControl
    {
        public int CloseInstances(string directory, int exceptProcessId) => 1;
    }

    private static void CloseInstanceChecks(Action<bool, string> check)
    {
        var clock = TimeSpan.Zero;
        var closeRequests = 0;
        var busy = InstanceClosePolicy.CloseAndWait(() => closeRequests++, () => 1, () => clock, step => clock += step);
        check(busy == 1 && clock >= InstanceClosePolicy.GracePeriod && clock < InstanceClosePolicy.GracePeriod + TimeSpan.FromSeconds(2) &&
              closeRequests >= 2 && InstanceClosePolicy.GracePeriod == TimeSpan.FromMinutes(2),
            "Setup: an app that refuses to close (a step is running) is asked again for up to 2 minutes and never killed; setup gives up");

        clock = TimeSpan.Zero;
        var finishesAt = TimeSpan.FromSeconds(30);
        var closed = InstanceClosePolicy.CloseAndWait(() => { }, () => clock >= finishesAt ? 0 : 1, () => clock, step => clock += step);
        check(closed == 0 && clock >= finishesAt && clock < finishesAt + TimeSpan.FromSeconds(2),
            "Setup: when the running step ends and the app closes, setup continues right away");

        var result = UninstallFlow.Run(new SetupEnvironment
        {
            Layout = SetupLayout.For(@"C:\Program Files", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs", @"C:\Users\Public\Desktop"),
            Files = null!, Registry = null!, Shortcuts = null!, Processes = new StillOpen(), Tasks = null!, Deferred = null!, Prompt = null!, Restore = null!,
            CurrentExecutable = @"C:\Temp\BlackHole.exe", CurrentProcessId = 1, Version = new Version(1, 0, 0), DocumentsDirectory = @"C:\Temp",
            RemovableRoots = Array.Empty<string>(),
        });
        check(result.Result.ExitCode == SetupBusy.ExitCode && result.Verdict == UninstallVerdict.KeptForRetry &&
              result.Result.Message.Contains("2 minutos", StringComparison.Ordinal),
            "Setup: uninstall aborts with its own exit code when the app is still running a step, removing nothing");
    }

    private static void OpenerChecks(Action<bool, string> check)
    {
        var info = ReportOpener.StartInfo(@"C:\Users\Fulano\Documents\BLACK-HOLE relatorio.txt");
        var refused = false;
        try { ReportOpener.StartInfo("relatorio.txt\" & calc"); }
        catch (ArgumentException) { refused = true; }
        check(!info.UseShellExecute && string.Equals(Path.GetFileName(info.FileName), "explorer.exe", StringComparison.OrdinalIgnoreCase) &&
              Path.IsPathFullyQualified(info.FileName) && info.ArgumentList.Single() == @"C:\Users\Fulano\Documents\BLACK-HOLE relatorio.txt" && refused,
            "I6: the exported report opens through explorer.exe by full path with the file as the only argument, never ShellExecute");
    }

    private static void JournalLockChecks(Action<bool, string> check, string root)
    {
        var journal = FreshJournal(root, "fix-journal-lock");
        journal.Append(Applied("x", Reg("Lock"), Dword(0), Dword(1)));
        var lockPath = Path.Combine(journal.Directory, "diario.lock");
        var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(async () => { await Task.Delay(400); held.Dispose(); });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var entries = journal.Load().Entries.Count;
        watch.Stop();
        release.Wait();
        check(entries == 1 && watch.ElapsedMilliseconds >= 300,
            "BUGS 18: reading the journal (report export) waits for the journal lock, so it never races a write");
    }

    private static void PowerSchemeChecks(Action<bool, string> check)
    {
        check(PowerSchemeGuid.Normalize("8C5E7FDA-E8BF-4A96-9A85-A6E23A8C635C") == "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" &&
              PowerSchemeGuid.Normalize("381b4222-f694-41f0-9685-ff5bb260df2e /hibernate off") is null &&
              PowerSchemeGuid.Normalize("-duplicatescheme x") is null && PowerSchemeGuid.Normalize(null) is null,
            "M2: only a bare GUID ever reaches powercfg /setactive");
    }

    private static void GuardChecks(Action<bool, string> check, string root)
    {
        var backend = new FakeDnsBackend(new[] { new NexDnsAdapterState("Ethernet", new[] { "192.0.2.53" }) });
        var store = new OptimizationRunSnapshotStore(Path.Combine(root, "fix-guard-dns"));
        try
        {
            RuntimeGuards.AppStarted = true;
            var noJournal = new NexDnsOptimizationEngine(backend, store).Apply("cloudflare", confirmed: true, dryRun: false);
            check(noJournal.Status == NexDnsRunStatus.Failed && backend.SetCalls == 0,
                "M1: outside tests, an engine with no journal refuses to change DNS");
            RuntimeGuards.AppStarted = false;
            RuntimeGuards.TestMode = true;
            var journal = FreshJournal(root, "fix-guard-journal");
            var recorder = new ChangeRecorder(journal, new FakeSystemState());
            var testMode = new NexDnsOptimizationEngine(backend, store, recorder).Apply("cloudflare", confirmed: true, dryRun: false);
            check(testMode.Status == NexDnsRunStatus.Failed && backend.SetCalls == 0 && journal.Load().Entries.Count == 0,
                "M1: test mode never writes, even with a journal");
        }
        finally
        {
            RuntimeGuards.AppStarted = false;
            RuntimeGuards.TestMode = false;
        }
    }

    private static void StartupChecks(Action<bool, string> check, string root)
    {
        // I5: o comando restaurado vem do diário, não do settings.json.
        var hkcuRun = new ChangeTarget(ChangeKind.StartupItem, @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", "Discord");
        var hklmRun = new ChangeTarget(ChangeKind.StartupItem, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Audio");
        var removedByApp = new[]
        {
            new ChangeEntry("startup", "Inicialização · Discord", hkcuRun.ForUser(UserSid), ChangeValue.Of(@"C:\Discord\Update.exe", ChangeDataKinds.String),
                ChangeValue.Missing, T0, ChangeStatus.Applied),
            new ChangeEntry("startup", "Inicialização · Audio", hklmRun, ChangeValue.Of(@"""C:\Program Files\Audio\a.exe"" -s", ChangeDataKinds.String),
                ChangeValue.Missing, T0, ChangeStatus.Applied),
        };
        check(StartupRestoreRules.JournalCommand(removedByApp, hkcuRun, UserSid, @"C:\Discord\Update.exe") == @"C:\Discord\Update.exe" &&
              StartupRestoreRules.JournalCommand(removedByApp, hklmRun, UserSid, @"""C:\Program Files\Audio\a.exe"" -s") is not null &&
              StartupRestoreRules.JournalCommand(removedByApp, hklmRun, UserSid, @"cmd.exe /c C:\Users\x\mal.exe") is null &&
              StartupRestoreRules.JournalCommand(removedByApp, hklmRun with { Name = "Falso" }, UserSid, @"""C:\Program Files\Audio\a.exe"" -s") is null &&
              StartupRestoreRules.JournalCommand(Array.Empty<ChangeEntry>(), hklmRun, UserSid, "x") is null,
            "I5: 'Restore removed' writes a Run command only when the journal shows the app removed that exact name and command");

        var startup = @"C:\Users\Fulano\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup";
        var common = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\StartUp";
        var userCopies = @"C:\Users\Fulano\AppData\Roaming\NexPerformance\Startup";
        var machineCopies = @"C:\ProgramData\BlackHole\Inicializacao";
        string? Problem(bool machine, string original, string backup, out string? derived) =>
            StartupRestoreRules.FolderProblem("Folder", machine, original, backup, startup, common, userCopies, machineCopies, out derived);
        check(Problem(false, startup + @"\app.lnk", userCopies + @"\20261123-120000-app.lnk", out var ok) is null && ok == startup + @"\app.lnk" &&
              Problem(false, @"C:\Program Files\BLACK HOLE\BlackHole.exe", userCopies + @"\x-BlackHole.exe", out _) is not null &&
              Problem(false, startup + @"\..\..\..\evil.lnk", userCopies + @"\x-evil.lnk", out _) is not null &&
              Problem(true, common + @"\app.lnk", userCopies + @"\20261123-120000-app.lnk", out _) is not null &&
              Problem(true, common + @"\app.lnk", machineCopies + @"\20261123-120000-app.lnk", out var machineOk) is null && machineOk == common + @"\app.lnk",
            "I5: a startup shortcut returns only to the known Startup folder, from the right copy folder (all-users copies only from the protected folder)");

        // M6: HKLM\Run pelo restaurador só para o que o app removeu e apontando para programa instalado.
        var allow = RestoreAllowList.ForApp(Path.Combine(root, "quarentena"));
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        ChangeEntry MachineRun(string command, ChangeValue? applied) =>
            new("startup", "Inicialização", hklmRun, ChangeValue.Of(command, ChangeDataKinds.String), applied, T0, ChangeStatus.Applied);
        var installed = "\"" + Path.Combine(programFiles, @"Audio\a.exe") + "\" -s";
        check(allow.Reject(MachineRun(installed, ChangeValue.Missing)) is null &&
              allow.Reject(MachineRun(@"C:\Users\Fulano\AppData\Local\Temp\mal.exe", ChangeValue.Missing)) is not null &&
              allow.Reject(MachineRun(Path.Combine(Environment.SystemDirectory, "cmd.exe") + @" /c C:\Users\x\mal.exe", ChangeValue.Missing)) is not null &&
              allow.Reject(MachineRun(installed, ChangeValue.Of("outro", ChangeDataKinds.String))) is not null &&
              allow.Reject(new ChangeEntry("startup", "x", hkcuRun.ForUser(UserSid), ChangeValue.Of(@"C:\Users\Fulano\app.exe", ChangeDataKinds.String),
                  ChangeValue.Missing, T0, ChangeStatus.Applied)) is null,
            "M6: the restorer writes HKLM Run only for values the app removed, pointing to an installed program (no script hosts, no user folders)");
    }

    private static void TaskChecks(Action<bool, string> check)
    {
        var definition = RestoreTaskPlanner.Define(@"C:\ProgramData\BlackHole\Restauracao\restaurador\BlackHole.exe", UserSid);
        var xml = System.Xml.Linq.XDocument.Parse(definition.ToXml());
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var principal = xml.Root!.Element(ns + "Principals")!.Element(ns + "Principal")!;
        var trigger = xml.Root.Element(ns + "Triggers")!.Element(ns + "LogonTrigger")!;
        check(principal.Element(ns + "UserId")!.Value == RestoreFolderSecurity.SystemSid &&
              principal.Element(ns + "LogonType")!.Value == "ServiceAccount" &&
              trigger.Element(ns + "UserId")!.Value == UserSid,
            "I1: the logon task runs the restorer as SYSTEM (no user environment, no DOTNET_STARTUP_HOOKS), still triggered by the user's logon");
    }

    private sealed class Release(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    private static string RepoFile(string name)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, name)) && File.Exists(Path.Combine(directory.FullName, "ResetExplode.csproj")))
                return Path.Combine(directory.FullName, name);
        throw new FileNotFoundException(name);
    }

    private static void PublishScriptChecks(Action<bool, string> check)
    {
        var script = File.ReadAllText(RepoFile("publish.ps1"));
        var guard = script.IndexOf("ProductionPublicKey", StringComparison.Ordinal);
        var publish = script.IndexOf("& $dotnet publish", StringComparison.Ordinal);
        check(script.Contains("[switch]$AllowPlaceholderKey", StringComparison.Ordinal) && guard >= 0 && guard < publish &&
              script.Contains("PLACEHOLDER", StringComparison.Ordinal),
            "M4: publish.ps1 refuses to publish with the placeholder public key unless -AllowPlaceholderKey is passed (checked before dotnet publish)");
        var csproj = File.ReadAllText(RepoFile("ResetExplode.csproj"));
        check(csproj.Contains("<StartupHookSupport>false</StartupHookSupport>", StringComparison.Ordinal),
            "I1: startup hooks (DOTNET_STARTUP_HOOKS) are disabled in the elevated app");
    }

    private static string SignedReceipt(System.Security.Cryptography.ECDsa key, string account, string? machine, DateTimeOffset issued, DateTimeOffset expires)
    {
        var unsigned = new SubscriptionReceipt(account, issued, expires, "", machine);
        var signature = key.SignData(unsigned.PayloadBytes(), System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return System.Text.Json.JsonSerializer.Serialize(unsigned with { Signature = Convert.ToBase64String(signature) });
    }

    private static void SubscriptionChecks(Action<bool, string> check)
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var receipt = SignedReceipt(key, "conta-1", "maquina-A", T0.AddDays(-30), T0);

        // A outra forma válida da mesma assinatura ECDSA: (r, n − s).
        var parsed = System.Text.Json.JsonSerializer.Deserialize<SubscriptionReceipt>(receipt)!;
        var raw = Convert.FromBase64String(parsed.Signature);
        var n = System.Numerics.BigInteger.Parse("0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551", System.Globalization.NumberStyles.HexNumber);
        var s = new System.Numerics.BigInteger(raw.AsSpan(32, 32), isUnsigned: true, isBigEndian: true);
        var flipped = (n - s).ToByteArray(isUnsigned: true, isBigEndian: true);
        var malleated = raw[..32].Concat(new byte[32 - flipped.Length]).Concat(flipped).ToArray();
        var twin = System.Text.Json.JsonSerializer.Serialize(parsed with { Signature = Convert.ToBase64String(malleated) });

        var seen = SubscriptionCheck.Evaluate(receipt, publicKey, T0.AddDays(10), machineId: "maquina-A").ClockState!;
        var setBack = SubscriptionCheck.Evaluate(twin, publicKey, T0.AddDays(-20), seen, machineId: "maquina-A");
        check(setBack.Verdict == SubscriptionVerdict.Expired && setBack.ClockState!.LastSeenUtc == T0.AddDays(10),
            "M3: the anti-rollback clock is keyed by the payload hash, so the twin (r, n−s) signature does not reset it");

        check(SubscriptionCheck.Evaluate(receipt, publicKey, T0.AddDays(10), machineId: "maquina-B").Verdict == SubscriptionVerdict.Invalid &&
              SubscriptionCheck.Evaluate(SignedReceipt(key, "conta-1", null, T0.AddDays(-30), T0), publicKey, T0.AddDays(10), machineId: "maquina-A").Verdict == SubscriptionVerdict.Invalid &&
              SubscriptionCheck.Evaluate(receipt, publicKey, T0.AddDays(10), machineId: "maquina-A", expectedAccountId: "conta-2").Verdict == SubscriptionVerdict.Invalid &&
              SubscriptionCheck.Evaluate(receipt, publicKey, T0.AddDays(10), machineId: "maquina-A", expectedAccountId: "conta-1").Verdict == SubscriptionVerdict.Expired,
            "M3: a receipt is bound to the machine id and the account id; another PC's or account's receipt is invalid and never restores");

        // BUGS 2 / M4: app apagado restaura mesmo com a chave provisória.
        var restored = new List<string>();
        var subscriptionAsked = 0;
        var exit = HeadlessCommands.Run(HeadlessCommand.SubscriptionCheck, new HeadlessEnvironment
        {
            IsElevated = true,
            TryAcquireSingleInstance = () => new Release(() => { }),
            RunRestore = reason =>
            {
                restored.Add(reason);
                return new RestoreResult(T0, reason, Array.Empty<RestoreItem>(), false, null, null);
            },
            CheckSubscription = () => { subscriptionAsked++; throw new IOException("recibo ilegível"); },
            DetectAppPresence = () => AppPresence.Removed,
            Armed = false,
        });
        check(exit == HeadlessExitCodes.Ok && restored.Count == 1 && restored[0].Contains("removido", StringComparison.Ordinal) && subscriptionAsked == 0,
            "BUGS 2 / M4: with the app deleted the logon restorer restores even under the placeholder key, without depending on the receipt");
    }

    private static ChangeJournal FreshJournal(string root, string name)
    {
        var directory = Path.Combine(root, name);
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        return new ChangeJournal(directory);
    }

    private static void RestoreContractChecks(Action<bool, string> check, string root)
    {
        // BUGS 3: uma leitura que falha (DISM ocupado, hive de outro usuário) nunca vira "mantido pelo usuário".
        var journal = FreshJournal(root, "fix-unreadable");
        var state = new FakeSystemState();
        var target = Reg("NetFx3Probe");
        state[target] = Dword(1);
        journal.Append(Applied("x", target, Dword(0), Dword(1)));
        state.FailReadsFor.Add(target.Key);
        var result = new RestoreEngine(journal, state, () => T0, TestPolicy.Any).Run("teste");
        var item = result.Items.Single();
        check(item.Outcome == RestoreOutcome.Unreadable && !result.Succeeded && result.ArchivePath is null &&
              journal.Load().Entries.Single().Status == ChangeStatus.Applied && state.Writes.Count == 0 &&
              result.ToReport().Contains("NÃO LIDOS", StringComparison.Ordinal) && !result.ToReport().Contains("MANTIDOS — ALTERADOS FORA DO APLICATIVO (1)", StringComparison.Ordinal),
            "BUGS 3: a read failure is Unreadable — kept in the journal for a later retry, never 'changed outside the app', and reported");
        var loadedHives = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UserSid };
        var otherUser = @"HKEY_USERS\S-1-5-21-1111-2222-3333-1050\Software\X";
        check(RegistryHiveGuard.Problem(otherUser, loadedHives.Contains, runningAsSystem: false) is not null &&
              RegistryHiveGuard.Problem(@"HKEY_USERS\" + UserSid + @"\Software\X", loadedHives.Contains, runningAsSystem: false) is null &&
              RegistryHiveGuard.Problem(@"HKEY_CURRENT_USER\Software\X", loadedHives.Contains, runningAsSystem: true) is not null &&
              RegistryHiveGuard.Problem(@"HKEY_CURRENT_USER\Software\X", loadedHives.Contains, runningAsSystem: false) is null &&
              RegistryHiveGuard.Problem(@"HKEY_LOCAL_MACHINE\SOFTWARE\X", loadedHives.Contains, runningAsSystem: true) is null,
            "BUGS 3: another user's hive that is not loaded (or HKCU while running as SYSTEM) is a read failure, never 'value missing'");
        state.FailReadsFor.Clear();
        var retry = new RestoreEngine(journal, state, () => T0, TestPolicy.Any).Run("teste");
        check(retry.Succeeded && retry.Restored.Count == 1 && retry.ArchivePath is not null && state[target].SameAs(Dword(0)),
            "BUGS 3: once the read works again the same entry is restored and the journal archived");
    }

    private sealed class FakeDnsSource : IDnsAdapterSource
    {
        public List<DnsAdapterInfo> List { get; } = new();
        public List<(string Id, string[] Servers)> Sets { get; } = new();

        public IReadOnlyList<DnsAdapterInfo> Adapters() => List.ToArray();

        public void SetStaticServers(DnsAdapterInfo adapter, IReadOnlyList<string> servers)
        {
            Sets.Add((adapter.Id, servers.ToArray()));
            var index = List.FindIndex(item => item.Id == adapter.Id);
            List[index] = List[index] with { StaticNameServer = string.Join(",", servers) };
        }
    }

    private static void DnsChecks(Action<bool, string> check, string root)
    {
        const string wifiId = "{11111111-2222-3333-4444-555555555555}";
        const string cableId = "{66666666-2222-3333-4444-555555555555}";
        var source = new FakeDnsSource();
        // Wi-Fi em DHCP: o Windows resolveria pelo 192.168.0.1 do roteador, mas nada está fixo no adaptador.
        source.List.Add(new DnsAdapterInfo(wifiId, "Wi-Fi", IsUp: true, HasIpv4Gateway: true, StaticNameServer: ""));
        source.List.Add(new DnsAdapterInfo(cableId, "Ethernet", IsUp: false, HasIpv4Gateway: false, StaticNameServer: "192.0.2.53 192.0.2.54"));
        var backend = new WindowsNexDnsBackend(source);
        var accessor = new DnsStateAccessor(backend);
        var wifi = DnsStateAccessor.TargetFor("Wi-Fi");
        check(backend.CaptureIpv4Adapters().Single().InterfaceAlias == "Wi-Fi" &&
              backend.CaptureIpv4Adapters().Single().ServerAddresses.Count == 0 &&
              accessor.Read(wifi).SameAs(ChangeValue.Of("", ChangeDataKinds.DnsIpv4)),
            "BUGS 1: an adapter on automatic DNS (DHCP) is recorded as automatic, never as the router address");

        accessor.Write(wifi, ChangeValue.Of("1.1.1.1,1.0.0.1", ChangeDataKinds.DnsIpv4));
        accessor.Write(wifi, ChangeValue.Of("", ChangeDataKinds.DnsIpv4));
        check(source.Sets.Count == 2 && source.Sets[1].Id == wifiId && source.Sets[1].Servers.Length == 0 &&
              accessor.Read(wifi).SameAs(ChangeValue.Of("", ChangeDataKinds.DnsIpv4)),
            "BUGS 1: restoring an automatic adapter resets it to DHCP (empty list), not to a fixed server");

        check(accessor.Read(DnsStateAccessor.TargetFor("Ethernet")).SameAs(ChangeValue.Of("192.0.2.53,192.0.2.54", ChangeDataKinds.DnsIpv4)),
            "BUGS 4: a disconnected adapter is still read from its own configuration");

        // Adaptador que sumiu (USB removido): fica guardado, e só depois de N execuções vira obsoleto.
        var journal = FreshJournal(root, "fix-dns-gone");
        var gone = DnsStateAccessor.TargetFor("Adaptador USB");
        journal.Append(Applied("dns", gone, ChangeValue.Of("", ChangeDataKinds.DnsIpv4), ChangeValue.Of("1.1.1.1,1.0.0.1", ChangeDataKinds.DnsIpv4)));
        var unreachable = false;
        try { accessor.Read(gone); }
        catch (TargetUnavailableException) { unreachable = true; }
        RestoreResult? last = null;
        var outcomes = new List<RestoreOutcome>();
        for (var run = 0; run < RestoreEngine.MaxUnavailableRuns; run++)
        {
            last = new RestoreEngine(journal, accessor, () => T0, TestPolicy.Any).Run("teste");
            outcomes.Add(last.Items.Single().Outcome);
        }
        check(unreachable && outcomes.Take(RestoreEngine.MaxUnavailableRuns - 1).All(outcome => outcome == RestoreOutcome.Unavailable) &&
              outcomes.Last() == RestoreOutcome.Obsolete && last!.Succeeded && last.ArchivePath is not null &&
              journal.Load().Entries.Count == 0 && last.ToReport().Contains("OBSOLETOS", StringComparison.Ordinal),
            "BUGS 4: a missing adapter is 'unavailable — kept for later', and after MaxUnavailableRuns runs it is archived as obsolete");

        check(NexDnsOptimizationEngine.GetProviderAddresses("adguard")!.SequenceEqual(new[] { "94.140.14.140", "94.140.14.141" }),
            "AJUSTES I1: AdGuard uses its non-filtering addresses");
        check(WindowsNexDnsBackend.ParseNameServer("1.1.1.1, 1.0.0.1 8.8.8.8;x").SequenceEqual(new[] { "1.1.1.1", "1.0.0.1", "8.8.8.8" }) &&
              WindowsNexDnsBackend.ParseNameServer(null).Count == 0,
            "I2: the adapter's NameServer value is parsed without PowerShell");
    }

    private static ProtectedFolderResult Ensure(FakeProtectedFolders fs, string leaf) =>
        ProtectedFolders.Ensure(fs, ProgramData, new[] { "BlackHole", leaf }, () => "id");

    private static void ProtectedFolderChecks(Action<bool, string> check)
    {
        var fresh = new FakeProtectedFolders().Add(ProgramData, owner: RestoreFolderSecurity.SystemSid);
        var made = Ensure(fresh, "Restauracao");
        check(made.Path == Restore && made.Created && fresh.Log.SequenceEqual(new[] { "create " + App, "create " + Restore }) &&
              fresh.Nodes[App].Protected && fresh.Nodes[Restore].Protected,
            "C1: BlackHole and Restauracao are created already protected (ACL at creation, never a plain CreateDirectory)");

        var squatted = new FakeProtectedFolders().Add(ProgramData)
            .Add(App, owner: Foreign).Add(Restore, owner: Foreign).Add(Path.Combine(Restore, "chave-maquina.bin"), directory: false, owner: Foreign);
        var renamed = Ensure(squatted, "Restauracao");
        check(renamed.MovedAside.Single() == App + ".suspeita-id" && squatted.Nodes[App].Owner == RestoreFolderSecurity.AdministratorsSid &&
              !squatted.Exists(Path.Combine(Restore, "chave-maquina.bin")) && squatted.Exists(App + @".suspeita-id\Restauracao\chave-maquina.bin"),
            "C1: a BlackHole folder created first by another user is renamed aside and recreated; nothing inside is reused");

        var plantedKey = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Restore)
            .Add(Path.Combine(Restore, "chave-maquina.bin"), directory: false, owner: Foreign);
        var keyResult = Ensure(plantedKey, "Restauracao");
        check(keyResult.MovedAside.Single() == Restore + ".suspeita-id" && !plantedKey.Exists(Path.Combine(Restore, "chave-maquina.bin")) &&
              plantedKey.Nodes[Restore].Protected,
            "C1: a key file owned by someone else makes the whole restore folder move aside before any ACL is applied");

        var junctionLogs = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Logs, link: true, owner: Foreign);
        var logs = Ensure(junctionLogs, "Logs");
        check((logs.LinksRemoved.Contains(Logs) || logs.MovedAside.Contains(Logs + ".suspeita-id")) &&
              junctionLogs.IsDirectory(Logs) && !junctionLogs.IsReparsePoint(Logs) && junctionLogs.Nodes[Logs].Protected &&
              junctionLogs.Log.Contains("create " + Logs) && !junctionLogs.Log.Contains("acl " + Logs),
            "C2: a Logs junction is never given an ACL; only the link is removed and a real protected folder is created");

        var nestedLink = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Path.Combine(App, "x"))
            .Add(Path.Combine(App, @"x\sistema"), link: true, owner: Foreign);
        var nested = Ensure(nestedLink, "Logs");
        var unlink = nestedLink.Log.IndexOf("unlink " + Path.Combine(App, @"x\sistema"));
        check(nested.LinksRemoved.Single() == Path.Combine(App, @"x\sistema") && unlink >= 0 && unlink < nestedLink.Log.IndexOf("acl " + App),
            "C2: redirections under BlackHole are deleted (only the link) before the folder ACL is applied");

        var race = new FakeProtectedFolders { HijackOnCreate = Restore }.Add(ProgramData).Add(App);
        var raced = false;
        try { Ensure(race, "Restauracao"); }
        catch (IOException) { raced = true; }
        check(raced, "C1: a folder that appears with a foreign owner during creation is refused, never used");

        var components = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Path.Combine(App, "a"), link: true);
        check(ProtectedFolders.HasReparseComponent(components, App, Path.Combine(App, @"a\b\c.txt")) &&
              !ProtectedFolders.HasReparseComponent(components, App, Path.Combine(App, @"z\c.txt")) &&
              ProtectedFolders.HasReparseComponent(components, App, @"C:\Windows\c.txt"),
            "C2: every path component under the root is checked for redirections");
    }

    private static void StorageChecks(Action<bool, string> check, string root)
    {
        var storageRoot = Path.Combine(root, "fix-storage");
        Directory.CreateDirectory(storageRoot);
        var keyPath = Path.Combine(storageRoot, "chave-maquina.bin");
        File.WriteAllBytes(keyPath, new byte[] { 1, 2, 3 });
        var acl = new FakeAclApplier();
        acl.UntrustedOwners.Add(keyPath);
        var refused = false;
        try { RestoreStorage.Open(storageRoot, acl, _ => new FakeSecretStore()); }
        catch (UntrustedDataException) { refused = true; }
        check(refused && acl.Applied.Count == 0,
            "C1: the key-file owner is checked BEFORE any ACL is applied (Apply would launder the owner)");

        var sandbox = Path.Combine(root, "fix-deploy");
        var app = Path.Combine(sandbox, "app");
        var protectedRoot = Path.Combine(sandbox, "ProgramData", "BlackHole", "Restauracao");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "ResetExplode.exe"), "exe verdadeiro");
        File.WriteAllText(Path.Combine(app, "ResetExplode.dll"), "dll");
        var files = new LocalRestorerFileSystem();
        var deployed = RestorerDeployment.Deploy(files, app, "ResetExplode.exe", protectedRoot, T0);
        var copy = deployed.RestorerExecutable;
        var stamp = File.GetLastWriteTimeUtc(copy);
        File.WriteAllText(copy, "exe impostor!!", Encoding.ASCII);
        File.SetLastWriteTimeUtc(copy, stamp);
        var again = RestorerDeployment.Deploy(files, app, "ResetExplode.exe", protectedRoot, T0);
        check(new FileInfo(copy).Length == new FileInfo(Path.Combine(app, "ResetExplode.exe")).Length &&
              again.CopiedFiles == 1 && File.ReadAllText(copy) == "exe verdadeiro",
            "C1: a deployed restorer with the same size and date but other content is replaced (SHA-256, not size/date)");

        CompanionChecks(check, root);
    }

    private static string Sha(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void CompanionChecks(Action<bool, string> check, string root)
    {
        var files = new LocalRestorerFileSystem();
        var downloads = Path.Combine(root, "fix-companions", "Downloads");
        var protectedRoot = Path.Combine(root, "fix-companions", "ProgramData", "BlackHole", "Restauracao");
        Directory.CreateDirectory(downloads);
        File.WriteAllText(Path.Combine(downloads, "BlackHole.exe"), "exe");
        foreach (var companion in InstallPayload.Companions) File.WriteAllText(Path.Combine(downloads, companion), "original " + companion);
        var expected = InstallPayload.Companions.ToDictionary(name => name, name => Sha("original " + name), StringComparer.OrdinalIgnoreCase);

        // Uma DLL trocada em Downloads e uma BlackHole.dll plantada para virar "build com várias DLLs".
        var swapped = InstallPayload.Companions[0];
        File.WriteAllText(Path.Combine(downloads, swapped), "DLL DO MALWARE");
        File.WriteAllText(Path.Combine(downloads, "BlackHole.dll"), "plantada");
        File.WriteAllText(Path.Combine(downloads, "version.dll"), "plantada");
        var refused = false;
        try { RestorerDeployment.Deploy(files, downloads, "BlackHole.exe", protectedRoot, T0, expected); }
        catch (InvalidOperationException) { refused = true; }
        var restorer = Path.Combine(protectedRoot, RestoreStorage.RestorerFolderName);
        check(refused && !File.Exists(Path.Combine(restorer, swapped)),
            "M7: a companion DLL whose SHA-256 differs from the published one is never copied to the restorer");

        File.WriteAllText(Path.Combine(downloads, swapped), "original " + swapped);
        var deployed = RestorerDeployment.Deploy(files, downloads, "BlackHole.exe", protectedRoot, T0, expected);
        check(deployed.CopiedFiles == 1 + InstallPayload.Companions.Count &&
              !File.Exists(Path.Combine(restorer, "BlackHole.dll")) && !File.Exists(Path.Combine(restorer, "version.dll")),
            "M7: with published hashes the restorer copies only the exe and verified companions (a planted BlackHole.dll does not switch to folder copy)");
    }
}
