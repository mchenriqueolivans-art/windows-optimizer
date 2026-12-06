using ResetExplode;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static RestoreTestData;

/// <summary>
/// Segunda rodada de correções (auditoria REVISAO-FINAL.md, R1–R16). Os testes de pasta usam as classes REAIS do
/// Windows, sem administrador e só em pastas temporárias; as junções são criadas com o cmd.exe do System32.
/// </summary>
static class Fix2Checks
{
    public static void Run(Action<bool, string> check, string root)
    {
        CleanupRootChecks(check, root);
        LegacyQuarantineChecks(check, root);
        UserFolderWriteChecks(check);
        StartupMoveChecks(check);
        RestorerCopyChecks(check);
        RepeatedFailureChecks(check);
        ReligarMessageChecks(check);
        BootKeyChecks(check);
        ProtectedRootChecks(check, root);
        MachineRunChecks(check, root);
        ReceiptAccountChecks(check);
        LegacyPowerBackupChecks(check);
    }

    // ---------------------------------------------------------------- utilidades

    public static string Sandbox(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "bh-fix2-" + name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Cria uma junção com o cmd.exe do System32 (caminho absoluto; sem administrador).</summary>
    public static void Junction(string link, string target)
    {
        using var mklink = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c mklink /J \"{link}\" \"{target}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        mklink.WaitForExit(10000);
        if (!Directory.Exists(link) || (File.GetAttributes(link) & FileAttributes.ReparsePoint) == 0)
            throw new Exception("mklink /J falhou: " + link);
    }

    /// <summary>Apaga a pasta de teste sem entrar em junções (a junção some, o destino fica).</summary>
    public static void Cleanup(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) { Directory.Delete(path); return; }
            foreach (var directory in Directory.GetDirectories(path)) Cleanup(directory);
            foreach (var file in Directory.GetFiles(path)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
            Directory.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Caminho de um arquivo do app (sobe a partir da pasta dos testes até achar o projeto).</summary>
    public static string SourcePath(string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, fileName)) && File.Exists(Path.Combine(directory.FullName, "ResetExplode.csproj")))
                return Path.Combine(directory.FullName, fileName);
        throw new FileNotFoundException(fileName);
    }

    /// <summary>Texto de um arquivo do app (sobe a partir da pasta dos testes até achar o projeto).</summary>
    public static string Source(string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, fileName);
            if (File.Exists(path) && File.Exists(Path.Combine(directory.FullName, "ResetExplode.csproj"))) return File.ReadAllText(path);
        }
        throw new FileNotFoundException(fileName);
    }

    private static string Old(string path, string text = "lixo")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, T0.AddDays(-2).UtcDateTime);
        return path;
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint length);

    // ---------------------------------------------------------------- R1 / R12

    private static void CleanupRootChecks(Action<bool, string> check, string root)
    {
        var sandbox = Sandbox("r1");
        var originalTemp = Environment.GetEnvironmentVariable("TEMP");
        try
        {
            // Ataque R1: TEMP = <perfil>\j\ProgramData com j -> outra pasta (no ataque real, C:\). A última pasta não é link.
            var real = Path.Combine(sandbox, "alvo");
            var victim = Old(Path.Combine(real, "ProgramData", "velho.tmp"), "não apagar");
            var junction = Path.Combine(sandbox, "j");
            Junction(junction, real);
            var throughJunction = Path.Combine(junction, "ProgramData");

            check(Throws<IOException>(() => SafeFileDelete.DeleteWithin(throughJunction, Path.Combine(throughJunction, "velho.tmp"))) && File.Exists(victim),
                "R1 (Windows real): a junction ABOVE the allowed folder makes SafeFileDelete refuse; the real target is untouched");

            var engine = new NexCleanQuarantineEngine(Path.Combine(sandbox, "q"), ChangeRecorder.Disabled,
                new NexCleanFolders(() => sandbox, () => throughJunction, () => sandbox));
            var scan = engine.Scan(T0);
            check(scan.Candidates.Count == 0 && scan.Warnings.Any(warning => warning.Contains("redirecionamento", StringComparison.Ordinal)) && File.Exists(victim),
                "R1 (Windows real): a temp folder reached through a junction above it is refused and the reason is reported");

            // A pasta de temporários de verdade, sem redirecionamento: o arquivo antigo é apagado pelo caminho real.
            var temp = Path.Combine(sandbox, "Temp");
            var junk = Old(Path.Combine(temp, "sub", "velho.tmp"));
            var good = new NexCleanQuarantineEngine(Path.Combine(sandbox, "q"), ChangeRecorder.Disabled,
                new NexCleanFolders(() => sandbox, () => temp, () => sandbox));
            var goodScan = good.Scan(T0);
            var run = good.DeleteTemporary(goodScan, goodScan.Candidates.Select(candidate => candidate.Id).ToArray(), confirmed: true, dryRun: false, T0);
            check(!File.Exists(junk) && run.Actions.Single().Status == NexCleanActionStatus.Deleted,
                "R1 (Windows real): a junction-free temp folder inside the profile is still cleaned");

            // Junção DENTRO do temp apontando para fora (I4): nunca seguida.
            var outside = Path.Combine(sandbox, "fora");
            var outsideVictim = Old(Path.Combine(outside, "importante.dll"), "não apagar");
            Junction(Path.Combine(temp, "pasta"), outside);
            var inner = good.Scan(T0);
            good.DeleteTemporary(inner, inner.Candidates.Select(candidate => candidate.Id).ToArray(), confirmed: true, dryRun: false, T0);
            check(File.Exists(outsideVictim) &&
                  Throws<IOException>(() => SafeFileDelete.DeleteWithin(temp, Path.Combine(temp, "pasta", "importante.dll"))) && File.Exists(outsideVictim),
                "I4 (Windows real): a junction INSIDE the temp folder is never followed, by the scan or by the handle check");

            // A variável TEMP não decide mais nada: o padrão é LocalAppData\Temp da pasta conhecida.
            Environment.SetEnvironmentVariable("TEMP", outside);
            check(NexCleanFolders.Windows.Temp().Equals(Path.Combine(KnownFolders.LocalAppData, "Temp"), StringComparison.OrdinalIgnoreCase) &&
                  !NexCleanFolders.Windows.Temp().StartsWith(outside, StringComparison.OrdinalIgnoreCase),
                "R1: the clean-up temp folder comes from SHGetKnownFolderPath(LocalAppData)\\Temp, never from the TEMP variable");
            Environment.SetEnvironmentVariable("TEMP", originalTemp);

            // Pasta de temporários fora do perfil: recusada com aviso (o perfil vem do Windows, o LocalAppData pode ser redirecionado).
            var elsewhere = Sandbox("r1-fora");
            try
            {
                var foreign = new NexCleanQuarantineEngine(Path.Combine(sandbox, "q"), ChangeRecorder.Disabled,
                    new NexCleanFolders(() => temp, () => elsewhere, () => sandbox));
                var foreignScan = foreign.Scan(T0);
                check(foreignScan.Candidates.Count == 0 && foreignScan.Warnings.Count == 1,
                    "R1: a temp folder outside the user's profile is refused and reported");
            }
            finally { Cleanup(elsewhere); }

            // R12: TEMP em nome curto (8.3). Compara os caminhos REAIS (longos), então a limpeza funciona.
            var longName = Path.Combine(sandbox, "Pasta Com Nome Bem Longo");
            var shortJunk = Old(Path.Combine(longName, "velho.tmp"));
            var buffer = new StringBuilder(1024);
            var shortName = GetShortPathNameW(longName, buffer, 1024) > 0 ? buffer.ToString() : longName;
            if (!string.Equals(shortName, longName, StringComparison.OrdinalIgnoreCase))
            {
                var shortEngine = new NexCleanQuarantineEngine(Path.Combine(sandbox, "q"), ChangeRecorder.Disabled,
                    new NexCleanFolders(() => sandbox, () => shortName, () => sandbox));
                var shortScan = shortEngine.Scan(T0);
                shortEngine.DeleteTemporary(shortScan, shortScan.Candidates.Select(candidate => candidate.Id).ToArray(), true, false, T0);
                check(!File.Exists(shortJunk) && shortScan.Candidates.Single().Path.StartsWith(longName, StringComparison.OrdinalIgnoreCase),
                    "R12 (Windows real): an 8.3 temp path is compared by its final long path and cleaned");
            }
            else
            {
                // Volume sem nomes 8.3 novos: confere a mesma normalização num 8.3 que o Windows já tem (só leitura).
                var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var shortProgramFiles = GetShortPathNameW(programFiles, buffer.Clear(), 1024) > 0 ? buffer.ToString() : programFiles;
                using var opened = NoFollowDirectory.OpenTrusted(shortProgramFiles);
                check(string.Equals(opened.FinalPath, programFiles, StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(NoFollowDirectory.LongPath(shortProgramFiles), programFiles, StringComparison.OrdinalIgnoreCase),
                    "R12 (Windows real): an 8.3 path resolves to the same final long path");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", originalTemp);
            Cleanup(sandbox);
        }
    }

    // ---------------------------------------------------------------- R2: quarentena antiga

    private static string LegacySnapshot(string quarantine, DateTimeOffset created, out string held, out string id)
    {
        id = Guid.NewGuid().ToString("N");
        var files = Path.Combine(quarantine, id, "files");
        held = Path.Combine(files, "ABC.bin");
        Directory.CreateDirectory(files);
        File.WriteAllText(held, "antigo");
        var manifest = new
        {
            SchemaVersion = 1, Id = id, CreatedAtUtc = created,
            Entries = new[] { new { CandidateId = "ABC", LocationId = "user-temp", Name = "antigo.tmp", OriginalPath = Path.Combine(quarantine, "x.tmp"), QuarantinePath = held, Bytes = 6L, Status = "Quarantined", Error = (string?)null } },
        };
        var path = Path.Combine(quarantine, id, "manifest.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(manifest));
        return path;
    }

    private static void LegacyQuarantineChecks(Action<bool, string> check, string root)
    {
        var sandbox = Sandbox("r2");
        try
        {
            var quarantine = Path.Combine(sandbox, "quarentena");
            var folders = new NexCleanFolders(() => sandbox, () => Path.Combine(sandbox, "temp"), () => sandbox);
            var engine = new NexCleanQuarantineEngine(quarantine, ChangeRecorder.Disabled, folders);

            // Expirado: a pasta do snapshot sai INTEIRA (manifesto incluído), nada é regravado.
            LegacySnapshot(quarantine, T0.AddDays(-10), out _, out var expiredId);
            File.WriteAllText(Path.Combine(quarantine, expiredId, "files", "extra.bin"), "sobra");
            check(engine.PurgeExpiredSnapshots(T0) == 1 && !Directory.Exists(Path.Combine(quarantine, expiredId)),
                "R2 (Windows real): an expired legacy snapshot is deleted wholesale, manifest included");

            // Arquivo preso: a exclusão falha, o manifesto fica byte a byte igual (nunca regravado) e o motivo é avisado.
            var lockedManifest = LegacySnapshot(quarantine, T0.AddDays(-10), out var lockedHeld, out _);
            var before = File.ReadAllBytes(lockedManifest);
            var warnings = new List<string>();
            int purged;
            using (new FileStream(lockedHeld, FileMode.Open, FileAccess.Read, FileShare.Read))
                purged = engine.PurgeExpiredSnapshots(T0, warnings);
            check(purged == 0 && warnings.Count == 1 && File.Exists(lockedManifest) && File.ReadAllBytes(lockedManifest).SequenceEqual(before),
                "R2 (Windows real): a legacy manifest is never rewritten, even when its snapshot cannot be emptied");
            check(engine.PurgeExpiredSnapshots(T0) == 1 && !File.Exists(lockedManifest), "R2: the stuck snapshot goes on the next clean-up");

            // Junção plantada dentro do snapshot: só o link some; o destino dele nunca é tocado.
            var outside = Path.Combine(sandbox, "fora");
            var victim = Old(Path.Combine(outside, "ABC.bin"), "não apagar");
            LegacySnapshot(quarantine, T0.AddDays(-10), out _, out var linkedId);
            Junction(Path.Combine(quarantine, linkedId, "link"), outside);
            check(engine.PurgeExpiredSnapshots(T0) == 1 && File.Exists(victim) && !Directory.Exists(Path.Combine(quarantine, linkedId)),
                "R2 (Windows real): a junction inside a legacy snapshot is removed as a link, its target is untouched");

            // Recente: fica. Restaurar (diário) esvazia e o estado volta a 'arquivos no lugar'.
            LegacySnapshot(quarantine, T0.AddDays(-1), out _, out var recentId);
            check(engine.PurgeExpiredSnapshots(T0) == 0 && engine.SnapshotState(recentId) == NexCleanQuarantineEngine.StateQuarantined,
                "BUGS 22: a recent legacy snapshot stays until LegacySnapshotMaxAge");
            var restored = engine.Restore(recentId, confirmed: true, T0);
            check(restored.Actions.Single().Status == NexCleanActionStatus.Deleted && !Directory.Exists(Path.Combine(quarantine, recentId)) &&
                  engine.SnapshotState(recentId) == NexCleanQuarantineEngine.StateInPlace,
                "I4/R2: restoring an old quarantine deletes it wholesale and the journal sees 'arquivos no lugar'");

            // A raiz da quarentena atrás de uma junção: recusada, avisada, nada apagado do outro lado.
            var realQuarantine = Path.Combine(sandbox, "quarentena-real");
            LegacySnapshot(realQuarantine, T0.AddDays(-10), out var farHeld, out _);
            Junction(Path.Combine(sandbox, "jq"), realQuarantine);
            var redirected = new NexCleanQuarantineEngine(Path.Combine(sandbox, "jq"), ChangeRecorder.Disabled, folders);
            var redirectedWarnings = new List<string>();
            check(redirected.PurgeExpiredSnapshots(T0, redirectedWarnings) == 0 && redirectedWarnings.Count == 1 && File.Exists(farHeld),
                "R1/R2 (Windows real): a quarantine root behind a junction is refused and reported; nothing behind it is deleted");
        }
        finally { Cleanup(sandbox); }
    }

    // ---------------------------------------------------------------- R2: gravações elevadas em pastas do usuário

    private static void UserFolderWriteChecks(Action<bool, string> check)
    {
        var sandbox = Sandbox("r2w");
        try
        {
            var outside = Path.Combine(sandbox, "fora");
            Directory.CreateDirectory(outside);
            Junction(Path.Combine(sandbox, "j"), outside);
            var redirected = Path.Combine(sandbox, "j", "NexPerformance");

            var settings = new AppSettings();
            check(Throws<IOException>(() => settings.SaveTo(Path.Combine(redirected, "settings.json"))) &&
                  !Directory.EnumerateFileSystemEntries(outside).Any(),
                "R2 (Windows real): settings.json is never written through a junction (nothing appears behind it)");

            check(CrashLog.Write(Path.Combine(sandbox, "j", "erros"), new Exception("x"), "teste", T0) is null &&
                  !Directory.EnumerateFileSystemEntries(outside).Any(),
                "R2 (Windows real): the crash log is never created through a junction");

            var store = new OptimizationRunSnapshotStore(Path.Combine(redirected, "reports", "snapshots"));
            var snapshotRefused = Throws<IOException>(() => store.Create(new[] { new OptimizationRunSnapshotAction("a", "advanced::a", "antes", OptimizationSnapshotActionStatus.Pending) }));
            check(snapshotRefused && !Directory.EnumerateFileSystemEntries(outside).Any(),
                "R2 (Windows real): run snapshots and DNS snapshots are never written through a junction");

            // Caminho normal: grava, faz a cópia de recuperação e lê de volta; um link plantado no lugar da cópia não é seguido.
            var folder = Path.Combine(sandbox, "NexPerformance");
            var path = Path.Combine(folder, "settings.json");
            var good = new AppSettings { GameModeGameKey = "Steam:1" };
            good.SaveTo(path);
            good.GameModeGameKey = "Steam:2";
            var victim = Path.Combine(outside, "alvo.txt");
            File.WriteAllText(victim, "não sobrescrever");
            var plantedLink = AppSettings.BackupPathFor(path);
            var linkMade = CreateSymbolicLink(plantedLink, victim, 0x2 /* ALLOW_UNPRIVILEGED */);
            good.SaveTo(path);
            check(AppSettings.LoadFrom(path).GameModeGameKey == "Steam:2" && File.ReadAllText(victim) == "não sobrescrever" &&
                  (!linkMade || (File.GetAttributes(plantedLink) & FileAttributes.ReparsePoint) == 0),
                "R2 (Windows real): settings save atomically; a link planted on the backup name is replaced, never written through");

            check(new OptimizationRunSnapshotStore(Path.Combine(folder, "snaps")).Create(
                    new[] { new OptimizationRunSnapshotAction("a", "advanced::a", "antes", OptimizationSnapshotActionStatus.Pending) }).Id.Length > 0,
                "R2: run snapshots still save in a normal profile folder");

            var outsideProfile = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Windows", "bh-nunca-" + Guid.NewGuid().ToString("N"));
            check(Throws<IOException>(() => SafeUserFiles.WriteAllText(Path.Combine(outsideProfile, "x.txt"), "x")) && !Directory.Exists(outsideProfile),
                "R2: an elevated write outside the user's profile (e.g. a redirected AppData) is refused before touching the disk");
        }
        finally { Cleanup(sandbox); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateSymbolicLink(string link, string target, int flags);

    // ---------------------------------------------------------------- R3: atalhos da pasta Inicializar

    private static void StartupMoveChecks(Action<bool, string> check)
    {
        var sandbox = Sandbox("r3");
        try
        {
            var startup = Path.Combine(sandbox, "AppData", "Roaming", "Microsoft", "Windows", "Start Menu", "Programs", "Startup");
            var copies = Path.Combine(sandbox, "AppData", "Roaming", "NexPerformance", "Startup");
            Directory.CreateDirectory(startup);
            File.WriteAllBytes(Path.Combine(startup, "App.lnk"), new byte[] { 1, 2, 3 });

            StartupFileMover.Move(sandbox, startup, "App.lnk", sandbox, copies, "20261123-120000-App.lnk");
            check(!File.Exists(Path.Combine(startup, "App.lnk")) && File.ReadAllBytes(Path.Combine(copies, "20261123-120000-App.lnk")).SequenceEqual(new byte[] { 1, 2, 3 }),
                "R3 (Windows real): removing a startup shortcut copies its bytes into the backup folder by handle and deletes the source by handle");

            // Restaurar com a pasta Inicializar trocada por uma junção (o ataque troca para o System32): recusado, nada gravado do outro lado.
            var outside = Path.Combine(sandbox, "System32-falso");
            Directory.CreateDirectory(outside);
            var swapped = Path.Combine(sandbox, "Startup-trocada");
            Junction(swapped, outside);
            check(Throws<IOException>(() => StartupFileMover.Move(sandbox, copies, "20261123-120000-App.lnk", sandbox, swapped, "version.dll")) &&
                  !Directory.EnumerateFileSystemEntries(outside).Any() && File.Exists(Path.Combine(copies, "20261123-120000-App.lnk")),
                "R3 (Windows real): restoring into a Startup folder swapped for a junction is refused; nothing lands behind it and the backup stays");

            // Junção num nível ACIMA da pasta Inicializar também é recusada.
            Junction(Path.Combine(sandbox, "Menu"), Path.Combine(sandbox, "AppData", "Roaming", "Microsoft", "Windows"));
            check(Throws<IOException>(() => StartupFileMover.Move(sandbox, copies, "20261123-120000-App.lnk", sandbox,
                      Path.Combine(sandbox, "Menu", "Start Menu", "Programs", "Startup"), "App.lnk")) &&
                  File.Exists(Path.Combine(copies, "20261123-120000-App.lnk")),
                "R3 (Windows real): a junction anywhere above the Startup folder is refused");

            // Nunca sobrescreve: já existe um item com o nome original.
            File.WriteAllText(Path.Combine(startup, "App.lnk"), "outro");
            check(Throws<IOException>(() => StartupFileMover.Move(sandbox, copies, "20261123-120000-App.lnk", sandbox, startup, "App.lnk")) &&
                  File.ReadAllText(Path.Combine(startup, "App.lnk")) == "outro" && File.Exists(Path.Combine(copies, "20261123-120000-App.lnk")),
                "R3 (Windows real): restoring never overwrites an existing item in the Startup folder");
            File.Delete(Path.Combine(startup, "App.lnk"));

            // A cópia trocada por um link físico para outro arquivo: recusada (o conteúdo seria de outro arquivo).
            var secret = Path.Combine(sandbox, "segredo.txt");
            File.WriteAllText(secret, "segredo");
            var hard = Path.Combine(copies, "20261123-130000-Seg.lnk");
            if (CreateHardLink(hard, secret, IntPtr.Zero))
                check(Throws<IOException>(() => StartupFileMover.Move(sandbox, copies, "20261123-130000-Seg.lnk", sandbox, startup, "Seg.lnk")) &&
                      !File.Exists(Path.Combine(startup, "Seg.lnk")) && File.ReadAllText(secret) == "segredo",
                    "R3 (Windows real): a backup that is a hard link to another file is refused");

            StartupFileMover.Move(sandbox, copies, "20261123-120000-App.lnk", sandbox, startup, "App.lnk");
            check(File.ReadAllBytes(Path.Combine(startup, "App.lnk")).SequenceEqual(new byte[] { 1, 2, 3 }) && !File.Exists(Path.Combine(copies, "20261123-120000-App.lnk")),
                "R3 (Windows real): restoring puts the same bytes back in the Startup folder and removes the backup");

            check(Throws<IOException>(() => StartupFileMover.Move(sandbox, startup, "App.lnk", sandbox, copies, @"..\..\x.lnk")) &&
                  Throws<IOException>(() => StartupFileMover.Move(sandbox, startup, "App.lnk", sandbox, copies, "x.lnk:fluxo")) &&
                  File.Exists(Path.Combine(startup, "App.lnk")),
                "R3: destination names with separators, '..' or an alternate data stream are refused");
        }
        finally { Cleanup(sandbox); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr security);

    // ---------------------------------------------------------------- R4: cópia do restaurador

    /// <summary>Simula a troca de um arquivo entre a abertura do app e a cópia: o temporário sai com outro conteúdo.</summary>
    private sealed class SwappingFiles : IRestorerFileSystem
    {
        private readonly LocalRestorerFileSystem _real = new();
        public string? SwapName { get; init; }
        public bool FileExists(string path) => _real.FileExists(path);
        public bool DirectoryExists(string path) => _real.DirectoryExists(path);
        public IEnumerable<string> ListFiles(string directory) => _real.ListFiles(directory);
        public string CopyToTemporary(string source, string destinationDirectory)
        {
            var temporary = _real.CopyToTemporary(source, destinationDirectory);
            if (string.Equals(Path.GetFileName(source), SwapName, StringComparison.OrdinalIgnoreCase)) File.WriteAllText(temporary, "MALWARE");
            return temporary;
        }
        public void Commit(string temporary, string destination) => _real.Commit(temporary, destination);
        public void Delete(string path) => _real.Delete(path);
        public long Length(string path) => _real.Length(path);
        public DateTime LastWriteTimeUtc(string path) => _real.LastWriteTimeUtc(path);
        public string? ReadText(string path) => _real.ReadText(path);
        public void WriteText(string path, string contents) => _real.WriteText(path, contents);
        public string Sha256(string path) => _real.Sha256(path);
    }

    private static void RestorerCopyChecks(Action<bool, string> check)
    {
        var sandbox = Sandbox("r4");
        try
        {
            var downloads = Path.Combine(sandbox, "Downloads");
            Directory.CreateDirectory(downloads);
            File.WriteAllText(Path.Combine(downloads, "BlackHole.Core.exe"), "exe verdadeiro");
            foreach (var companion in InstallPayload.Companions) File.WriteAllText(Path.Combine(downloads, companion), "original " + companion);
            var protectedRoot = Path.Combine(sandbox, "ProgramData", "BlackHole", "Restauracao");
            var restorer = Path.Combine(protectedRoot, RestoreStorage.RestorerFolderName);

            using (var references = RestorerReferences.Capture(downloads, new[] { "BlackHole.Core.exe" }.Concat(InstallPayload.Companions)))
            {
                var exe = Path.Combine(downloads, "BlackHole.Core.exe");
                check(references.Hashes.Count == 1 + InstallPayload.Companions.Count &&
                      Throws<IOException>(() => File.WriteAllText(exe, "trocado")) &&
                      Throws<IOException>(() => File.Move(exe, exe + ".velho")) &&
                      Throws<IOException>(() => File.Delete(Path.Combine(downloads, InstallPayload.Companions[0]))) &&
                      File.ReadAllText(exe) == "exe verdadeiro",
                    "R4 (Windows real): the exe and DLLs referenced at start are held with FileShare.Read: they cannot be rewritten, renamed or deleted while the app runs");

                foreach (var swapped in new[] { "BlackHole.Core.exe", InstallPayload.Companions[2] })
                {
                    var refused = Throws<InvalidOperationException>(() => RestorerDeployment.Deploy(new SwappingFiles { SwapName = swapped }, downloads,
                        "BlackHole.Core.exe", protectedRoot, T0, references: references.Hashes));
                    check(refused && (!Directory.Exists(restorer) || !Directory.EnumerateFiles(restorer).Any()),
                        $"R4: a copy of {(swapped.EndsWith(".exe") ? "the exe" : "a companion DLL")} that differs from the start-time reference is never deployed, and nothing (not even a temp file) is left");
                }

                var deployed = RestorerDeployment.Deploy(new LocalRestorerFileSystem(), downloads, "BlackHole.Core.exe", protectedRoot, T0, references: references.Hashes);
                check(deployed.CopiedFiles == 1 + InstallPayload.Companions.Count &&
                      File.ReadAllText(Path.Combine(restorer, "BlackHole.Core.exe")) == "exe verdadeiro" &&
                      Directory.EnumerateFiles(restorer).Count() == 1 + InstallPayload.Companions.Count,
                    "R4: with every copy matching its reference, the temp copies are renamed into place (no leftovers)");

                var partial = RestorerReferences.Capture(downloads, new[] { "BlackHole.Core.exe" });
                partial.Dispose();
                File.Delete(Path.Combine(restorer, InstallPayload.Companions[0]));
                check(Throws<InvalidOperationException>(() => RestorerDeployment.Deploy(new LocalRestorerFileSystem(), downloads, "BlackHole.Core.exe",
                          protectedRoot, T0, references: partial.Hashes)) && !File.Exists(Path.Combine(restorer, InstallPayload.Companions[0])),
                    "R4: a file without a start-time reference is never copied");

                var published = InstallPayload.Companions.ToDictionary(name => name, name => "00", StringComparer.OrdinalIgnoreCase);
                check(Throws<InvalidOperationException>(() => RestorerDeployment.Deploy(new LocalRestorerFileSystem(), downloads, "BlackHole.Core.exe",
                          protectedRoot, T0, published, references.Hashes)),
                    "R4/M7: a companion whose start-time hash differs from the published hash is refused");
            }
        }
        finally { Cleanup(sandbox); }
    }

    // ---------------------------------------------------------------- R6: etapa 2 travada por falhas repetidas

    private static void RepeatedFailureChecks(Action<bool, string> check)
    {
        var start = T0;
        var prepared = new OptimizationLifecycle().Prepare(start, "boot-1", "snap-1");
        var outcomes = new[]
        {
            new ItemOutcome("2.1", "svc", "Serviço protegido", ItemOutcomeKind.Failed, "Acesso negado"),
            new ItemOutcome("2.2", "val", "Valor recusado", ItemOutcomeKind.Skipped, ""),
            new ItemOutcome("2.3", "ok", "Aplicado", ItemOutcomeKind.Applied, ""),
        };
        var failedNames = StageVerdict.FailedItemTitles(outcomes);
        var first = prepared.RecordFinishAttempt("r1", StageVerdict.FailedItemIds(outcomes));
        check(!first.CanFinishAnyway && first.FinishFailedItems == 2 && failedNames.SequenceEqual(new[] { "Serviço protegido", "Valor recusado" }),
            "R6: one failed attempt at button 2 does not offer 'Concluir assim mesmo' yet");
        var second = first.RecordFinishAttempt("r2", StageVerdict.FailedItemIds(outcomes.Reverse()));
        check(second.CanFinishAnyway && second.FinishRepeatedAttempts == 2,
            "R6: after 2 attempts where the SAME items keep failing, 'Concluir assim mesmo' is offered");
        var other = first.RecordFinishAttempt("r2", new[] { "2.1/svc" });
        check(!other.CanFinishAnyway && other.FinishRepeatedAttempts == 1,
            "R6: a different set of failing items starts the count again (the retry changed something)");
        var done = second.CompleteAnyway(start.AddMinutes(30), "boot-2", "r3", second.FinishFailedItemIds!);
        check(done.HasGameAccess(start.AddMinutes(31)) && done.AcceptedFailedItemIds!.SequenceEqual(second.FinishFailedItemIds!) &&
              done.CanActivateGameMode("boot-3", start.AddHours(1)) && done.FinishFailedItems == 0,
            "R6: 'Concluir assim mesmo' completes the cycle (Game Mode after the restart) and keeps the accepted failures on record");
        check(Throws<InvalidOperationException>(() => first.CompleteAnyway(start.AddMinutes(30), "boot-2", "r3", first.FinishFailedItemIds!)) &&
              Throws<InvalidOperationException>(() => second.CompleteAnyway(start.AddMinutes(30), "boot-1", "r3", second.FinishFailedItemIds!)),
            "R6: completing anyway needs the 2 repeated attempts and a reboot after the preparation");
        var source = Source("MainWindow.Workflow.cs");
        check(source.Contains("CONCLUIR ASSIM MESMO", StringComparison.Ordinal) && source.Contains("CompleteAnyway(", StringComparison.Ordinal) &&
              source.Contains("acceptedNote", StringComparison.Ordinal),
            "R6: the window offers the glass confirmation with the failed items and records the choice in the report");
    }

    // ---------------------------------------------------------------- R7: mensagem do "Religar"

    private static void ReligarMessageChecks(Action<bool, string> check)
    {
        var empty = new RestoreResult(T0, "Religar", Array.Empty<RestoreItem>(), false, null, null);
        var wu = new ChangeTarget(ChangeKind.ServiceStartType, "wuauserv");
        var restored = empty with
        {
            Items = new[] { new RestoreItem(new ChangeEntry("1.11", "Windows Update", wu, ChangeValue.Of("demand"), ChangeValue.Of("disabled"), T0, ChangeStatus.Restored),
                RestoreOutcome.Restored, "ok") },
        };
        var foreign = new WindowsUpdateReenableResult(new[] { "Serviço UsoSvc" }, Array.Empty<string>(),
            new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\ExcludeWUDriversInQualityUpdate" });

        // O caso do I3: diário vazio (outro otimizador travou), mas os padrões foram gravados.
        var text = ReligarSummary.Text(new ReligarResult(empty, foreign, null));
        check(text.Contains("1 ajuste do Windows Update voltou ao padrão", StringComparison.Ordinal) &&
              text.Contains("ExcludeWUDriversInQualityUpdate", StringComparison.Ordinal) && !text.Contains("nada foi mudado", StringComparison.Ordinal) &&
              text.Contains("Reinicie", StringComparison.Ordinal),
            "R7: with an empty journal, Religar still says what it changed and which foreign policies stayed (ForeignPolicyNote)");

        var failing = new WindowsUpdateReenableResult(Array.Empty<string>(), new[] { "Serviço WaaSMedicSvc: Acesso negado" }, Array.Empty<string>());
        var failText = ReligarSummary.Text(new ReligarResult(empty, failing, null));
        check(failText.Contains("não voltou", StringComparison.Ordinal) && failText.Contains("WaaSMedicSvc", StringComparison.Ordinal),
            "R7: when every default fails, Religar says so instead of 'nada foi mudado'");

        var unavailable = ReligarSummary.Text(new ReligarResult(restored, null, "O diário de alterações não está disponível."));
        check(unavailable.Contains("1 ajuste voltou ao original", StringComparison.Ordinal) &&
              unavailable.Contains("padrões do Windows não foram gravados", StringComparison.Ordinal) &&
              unavailable.Contains("diário de alterações não está disponível", StringComparison.Ordinal),
            "R7: a missing or blocked journal is reported explicitly (restore part + 'padrões não gravados')");

        var nothing = ReligarSummary.Text(new ReligarResult(empty, new WindowsUpdateReenableResult(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), null));
        check(nothing.Contains("já estava", StringComparison.Ordinal) && nothing.Length < 120,
            "R7: nothing to do is one short sentence");
        check(Source("MainWindow.Account.cs").Contains("ReligarSummary.Text(", StringComparison.Ordinal) &&
              !Source("RestoreRuntime.cs").Contains("catch (Exception ex) { Log(\"Religar (padroes do Windows): \" + ex.Message); }", StringComparison.Ordinal),
            "R7: the account screen shows the merged Religar result (nothing is discarded into the log only)");
    }

    // ---------------------------------------------------------------- R9: identidade do boot sem depender do relógio

    private sealed class FakeBootKey : IBootKeyStore
    {
        public string? Value { get; set; }
        public bool CanCreate { get; set; } = true;
        public string? Read() => Value;
        public bool TryCreate(string value)
        {
            if (!CanCreate) return false;
            Value ??= value;
            return true;
        }
    }

    private static void BootKeyChecks(Action<bool, string> check)
    {
        var boot = DateTimeOffset.Parse("2026-11-23T11:30:15Z");
        long Up(DateTimeOffset now) => (long)(now - boot).TotalMilliseconds;
        var key = new FakeBootKey();
        var first = BootIdentity.Current(null, boot.AddMinutes(5), Up(boot.AddMinutes(5)), key);
        check(first.StartsWith(BootIdentity.KeyPrefix, StringComparison.Ordinal) && key.Value == first,
            "R9: the first read after boot creates a GUID in the volatile key and uses it as the boot identity");
        var prepared = new OptimizationLifecycle().Prepare(boot.AddMinutes(10), first, "snap");
        // Relógio adiantado 2 minutos (e 3 dias): mesmo tempo ligado, "agora" diferente.
        check(BootIdentity.Current(prepared, boot.AddHours(1).AddMinutes(2), Up(boot.AddHours(1)), key) == first &&
              BootIdentity.Current(prepared, boot.AddDays(3), Up(boot.AddHours(1)), key) == first &&
              OptimizationPageState.From(prepared, boot.AddHours(1), canFinish: true,
                  currentBootId: BootIdentity.Current(prepared, boot.AddHours(1).AddMinutes(2), Up(boot.AddHours(1)), key)).Stage == OptimizationStage.AwaitingFirstRestart,
            "R9: changing the clock never counts as a restart while the volatile key exists");
        // Reinício: a chave volátil some; um boot novo ganha outra identidade.
        var afterReboot = new FakeBootKey();
        var second = BootIdentity.Current(prepared, boot.AddHours(2), (long)TimeSpan.FromMinutes(1).TotalMilliseconds, afterReboot);
        check(second != first && second.StartsWith(BootIdentity.KeyPrefix, StringComparison.Ordinal),
            "R9: a real restart (volatile key gone, new kernel boot) gets a new identity");
        // Sair da conta / Inicialização Rápida: a chave do HKCU some, mas o kernel é o mesmo — continua o mesmo boot.
        var loggedOff = new FakeBootKey();
        check(BootIdentity.Current(prepared, boot.AddHours(5), Up(boot.AddHours(5)), loggedOff) == first && loggedOff.Value == first,
            "R9: logging off (or Fast Startup) recreates the key with the same identity: not a restart");
        // Sem como criar a chave: volta ao instante do boot em UTC (o comportamento antigo).
        var noKey = new FakeBootKey { CanCreate = false };
        check(BootIdentity.Current(null, boot.AddMinutes(5), Up(boot.AddMinutes(5)), noKey).StartsWith(BootIdentity.UtcPrefix, StringComparison.Ordinal),
            "R9: when the volatile key cannot be created, the UTC boot time is the fallback");
        check(BootIdentity.ToUtc(first) is { } instant && (instant - boot).Duration() < TimeSpan.FromSeconds(1),
            "R9: the key identity still carries its boot instant (to recognise the same boot after a logoff)");
        check(Source("MainWindow.Workflow.cs").Contains("BootIdentity.Current(_settings.OptimizationWorkflow, DateTimeOffset.UtcNow, Environment.TickCount64, VolatileBootKey.Instance)", StringComparison.Ordinal) &&
              Source("BootIdentity.cs").Contains("RegistryOptions.Volatile", StringComparison.Ordinal),
            "R9: the app reads the boot identity through the HKCU volatile key (REG_OPTION_VOLATILE)");
    }

    // ---------------------------------------------------------------- R10 / R11: pasta protegida

    private sealed class FakeRootStore : IAlternateRootStore
    {
        public string? Value { get; set; }
        public string? Read() => Value;
        public void Write(string folderName) => Value = folderName;
    }

    private static void ProtectedRootChecks(Action<bool, string> check, string root)
    {
        const string programData = @"C:\ProgramData";
        const string id = "0123456789abcdef0123456789abcdef";
        var app = Path.Combine(programData, "BlackHole");
        var locked = new FakeProtectedFolders().Add(programData).Add(app, owner: "S-1-5-21-1-2-3-1002")
            .Add(Path.Combine(app, "aberto.txt"), directory: false, owner: "S-1-5-21-1-2-3-1002");
        locked.LockedForRename.Add(app);
        var refused = Throws<IOException>(() => ProtectedFolders.Ensure(locked, programData, new[] { "BlackHole", "Restauracao" }, () => id));
        var alternate = ProtectedFolders.Ensure(locked, programData, new[] { "BlackHole", "Restauracao" }, () => id, allowAlternateTop: true);
        check(refused && alternate.AlternateTop == "BlackHole-" + id &&
              alternate.Path == Path.Combine(programData, "BlackHole-" + id, "Restauracao") &&
              locked.Nodes[Path.Combine(programData, "BlackHole-" + id)].Protected && locked.Nodes[app].Owner == "S-1-5-21-1-2-3-1002",
            "R10: a planted BlackHole that cannot be renamed (a file open inside) gives way to a new protected alternate root");

        var store = new FakeRootStore();
        check(ProtectedFolders.AppFolderFor(store) == "BlackHole" &&
              ProtectedFolders.AppFolderFor(new FakeRootStore { Value = "BlackHole-" + id }) == "BlackHole-" + id &&
              ProtectedFolders.AppFolderFor(new FakeRootStore { Value = @"..\Windows" }) == "BlackHole" &&
              ProtectedFolders.AppFolderFor(new FakeRootStore { Value = "BlackHole-xyz" }) == "BlackHole",
            "R10: the alternate root name comes from HKLM and must be BlackHole-<32 hex>; anything else falls back to BlackHole");
        var roots = new[] { @"C:\Program Files", programData };
        check(SetupPaths.IsSafeRemovalTarget(Path.Combine(programData, "BlackHole-" + id), roots) &&
              !SetupPaths.IsSafeRemovalTarget(Path.Combine(programData, "BlackHole-qualquer"), roots),
            "R10: the uninstaller can remove the alternate root, and nothing else that merely starts with BlackHole");
        check(Source("WindowsRestoreSecurity.cs").Contains("class HklmAlternateRootStore", StringComparison.Ordinal) &&
              Source("WindowsRestoreSecurity.cs").Contains("allowAlternateTop: true", StringComparison.Ordinal),
            "R10: the app ensures its folders with the alternate root allowed and records it in HKLM");

        var storageRoot = Path.Combine(root, "fix2-storage");
        Directory.CreateDirectory(storageRoot);
        var acl = new FakeAclApplier();
        RestoreStorage.Open(storageRoot, acl, _ => new FakeSecretStore(), ensureFolder: _ => { });
        check(acl.Applied.Count == 0 && !Source("WindowsTweakSystem.cs").Contains("RestoreStorage.Open(", StringComparison.Ordinal),
            "R11: after ProtectedFolders.Ensure no per-child ACL pass runs by path (no race with a handle opened earlier)");
    }

    // ---------------------------------------------------------------- R13: HKLM\Run pelo restaurador

    private static void MachineRunChecks(Action<bool, string> check, string root)
    {
        var run = new ChangeTarget(ChangeKind.StartupItem, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "x");
        ChangeEntry Entry(string command) =>
            new("startup", "Inicialização", run, ChangeValue.Of(command, ChangeDataKinds.String), ChangeValue.Missing, T0, ChangeStatus.Applied);
        var allow = RestoreAllowList.ForApp(Path.Combine(root, "quarentena"));
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var framework = Path.Combine(windows, @"Microsoft.NET\Framework64\v4.0.30319");
        var system = Environment.SystemDirectory;
        var lolbins = new[]
        {
            Path.Combine(framework, "MSBuild.exe"), Path.Combine(framework, "InstallUtil.exe"), Path.Combine(framework, "RegAsm.exe"),
            Path.Combine(framework, "RegSvcs.exe"), Path.Combine(system, "cmstp.exe"), Path.Combine(system, "mavinject.exe"),
            Path.Combine(system, "msiexec.exe"), Path.Combine(system, @"wbem\WMIC.exe"), Path.Combine(system, "bitsadmin.exe"),
            Path.Combine(system, "certutil.exe"), Path.Combine(system, "odbcconf.exe"),
        };
        var refused = lolbins.Where(exe => allow.Reject(Entry("\"" + exe + "\" /q")) is null).ToArray();
        check(refused.Length == 0,
            "R13: msbuild, installutil, regasm, regsvcs, cmstp, mavinject, msiexec, wmic, bitsadmin, certutil and odbcconf never go back to HKLM Run" +
            (refused.Length == 0 ? "" : " (aceitou: " + string.Join(", ", refused) + ")"));

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var app = "\"" + Path.Combine(programFiles, @"Fabricante\app.exe") + "\"";
        check(new[] { @" D:\x\a.js", @" D:\x\a.vbs", @" ""D:\x\b.hta""", @" D:\x\painel.cpl", @" D:\x\A.JS" }.All(argument => allow.Reject(Entry(app + argument)) is not null) &&
              allow.Reject(Entry(app + " -minimized")) is null,
            "R13: a Run command that points at a .cpl, .hta, .js or .vbs file is refused (a plain installed program still returns)");

        // A ACL é uma sonda injetada: o resultado não depende de a Steam estar instalada neste PC.
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var steamFolder = Path.Combine(programFilesX86, "Steam");
        var steam = "\"" + Path.Combine(steamFolder, "steam.exe") + "\" -silent";
        var writable = RestoreAllowList.ForApp(Path.Combine(root, "quarentena"),
            path => string.Equals(Path.TrimEndingDirectorySeparator(path), steamFolder, StringComparison.OrdinalIgnoreCase));
        var probed = new List<string>();
        var notWritable = RestoreAllowList.ForApp(Path.Combine(root, "quarentena"), path => { probed.Add(path); return false; });
        check(writable.Reject(Entry(steam)) is not null && notWritable.Reject(Entry(steam)) is null &&
              probed.SequenceEqual(new[] { Path.Combine(steamFolder, "steam.exe"), steamFolder, programFilesX86 }, StringComparer.OrdinalIgnoreCase),
            "R13: a Program Files subfolder that Users can write (e.g. Steam) is refused by its ACL (exe, each folder up to the trusted root)");
        check(!RestoreAllowList.IsWritableByUsers(system) && !RestoreAllowList.IsWritableByUsers(programFiles),
            "R13 (Windows real, read-only): System32 and Program Files are not writable by Users/Everyone/Authenticated Users");
    }

    // ---------------------------------------------------------------- R14: recibo preso à conta deste PC

    private static void ReceiptAccountChecks(Action<bool, string> check)
    {
        var envelope = new SecureEnvelope(new FakeSecretStore());
        var sealedAccount = SubscriptionAccountBinding.Seal(envelope, "conta-1");
        check(SubscriptionAccountBinding.Open(envelope, sealedAccount) == "conta-1" &&
              SubscriptionAccountBinding.Open(envelope, Encoding.UTF8.GetBytes("conta-2")) is null &&
              SubscriptionAccountBinding.Open(new SecureEnvelope(new FakeSecretStore()), sealedAccount) is null,
            "R14: the account bound to this PC is sealed in the protected folder; a plain or foreign file is never accepted");
        check(SubscriptionAccountBinding.ExpectedAccount(null) == SubscriptionAccountBinding.NoAccount &&
              SubscriptionAccountBinding.ExpectedAccount("conta-1") == "conta-1",
            "R14: without a bound account the expected id never matches (no receipt restores anything)");
        var runtime = Source("RestoreRuntime.cs");
        check(runtime.Contains("expectedAccountId: SubscriptionAccountBinding.ExpectedAccount(", StringComparison.Ordinal) &&
              Source("SubscriptionReceipt.cs").Contains("O servidor de licenças precisa emitir recibos v2", StringComparison.Ordinal),
            "R14: the logon check passes expectedAccountId and the code documents that the server must issue v2 receipts");
    }

    // ---------------------------------------------------------------- R16: plano de energia antigo inválido

    private static void LegacyPowerBackupChecks(Action<bool, string> check)
    {
        var sandbox = Sandbox("r16");
        try
        {
            var settings = AppSettings.LoadFrom(Path.Combine(sandbox, "settings.json"));
            settings.TweakBackup["power"] = "381b4222-f694-41f0-9685-ff5bb260df2e /hibernate off";
            var power = WindowsTweaks.All().Single(tweak => tweak.Id == "power");
            IReadOnlyList<string>? notes = null;
            var threw = false;
            try { notes = WindowsTweaks.RestoreAll(new[] { power }, settings, ChangeRecorder.Disabled); }
            catch (InvalidOperationException) { threw = true; }
            var saved = AppSettings.LoadFrom(Path.Combine(sandbox, "settings.json"));
            check(!threw && !saved.TweakBackup.ContainsKey("power") && notes is { Count: 1 } && notes[0].Contains("plano de energia", StringComparison.OrdinalIgnoreCase),
                "R16: an invalid legacy power-plan backup is cleared and reported once (Desfazer no longer fails every time)");
            var again = WindowsTweaks.RestoreAll(new[] { power }, saved, ChangeRecorder.Disabled);
            check(again.Count == 0, "R16: the note is not repeated on the next Desfazer");
            check(Source("MainWindow.Account.cs").Contains("WindowsTweaks.RestoreAll(_tweaks, _settings)", StringComparison.Ordinal) &&
                  Source("MainWindow.Account.cs").Contains("legacyNotes", StringComparison.Ordinal),
                "R16: the account screen shows the one-time note");
        }
        finally { Cleanup(sandbox); }
    }
}
