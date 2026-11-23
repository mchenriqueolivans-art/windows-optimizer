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
/// Read-only scans of allowlisted user cache folders and reversible moves to a local quarantine.
/// No file is permanently deleted by this engine.
/// </summary>
public sealed class NexCleanQuarantineEngine
{
    private const int MaximumFilesPerLocation = 500;
    private static readonly TimeSpan MinimumFileAge = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _quarantineRoot;
    private readonly ChangeRecorder? _recorder;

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
    public NexCleanQuarantineEngine(string quarantineDirectory, ChangeRecorder? recorder)
    {
        _quarantineRoot = Path.GetFullPath(quarantineDirectory);
        _recorder = recorder;
    }

    public string QuarantineRoot => _quarantineRoot;

    /// <summary>
    /// Estado atual de uma execução, para o diário: <see cref="StateInPlace"/>, <see cref="StateQuarantined"/> ou
    /// <see cref="StateBlocked"/>. Lança quando o snapshot não existe ou não pode ser lido.
    /// </summary>
    public string SnapshotState(string snapshotId)
    {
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
        var manifestPath = Path.Combine(runDirectory, "manifest.json");
        if (!IsWithin(_quarantineRoot, manifestPath) || !File.Exists(manifestPath) ||
            HasReparseAncestor(_quarantineRoot, manifestPath) || IsReparsePoint(File.GetAttributes(manifestPath))) return null;
        try
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), JsonOptions);
            return manifest is { SchemaVersion: 1, Entries: not null } && manifest.Id == snapshotId ? manifest : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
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
        if (!Directory.Exists(_quarantineRoot)) return Array.Empty<NexCleanSnapshotSummary>();
        var summaries = new List<NexCleanSnapshotSummary>();
        if (Directory.Exists(_quarantineRoot) && IsReparsePoint(File.GetAttributes(_quarantineRoot))) return Array.Empty<NexCleanSnapshotSummary>();
        foreach (var runDirectory in Directory.EnumerateDirectories(_quarantineRoot))
        {
            try
            {
                if (IsReparsePoint(File.GetAttributes(runDirectory))) continue;
                var manifestPath = Path.Combine(runDirectory, "manifest.json");
                if (!File.Exists(manifestPath) || IsReparsePoint(File.GetAttributes(manifestPath))) continue;
                var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), JsonOptions);
                if (manifest is null || manifest.SchemaVersion != 1 || !Guid.TryParseExact(manifest.Id, "N", out _)) continue;
                if (!IsWithin(_quarantineRoot, manifestPath) || !Path.GetFileName(runDirectory).Equals(manifest.Id, StringComparison.OrdinalIgnoreCase)) continue;
                var available = manifest.Entries.Where(entry =>
                    (entry.Status == "Quarantined" || entry.Status == "Pending") &&
                    IsWithin(Path.Combine(runDirectory, "files"), entry.QuarantinePath) &&
                    File.Exists(entry.QuarantinePath) && !IsReparsePoint(File.GetAttributes(entry.QuarantinePath))).ToArray();
                summaries.Add(new NexCleanSnapshotSummary(manifest.Id, manifest.CreatedAtUtc, available.Length,
                    available.Sum(entry => entry.Bytes)));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException) { }
        }
        return summaries.OrderByDescending(summary => summary.CreatedAtUtc).ToArray();
    }

    public NexCleanRun Quarantine(
        NexCleanScan scan,
        IReadOnlyCollection<string> selectedIds,
        bool confirmed,
        bool dryRun,
        DateTimeOffset now)
    {
        var selected = scan.Candidates.Where(candidate => selectedIds.Contains(candidate.Id, StringComparer.Ordinal))
            .GroupBy(candidate => candidate.Id, StringComparer.Ordinal).Select(group => group.First()).ToArray();
        if (selected.Length == 0)
            return new NexCleanRun(null, dryRun, Array.Empty<NexCleanActionResult>(), Array.Empty<string>());

        if (!confirmed && !dryRun)
            return new NexCleanRun(null, false, selected.Select(candidate => new NexCleanActionResult(
                candidate.Id, candidate.Name, NexCleanActionStatus.ConfirmationRequired,
                "Confirme a quarentena antes de mover o arquivo.")).ToArray(), Array.Empty<string>());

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
                entry.Status == "Pending" ? "Elegível para quarentena; nenhum arquivo foi movido." : entry.Error!)).ToArray(), Array.Empty<string>());

        var id = Guid.NewGuid().ToString("N");
        var runDirectory = Path.Combine(_quarantineRoot, id);
        var manifestPath = Path.Combine(runDirectory, "manifest.json");
        var entries = new List<ManifestEntry>();
        var manifest = new Manifest(1, id, now, entries);
        try
        {
            Directory.CreateDirectory(runDirectory);
            foreach (var entry in planned)
            {
                if (entry.Status != "Pending") { entries.Add(entry); continue; }
                string target = Path.Combine(runDirectory, "files", CandidateId(entry.LocationId, entry.OriginalPath) + ".bin");
                if (!IsWithin(runDirectory, target)) throw new InvalidOperationException("Destino de quarentena fora do snapshot.");
                entries.Add(entry with { QuarantinePath = target });
            }
            manifest = manifest with { Entries = entries.ToArray() };
            SaveManifest(manifestPath, manifest);
        }
        catch (Exception ex)
        {
            return new NexCleanRun(id, false, planned.Select(entry => new NexCleanActionResult(
                entry.CandidateId, entry.Name, NexCleanActionStatus.Failed,
                "Não foi possível persistir o snapshot antes da quarentena: " + ex.Message)).ToArray(), Array.Empty<string>());
        }

        var results = new List<NexCleanActionResult>();
        var updatedEntries = entries.ToArray();
        try { Journaled(id, restoring: false, MoveAll); }
        catch (InvalidOperationException ex) when (results.Count == 0)
        {
            // O diário recusou o registro do estado anterior: nenhum arquivo foi movido.
            return new NexCleanRun(id, false, planned.Select(entry => new NexCleanActionResult(
                entry.CandidateId, entry.Name, NexCleanActionStatus.Failed, ex.Message)).ToArray(), Array.Empty<string>());
        }
        return new NexCleanRun(id, false, results, Array.Empty<string>());

        void MoveAll()
        {
        for (int index = 0; index < updatedEntries.Length; index++)
        {
            var entry = updatedEntries[index];
            if (entry.Status != "Pending")
            {
                results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Skipped, entry.Error ?? "Ignorado."));
                continue;
            }

            try
            {
                if (!IsCurrentEligible(entry, now)) throw new IOException("O arquivo mudou desde a leitura; nenhuma alteração foi feita nele.");
                Directory.CreateDirectory(Path.GetDirectoryName(entry.QuarantinePath)!);
                if (HasReparseAncestor(runDirectory, entry.QuarantinePath)) throw new IOException("Destino da quarentena contém um redirecionamento não permitido.");
                File.Move(entry.OriginalPath, entry.QuarantinePath);
                updatedEntries[index] = entry with { Status = "Quarantined" };
                SaveManifest(manifestPath, manifest with { Entries = updatedEntries });
                results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Quarantined,
                    "Movido para quarentena e registrado para restauração."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                updatedEntries[index] = entry with { Status = "Failed", Error = ex.Message };
                try { SaveManifest(manifestPath, manifest with { Entries = updatedEntries }); } catch { }
                results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Failed, ex.Message));
            }
        }
        }
    }

    public NexCleanRun Restore(string snapshotId, bool confirmed, DateTimeOffset now)
    {
        if (!Guid.TryParseExact(snapshotId, "N", out _))
            return new NexCleanRun(null, false, Array.Empty<NexCleanActionResult>(), new[] { "ID de snapshot inválido." });

        var runDirectory = Path.Combine(_quarantineRoot, snapshotId);
        var manifestPath = Path.Combine(runDirectory, "manifest.json");
        if (!IsWithin(_quarantineRoot, manifestPath) || !File.Exists(manifestPath) ||
            HasReparseAncestor(_quarantineRoot, manifestPath) || IsReparsePoint(File.GetAttributes(manifestPath)))
            return new NexCleanRun(snapshotId, false, Array.Empty<NexCleanActionResult>(), new[] { "Snapshot de quarentena não encontrado." });

        Manifest manifest;
        try { manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), JsonOptions)!; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new NexCleanRun(snapshotId, false, Array.Empty<NexCleanActionResult>(), new[] { "Snapshot de quarentena inválido: " + ex.Message });
        }
        if (manifest is null || manifest.SchemaVersion != 1 || manifest.Id != snapshotId)
            return new NexCleanRun(snapshotId, false, Array.Empty<NexCleanActionResult>(), new[] { "Versão ou identidade do snapshot não reconhecida." });
        if (!confirmed)
            return new NexCleanRun(snapshotId, false, manifest.Entries.Select(entry => new NexCleanActionResult(
                entry.CandidateId, entry.Name, NexCleanActionStatus.ConfirmationRequired,
                "Confirme a restauração antes de devolver os arquivos.")).ToArray(), Array.Empty<string>());

        var roots = ResolveRoots(new List<string>()).ToDictionary(root => root.Id, root => TrimEndingSeparator(Path.GetFullPath(root.Path)), StringComparer.Ordinal);
        var updatedEntries = manifest.Entries.ToArray();
        var results = new List<NexCleanActionResult>();
        Journaled(snapshotId, restoring: true, ReturnAll);
        return new NexCleanRun(snapshotId, false, results, Array.Empty<string>());

        void ReturnAll()
        {
        for (int index = 0; index < updatedEntries.Length; index++)
        {
            var entry = updatedEntries[index];
            if (entry.Status != "Quarantined" && !(entry.Status == "Pending" && File.Exists(entry.QuarantinePath)))
            {
                results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Skipped,
                    entry.Status == "Restored" ? "Já restaurado." : "Não há arquivo nesta entrada para restaurar."));
                continue;
            }

            try
            {
                if (!roots.TryGetValue(entry.LocationId, out var root) || !IsWithin(root, entry.OriginalPath) ||
                    !IsWithin(Path.Combine(runDirectory, "files"), entry.QuarantinePath))
                    throw new InvalidOperationException("Origem ou destino fora dos caminhos permitidos.");
                if (HasReparseAncestor(root, entry.OriginalPath) || HasReparseAncestor(Path.Combine(runDirectory, "files"), entry.QuarantinePath))
                    throw new IOException("Origem ou destino contém um redirecionamento não permitido.");
                if (!File.Exists(entry.QuarantinePath) || IsReparsePoint(File.GetAttributes(entry.QuarantinePath)))
                    throw new IOException("Arquivo da quarentena ausente ou inválido.");
                if (File.Exists(entry.OriginalPath) || Directory.Exists(entry.OriginalPath))
                    throw new IOException("O caminho original já está ocupado; nada foi sobrescrito.");
                Directory.CreateDirectory(Path.GetDirectoryName(entry.OriginalPath)!);
                if (HasReparseAncestor(root, entry.OriginalPath)) throw new IOException("O destino original foi redirecionado durante a restauração.");
                File.Move(entry.QuarantinePath, entry.OriginalPath);
                updatedEntries[index] = entry with { Status = "Restored", Error = null };
                SaveManifest(manifestPath, manifest with { Entries = updatedEntries });
                results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Restored,
                    "Arquivo devolvido ao caminho original."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                updatedEntries[index] = entry with { Error = ex.Message };
                try { SaveManifest(manifestPath, manifest with { Entries = updatedEntries }); } catch { }
                results.Add(new NexCleanActionResult(entry.CandidateId, entry.Name, NexCleanActionStatus.Failed, ex.Message));
            }
        }
        }
    }

    private bool IsCurrentEligible(ManifestEntry entry, DateTimeOffset now)
    {
        var roots = ResolveRoots(new List<string>()).ToDictionary(root => root.Id, root => TrimEndingSeparator(Path.GetFullPath(root.Path)), StringComparer.Ordinal);
        if (!roots.TryGetValue(entry.LocationId, out var root) || !IsWithin(root, entry.OriginalPath) || IsWithin(_quarantineRoot, entry.OriginalPath)) return false;
        var attributes = File.GetAttributes(entry.OriginalPath);
        var info = new FileInfo(entry.OriginalPath);
        return info.Exists && !IsReparsePoint(attributes) && !HasReparseAncestor(root, entry.OriginalPath) &&
               now - info.LastWriteTimeUtc >= MinimumFileAge;
    }

    private IEnumerable<CleanRoot> ResolveRoots(List<string> warnings)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<CleanRoot>();
        var temp = Environment.GetEnvironmentVariable("TEMP");
        if (!string.IsNullOrWhiteSpace(temp))
        {
            var fullTemp = TrimEndingSeparator(Path.GetFullPath(temp));
            if (!string.IsNullOrWhiteSpace(profile) && IsWithin(Path.GetFullPath(profile), fullTemp))
                roots.Add(new CleanRoot("user-temp", fullTemp));
            else AddWarning(warnings, "TEMP ignorado porque não está dentro do perfil do usuário.");
        }
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            roots.Add(new CleanRoot("directx-cache", Path.Combine(localAppData, "D3DSCache")));
            roots.Add(new CleanRoot("nvidia-dx-cache", Path.Combine(localAppData, "NVIDIA", "DXCache")));
            roots.Add(new CleanRoot("nvidia-gl-cache", Path.Combine(localAppData, "NVIDIA", "GLCache")));
        }
        return roots.GroupBy(root => root.Id, StringComparer.Ordinal).Select(group => group.First());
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

    private static void SaveManifest(string path, Manifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(manifest, JsonOptions));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
