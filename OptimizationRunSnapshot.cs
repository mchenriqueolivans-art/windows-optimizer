using System.IO;
using System.Text.Json;

namespace ResetExplode;

public enum OptimizationSnapshotRunStatus
{
    Prepared,
    Running,
    Completed,
    RolledBack,
    Failed,
    RollbackFailed,
}

public enum OptimizationSnapshotActionStatus
{
    Pending,
    Running,
    Applied,
    Verified,
    Failed,
    RollingBack,
    RolledBack,
    RollbackFailed,
}

public sealed record OptimizationRunSnapshotAction(
    string Id,
    string SourceId,
    string StateBefore,
    OptimizationSnapshotActionStatus Status,
    string? Error = null);

public sealed record OptimizationRunSnapshot(
    int SchemaVersion,
    string Id,
    DateTimeOffset CreatedAtUtc,
    OptimizationSnapshotRunStatus Status,
    IReadOnlyList<OptimizationRunSnapshotAction> Actions,
    string? Failure = null)
{
    public const int CurrentSchemaVersion = 1;
}

/// <summary>Stores an immutable run identity and atomically updates its recovery journal.</summary>
public sealed class OptimizationRunSnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _directory;

    public OptimizationRunSnapshotStore(string directory) => _directory = Path.GetFullPath(directory);

    public OptimizationRunSnapshot Create(IReadOnlyList<OptimizationRunSnapshotAction> actions)
    {
        if (actions.Count == 0) throw new ArgumentException("O snapshot precisa conter ao menos uma ação.", nameof(actions));
        if (actions.Select(action => action.Id).Distinct(StringComparer.Ordinal).Count() != actions.Count)
            throw new ArgumentException("O snapshot não aceita IDs de ação duplicados.", nameof(actions));

        var snapshot = new OptimizationRunSnapshot(
            OptimizationRunSnapshot.CurrentSchemaVersion,
            Guid.NewGuid().ToString("N"),
            DateTimeOffset.UtcNow,
            OptimizationSnapshotRunStatus.Prepared,
            actions.ToArray());
        Write(snapshot, overwrite: false);
        return snapshot;
    }

    public void Save(OptimizationRunSnapshot snapshot)
    {
        if (snapshot.SchemaVersion != OptimizationRunSnapshot.CurrentSchemaVersion)
            throw new InvalidOperationException("Versão de snapshot não reconhecida.");
        if (!Guid.TryParseExact(snapshot.Id, "N", out _))
            throw new InvalidOperationException("Identificador de snapshot inválido.");
        Write(snapshot, overwrite: true);
    }

    public OptimizationRunSnapshot? Load(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return null;
        var path = Path.Combine(_directory, id + ".json");
        if (!File.Exists(path)) return null;
        var snapshot = JsonSerializer.Deserialize<OptimizationRunSnapshot>(File.ReadAllText(path), JsonOptions);
        return snapshot?.SchemaVersion == OptimizationRunSnapshot.CurrentSchemaVersion && snapshot.Id == id
            ? snapshot
            : null;
    }

    public OptimizationRunSnapshot? Latest()
    {
        if (!Directory.Exists(_directory)) return null;
        return Directory.EnumerateFiles(_directory, "*.json")
            .Select(path =>
            {
                try { return JsonSerializer.Deserialize<OptimizationRunSnapshot>(File.ReadAllText(path), JsonOptions); }
                catch { return null; }
            })
            .Where(snapshot => snapshot?.SchemaVersion == OptimizationRunSnapshot.CurrentSchemaVersion)
            .OrderByDescending(snapshot => snapshot!.CreatedAtUtc)
            .FirstOrDefault();
    }

    private void Write(OptimizationRunSnapshot snapshot, bool overwrite)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, snapshot.Id + ".json");
        if (!overwrite && File.Exists(path)) throw new IOException("O identificador de snapshot já existe.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot, JsonOptions));
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
