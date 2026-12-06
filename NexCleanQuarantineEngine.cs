using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ResetExplode;

public sealed record NexCleanCandidate(
    string Id,
    string LocationId,
    string Name,
    string Path,
    long Bytes,
    DateTimeOffset LastWriteTimeUtc);

public sealed record NexCleanScan(
    DateTimeOffset GeneratedAtUtc,
    bool ReadOnly,
    IReadOnlyList<NexCleanCandidate> Candidates,
    IReadOnlyList<string> Warnings)
{
    public long TotalBytes => Candidates.Sum(candidate => candidate.Bytes);
}

public enum NexCleanActionStatus
{
    DryRun,
    ConfirmationRequired,
    Quarantined,
    Restored,
    Skipped,
    /// <summary>Temporário apagado (sem volta por natureza; registrado no diário como não restaurável).</summary>
    Deleted,
    Failed,
}

public sealed record NexCleanActionResult(
    string CandidateId,
    string Name,
    NexCleanActionStatus Status,
    string Message);

public sealed record NexCleanRun(
    string? SnapshotId,
    bool DryRun,
    IReadOnlyList<NexCleanActionResult> Actions,
    IReadOnlyList<string> Warnings);

public sealed record NexCleanSnapshotSummary(string SnapshotId, DateTimeOffset CreatedAtUtc, int FilesAvailableToRestore, long BytesAvailableToRestore);

/// <summary>
/// De onde a limpeza parte (auditoria R1): o perfil (HKLM\...\ProfileList) e os temporários em
/// <c>LocalAppData\Temp</c> pelo SHGetKnownFolderPath — nunca a variável TEMP, que qualquer programa da conta troca.
/// <see cref="QuarantineContainer"/> é a pasta dos perfis (C:\Users): a quarentena antiga pode ser de outro perfil
/// quando quem esvazia é o restaurador (SYSTEM).
/// </summary>
public sealed record NexCleanFolders(Func<string> Profile, Func<string> Temp, Func<string> QuarantineContainer)
{
    public static NexCleanFolders Windows { get; } = new(() => KnownFolders.Profile, () => KnownFolders.UserTemp, () => KnownFolders.UserProfiles);
}

/// <summary>
/// Leitura dos temporários do usuário e limpeza SÓ POR EXCLUSÃO (auditoria I4): nada é movido para uma quarentena.
/// A quarentena de versões anteriores só é lida para ser esvaziada.
/// </summary>
public sealed class NexCleanQuarantineEngine
{
    private const int MaximumFilesPerLocation = 500;
    private static readonly TimeSpan MinimumFileAge = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _quarantineRoot;
    private readonly ChangeRecorder? _recorder;
    private readonly NexCleanFolders _folders;

    /// <summary>Estado de uma execução de quarentena no diário: arquivos no lugar original (nada a desfazer).</summary>
    public const string StateInPlace = "arquivos-no-lugar";
    /// <summary>Arquivos guardados na quarentena e os caminhos originais livres para recebê-los de volta.</summary>
    public const string StateQuarantined = "em-quarentena";
    /// <summary>Arquivos na quarentena, mas algum caminho original foi ocupado depois; nada é sobrescrito.</summary>
    public const string StateBlocked = "local-ocupado";

    private sealed record CleanRoot(string Id, string Path);
    private sealed record ManifestEntry(string CandidateId, string LocationId, string Name, string OriginalPath, string QuarantinePath, long Bytes, string Status, string? Error = null);
    private sealed record Manifest(int SchemaVersion, string Id, DateTimeOffset CreatedAtUtc, IReadOnlyList<ManifestEntry> Entries);

    public NexCleanQuarantineEngine(string quarantineDirectory) : this(quarantineDirectory, recorder: null) { }

    /// <param name="recorder">Diário de alterações; nulo usa o do aplicativo (<see cref="ChangeRecorder.Ambient"/>).</param>
    /// <param name="folders">Pastas de partida; nulo usa as do Windows (<see cref="NexCleanFolders.Windows"/>).</param>
    public NexCleanQuarantineEngine(string quarantineDirectory, ChangeRecorder? recorder, NexCleanFolders? folders = null)
    {
        _quarantineRoot = Path.GetFullPath(quarantineDirectory);
        _recorder = recorder;
        _folders = folders ?? NexCleanFolders.Windows;
    }

    public string QuarantineRoot => _quarantineRoot;

    /// <summary>
    /// Estado atual de uma execução, para o diário: <see cref="StateInPlace"/>, <see cref="StateQuarantined"/> ou
    /// <see cref="StateBlocked"/>. Lança quando o snapshot não existe ou não pode ser lido.
    /// </summary>
    public string SnapshotState(string snapshotId)
    {
        // Esvaziado (a pasta do snapshot foi apagada inteira): nada mais guardado.
        if (Guid.TryParseExact(snapshotId, "N", out _) && !SnapshotDirectoryExists(snapshotId)) return StateInPlace;
        var manifest = LoadManifest(snapshotId, out var runDirectory)
            ?? throw new InvalidOperationException("Snapshot de quarentena não encontrado ou inválido.");
        var held = manifest.Entries.Where(entry =>
            (entry.Status == "Quarantined" || entry.Status == "Pending") &&
            IsWithin(Path.Combine(runDirectory, "files"), entry.QuarantinePath) && File.Exists(entry.QuarantinePath)).ToArray();
        if (held.Length == 0) return StateInPlace;
        return held.Any(entry => File.Exists(entry.OriginalPath) || Directory.Exists(entry.OriginalPath)) ? StateBlocked : StateQuarantined;
    }

    private Manifest? LoadManifest(string snapshotId, out string runDirectory)
    {
        runDirectory = Path.Combine(_quarantineRoot, snapshotId ?? "");
        if (!Guid.TryParseExact(snapshotId, "N", out _)) return null;
        try
        {
            using var root = OpenQuarantineRoot();
            using var run = root?.TryOpenChild(snapshotId!);
            if (run is null) return null;
            runDirectory = run.FinalPath;
            var manifest = JsonSerializer.Deserialize<Manifest>(run.ReadAllBytes("manifest.json", 16 * 1024 * 1024), JsonOptions);
            return manifest is { SchemaVersion: 1, Entries: not null } && manifest.Id == snapshotId ? manifest : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private bool SnapshotDirectoryExists(string snapshotId)
    {
        using var root = OpenQuarantineRoot();
        return root is not null && root.List().Any(entry => string.Equals(entry.Name, snapshotId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A pasta da quarentena antiga, aberta por handle dentro da pasta dos perfis, sem nenhum redirecionamento no
    /// caminho (auditoria R1/R2). Nula quando não existe; lança quando passa por um redirecionamento.
    /// </summary>
    private NoFollowDirectory? OpenQuarantineRoot()
    {
        try { return NoFollowDirectory.OpenWithin(_folders.QuarantineContainer(), _quarantineRoot, create: false); }
        catch (FileNotFoundException) { return null; }
    }

    /// <summary>Uma execução de quarentena vira um único registro no diário (não um por arquivo).</summary>
    private void Journaled(string snapshotId, bool restoring, Action action)
    {
        var recorder = _recorder ?? ChangeRecorder.Ambient;
        RuntimeGuards.RequireWritable(recorder); // M1: modo de teste nunca grava; sem diário no app, recusa.
        if (recorder is null)
        {
            action();
            return;
        }
        var change = new PlannedChange("clean", "Limpeza · arquivos em quarentena",
            new ChangeTarget(ChangeKind.FileQuarantine, _quarantineRoot, snapshotId),
            ChangeValue.Of(StateInPlace, ChangeDataKinds.Quarantine));
        recorder.Run(new[] { change }, action, new QuarantineStateAccessor(), restoring);
    }

    public NexCleanScan Scan(DateTimeOffset now)
    {
        var candidates = new List<NexCleanCandidate>();
        var warnings = new List<string>();
        foreach (var root in ResolveRoots(warnings))
        {
            if (!Directory.Exists(root.Path)) continue;
            var rootPath = TrimEndingSeparator(Path.GetFullPath(root.Path));
            var pending = new Stack<string>();
            pending.Push(rootPath);
            int added = 0;

            while (pending.Count > 0 && added < MaximumFilesPerLocation)
            {
                var directoryPath = pending.Pop();
                if (IsWithin(_quarantineRoot, directoryPath)) continue;
                try
                {
                    var directory = new DirectoryInfo(directoryPath);
                    if (!directory.Exists || IsReparsePoint(directory.Attributes)) continue;

                    foreach (var entry in directory.EnumerateFileSystemInfos())
                    {
                        try
                        {
                            if (IsReparsePoint(entry.Attributes)) continue;
                            var entryPath = Path.GetFullPath(entry.FullName);
                            if (!IsWithin(rootPath, entryPath) || IsWithin(_quarantineRoot, entryPath)) continue;
                            if ((entry.Attributes & FileAttributes.Directory) != 0)
                            {
                                pending.Push(entryPath);
                                continue;
                            }

                            var file = new FileInfo(entryPath);
                            if (!file.Exists || now - file.LastWriteTimeUtc < MinimumFileAge) continue;
                            candidates.Add(new NexCleanCandidate(
                                CandidateId(root.Id, entryPath), root.Id, file.Name, entryPath, file.Length,
                                new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)));
                            added++;
                            if (added >= MaximumFilesPerLocation) break;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                        {
                            AddWarning(warnings, $"Item ignorado durante a leitura: {entry.Name} ({ex.Message})");
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    AddWarning(warnings, $"Pasta ignorada durante a leitura: {directoryPath} ({ex.Message})");
                }
            }
        }

        return new NexCleanScan(now, true, candidates, warnings);
    }

    public IReadOnlyList<NexCleanSnapshotSummary> ListSnapshots()
    {
        var root = OpenQuarantineRoot();
        if (root is null) return Array.Empty<NexCleanSnapshotSummary>();
        var summaries = new List<NexCleanSnapshotSummary>();
        using (root)
            foreach (var entry in root.List().Where(entry => entry.IsDirectory && !entry.IsReparsePoint && Guid.TryParseExact(entry.Name, "N", out _)))
            {
                try
                {
                    var manifest = LoadManifest(entry.Name, out var runDirectory);
                    if (manifest is null) continue;
                    var available = manifest.Entries.Where(item =>
                        (item.Status == "Quarantined" || item.Status == "Pending") &&
                        IsWithin(Path.Combine(runDirectory, "files"), item.QuarantinePath) &&
                        File.Exists(item.QuarantinePath) && !IsReparsePoint(File.GetAttributes(item.QuarantinePath))).ToArray();
                    summaries.Add(new NexCleanSnapshotSummary(manifest.Id, manifest.CreatedAtUtc, available.Length, available.Sum(item => item.Bytes)));
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException) { }
            }
        return summaries.OrderByDescending(summary => summary.CreatedAtUtc).ToArray();
    }

    /// <summary>Quanto tempo uma quarentena antiga (versões anteriores) fica antes de ser apagada (BUGS 22).</summary>
    public static readonly TimeSpan LegacySnapshotMaxAge = TimeSpan.FromDays(7);

    /// <summary>Onde a limpeza procura: só os temporários do usuário. Caches de shader ficam (AJUSTES I8: apagá-los faz cada jogo recompilar e engasgar).</summary>
    public static IReadOnlyList<string> LocationIds { get; } = new[] { "user-temp" };

    /// <summary>Nome antigo: hoje a limpeza APAGA os temporários (veja <see cref="DeleteTemporary"/>).</summary>
    public NexCleanRun Quarantine(
        NexCleanScan scan,
        IReadOnlyCollection<string> selectedIds,
        bool confirmed,
        bool dryRun,
        DateTimeOffset now) => DeleteTemporary(scan, selectedIds, confirmed, dryRun, now);

    /// <summary>
    /// Apaga os temporários escolhidos (auditoria I4: nada é movido, como administrador, entre pastas que o usuário
    /// controla). Cada arquivo é conferido de novo e apagado pelo próprio handle (<see cref="SafeFileDelete"/>). O diário
    /// recebe um registro NÃO RESTAURÁVEL com o resumo; se o diário recusar, nada é apagado.
    /// </summary>
    public NexCleanRun DeleteTemporary(
        NexCleanScan scan,
        IReadOnlyCollection<string> selectedIds,
        bool confirmed,
        bool dryRun,
        DateTimeOffset now,
        bool ownAccountOnly = false)
    {
        var selected = scan.Candidates.Where(candidate => selectedIds.Contains(candidate.Id, StringComparer.Ordinal))
            .GroupBy(candidate => candidate.Id, StringComparer.Ordinal).Select(group => group.First()).ToArray();
        if (selected.Length == 0)
            return new NexCleanRun(null, dryRun, Array.Empty<NexCleanActionResult>(), Array.Empty<string>());

        if (!confirmed && !dryRun)
            return new NexCleanRun(null, false, selected.Select(candidate => new NexCleanActionResult(
                candidate.Id, candidate.Name, NexCleanActionStatus.ConfirmationRequired,
                "Confirme a limpeza antes de apagar o arquivo.")).ToArray(), Array.Empty<string>());

        var current = Scan(now).Candidates.ToDictionary(candidate => candidate.Id, StringComparer.Ordinal);
        var planned = selected.Select(candidate => current.TryGetValue(candidate.Id, out var refreshed)
                ? new ManifestEntry(candidate.Id, refreshed.LocationId, refreshed.Name, refreshed.Path, "", refreshed.Bytes, "Pending")
                : new ManifestEntry(candidate.Id, candidate.LocationId, candidate.Name, candidate.Path, "", candidate.Bytes, "Skipped", "O arquivo mudou ou não está mais elegível."))
            .ToArray();

        if (!planned.Any(entry => entry.Status == "Pending"))
            return new NexCleanRun(null, dryRun, planned.Select(entry => new NexCleanActionResult(
                entry.CandidateId, entry.Name, NexCleanActionStatus.Skipped, entry.Error ?? "Ignorado.")).ToArray(), Array.Empty<string>());

        if (dryRun)
            return new NexCleanRun(null, true, planned.Select(entry => new NexCleanActionResult(
                entry.CandidateId, entry.Name,
                entry.Status == "Pending" ? NexCleanActionStatus.DryRun : NexCleanActionStatus.Skipped,
                entry.Status == "Pending" ? "Elegível para limpeza; nenhum arquivo foi apagado." : entry.Error!)).ToArray(), Array.Empty<string>());

        var id = Guid.NewGuid().ToString("N");
        var results = new List<NexCleanActionResult>();
        // Manutenção Programada sem administrador: só a Temp da PRÓPRIA conta (o único lugar que este motor limpa), com as
        // mesmas conferências por arquivo; não passa pelo diário (que exige administrador) e nunca roda no modo de teste.
        var recorder = ownAccountOnly ? null : _recorder ?? ChangeRecorder.Ambient;
        try
        {
            if (ownAccountOnly) RuntimeGuards.ThrowIfTestMode();
            else RuntimeGuards.RequireWritable(recorder);
            // Sem alvos restauráveis: o Run só confere que o diário aceita alterações (bloqueado = nada é apagado).
            if (recorder is null) DeleteAll();
            else recorder.Run(Array.Empty<PlannedChange>(), DeleteAll);
        }
        catch (InvalidOperationException ex) when (results.Count == 0)
        {
            return new NexCleanRun(id, false, planned.Select(entry => new NexCleanActionResult(
                entry.CandidateId, entry.Name, NexCleanActionStatus.Failed, ex.Message)).ToArray(), Array.Empty<string>());
        }

        var deleted = results.Where(result => result.Status == NexCleanActionStatus.Deleted).Select(result => result.CandidateId).ToHashSet(StringComparer.Ordinal);
        if (deleted.Count > 0 && recorder is not null)
        {
            var bytes = planned.Where(entry => deleted.Contains(entry.CandidateId)).Sum(entry => entry.Bytes);
            try
            {
                recorder.RecordNonRestorable("limpeza-temporarios-" + now.UtcDateTime.ToString("yyyyMMdd-HHmmss"), "Arquivos temporários apagados",
                    $"{deleted.Count} arquivo(s) temporário(s) apagados ({bytes / 1048576.0:0.0} MB); temporários não voltam.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Já apagados: o registro informativo é só para o relatório.
            }
        }

        var warnings = new List<string>();
        try { PurgeExpiredSnapshots(now, warnings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add("Quarentena antiga não pôde ser esvaziada: " + ex.Message); }
        return new NexCleanRun(id, false, results, warnings);

        void DeleteAll()
        {
            var roots = Roots();
            foreach (var entry in planned)
            {
                if (entry.Status != "Pending")
                {
                    results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Skipped, entry.Error ?? "Ignorado."));
                    continue;
                }
                try
                {
                    if (!IsCurrentEligible(entry, now) || !roots.TryGetValue(entry.LocationId, out var root))
                        throw new IOException("O arquivo mudou desde a leitura; nada foi feito nele.");
                    SafeFileDelete.DeleteWithin(root, entry.OriginalPath);
                    results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Deleted, "Temporário apagado."));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Failed, ex.Message));
                }
            }
        }
    }

    /// <summary>
    /// Quarentena de versões anteriores: "restaurar" agora APAGA a pasta do snapshot inteira (temporários antigos),
    /// nunca os move de volta para uma pasta do usuário como administrador (auditoria I4) e nunca regrava o
    /// manifesto (auditoria R2). Depois disso o snapshot fica "arquivos no lugar" e o diário dá o registro por resolvido.
    /// </summary>
    public NexCleanRun Restore(string snapshotId, bool confirmed, DateTimeOffset now)
    {
        if (!Guid.TryParseExact(snapshotId, "N", out _))
            return new NexCleanRun(null, false, Array.Empty<NexCleanActionResult>(), new[] { "ID de snapshot inválido." });
        var manifest = LoadManifest(snapshotId, out var runDirectory);
        if (manifest is null)
            return new NexCleanRun(snapshotId, false, Array.Empty<NexCleanActionResult>(), new[] { "Snapshot de quarentena não encontrado." });
        if (!confirmed)
            return new NexCleanRun(snapshotId, false, manifest.Entries.Select(entry => new NexCleanActionResult(
                entry.CandidateId, entry.Name, NexCleanActionStatus.ConfirmationRequired,
                "Confirme antes de esvaziar a quarentena antiga.")).ToArray(), Array.Empty<string>());

        var results = new List<NexCleanActionResult>();
        var warnings = new List<string>();
        Journaled(snapshotId, restoring: true, () => results.AddRange(PurgeSnapshot(manifest, runDirectory, warnings)));
        return new NexCleanRun(snapshotId, false, results, warnings);
    }

    /// <summary>
    /// Apaga as quarentenas antigas com mais de <see cref="LegacySnapshotMaxAge"/> (BUGS 22), cada uma INTEIRA e pelo
    /// handle (<see cref="NoFollowDirectory.DeleteTree"/>), sem regravar manifesto (R2). Devolve quantos snapshots saíram.
    /// </summary>
    public int PurgeExpiredSnapshots(DateTimeOffset now) => PurgeExpiredSnapshots(now, new List<string>());

    public int PurgeExpiredSnapshots(DateTimeOffset now, List<string> warnings)
    {
        var purged = 0;
        IReadOnlyList<NexCleanSnapshotSummary> snapshots;
        try { snapshots = ListSnapshots(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Raiz com redirecionamento (R1/R2): nada é apagado e o motivo vai para o relatório.
            AddWarning(warnings, "Quarentena antiga não esvaziada: " + ex.Message);
            return 0;
        }
        foreach (var summary in snapshots.Where(summary => now - summary.CreatedAtUtc >= LegacySnapshotMaxAge))
        {
            var manifest = LoadManifest(summary.SnapshotId, out var runDirectory);
            if (manifest is null) continue;
            var before = warnings.Count;
            PurgeSnapshot(manifest, runDirectory, warnings);
            if (warnings.Count == before) purged++;
        }
        return purged;
    }

    /// <summary>Apaga a pasta do snapshot inteira, sem regravar nada; o que não sair vira aviso (tenta de novo na próxima).</summary>
    private List<NexCleanActionResult> PurgeSnapshot(Manifest manifest, string runDirectory, List<string> warnings)
    {
        var files = Path.Combine(runDirectory, "files");
        var held = manifest.Entries.Where(entry => entry.Status is "Quarantined" or "Pending" &&
                                                   IsWithin(files, entry.QuarantinePath) && File.Exists(entry.QuarantinePath)).ToArray();
        var results = manifest.Entries.Except(held).Select(entry =>
            new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Skipped, "Nada guardado nesta entrada.")).ToList();
        const string Purged = "Temporário antigo da quarentena apagado (temporários não voltam).";
        try
        {
            using var root = OpenQuarantineRoot() ?? throw new IOException("A pasta da quarentena antiga não existe mais.");
            root.DeleteTree(manifest.Id);
            results.AddRange(held.Select(entry => new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Deleted, Purged)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddWarning(warnings, "Quarentena antiga " + manifest.Id + " não foi esvaziada: " + ex.Message);
            results.AddRange(held.Select(entry => File.Exists(entry.QuarantinePath)
                ? new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Failed, ex.Message)
                : new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Deleted, Purged)));
        }
        return results;
    }

    private Dictionary<string, string> Roots() =>
        ResolveRoots(new List<string>()).ToDictionary(root => root.Id, root => TrimEndingSeparator(Path.GetFullPath(root.Path)), StringComparer.Ordinal);

    private bool IsCurrentEligible(ManifestEntry entry, DateTimeOffset now)
    {
        var roots = Roots();
        if (!roots.TryGetValue(entry.LocationId, out var root) || !IsWithin(root, entry.OriginalPath) || IsWithin(_quarantineRoot, entry.OriginalPath)) return false;
        var attributes = File.GetAttributes(entry.OriginalPath);
        var info = new FileInfo(entry.OriginalPath);
        return info.Exists && !IsReparsePoint(attributes) && !HasReparseAncestor(root, entry.OriginalPath) &&
               now - info.LastWriteTimeUtc >= MinimumFileAge;
    }

    /// <summary>
    /// A pasta de temporários (auditoria R1): <c>LocalAppData\Temp</c> pela pasta conhecida, aberta nível por nível
    /// pelo handle a partir do perfil, SEM nenhum redirecionamento no caminho, e usada pelo caminho REAL (nome longo,
    /// GetFinalPathNameByHandle; um 8.3 vale o mesmo, R12). Fora do perfil ou com redirecionamento: nada é limpo e o
    /// motivo vira aviso.
    /// </summary>
    private IEnumerable<CleanRoot> ResolveRoots(List<string> warnings)
    {
        var roots = new List<CleanRoot>();
        try
        {
            using var temp = NoFollowDirectory.OpenWithin(_folders.Profile(), _folders.Temp(), create: false);
            roots.Add(new CleanRoot("user-temp", TrimEndingSeparator(temp.FinalPath)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AddWarning(warnings, "Temporários não limpos: " + ex.Message);
        }
        return roots;
    }

    private static string CandidateId(string locationId, string path)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(locationId + "\n" + Path.GetFullPath(path).ToUpperInvariant()));
        return Convert.ToHexString(bytes.AsSpan(0, 12));
    }

    private static bool IsWithin(string root, string path)
    {
        var fullRoot = TrimEndingSeparator(Path.GetFullPath(root));
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
               fullPath.StartsWith(fullRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasReparseAncestor(string root, string path)
    {
        var fullRoot = TrimEndingSeparator(Path.GetFullPath(root));
        var current = Path.GetFullPath(path);
        if (!IsWithin(fullRoot, current)) return true;
        current = Path.GetDirectoryName(current)!;
        while (current.Length > 0 && !current.Equals(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(current) && IsReparsePoint(File.GetAttributes(current))) return true;
            current = Path.GetDirectoryName(current)!;
        }
        return !current.Equals(fullRoot, StringComparison.OrdinalIgnoreCase) ||
               (Directory.Exists(fullRoot) && IsReparsePoint(File.GetAttributes(fullRoot)));
    }

    private static string TrimEndingSeparator(string path) => Path.TrimEndingDirectorySeparator(path);
    private static bool IsReparsePoint(FileAttributes attributes) => (attributes & FileAttributes.ReparsePoint) != 0;
    private static void AddWarning(List<string> warnings, string warning)
    {
        if (warnings.Count < 50) warnings.Add(warning);
    }
}
