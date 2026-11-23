using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResetExplode;

/// <summary>Valor original de um alvo. <see cref="Original"/> nulo significa que a leitura falhou e será refeita.</summary>
public sealed record BaselineEntry(string ActionId, string Title, ChangeTarget Target, ChangeValue? Original, string? ReadFailure = null);

/// <summary>Leitura global da primeira execução: o original de tudo que o app sabe alterar e a ficha do PC.</summary>
public sealed record MachineBaseline(
    int SchemaVersion,
    DateTimeOffset CapturedAtUtc,
    IReadOnlyDictionary<string, string> Machine,
    IReadOnlyList<BaselineEntry> Entries);

public sealed record MachineBaselineCapture(MachineBaseline Baseline, bool Created, int AddedTargets);

/// <summary>
/// Guarda a leitura global uma única vez. Execuções seguintes nunca sobrescrevem um original já guardado;
/// só acrescentam alvos novos (ajuste adicionado depois) ou refazem leituras que tinham falhado.
/// </summary>
public sealed class MachineBaselineStore
{
    public const int SchemaVersion = 1;
    public const string FileName = "leitura-inicial.json";
    public const string BackupFileName = "leitura-inicial.copia.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _directory;

    private readonly SecureEnvelope? _envelope;

    /// <param name="envelope">Proteção do aplicativo (mesma do diário); sem ela, JSON simples (testes).</param>
    public MachineBaselineStore(string directory, SecureEnvelope? envelope = null)
    {
        _directory = Path.GetFullPath(directory);
        _envelope = envelope;
    }

    public const string SealPurpose = "leitura-inicial";
    public bool IsProtected => _envelope is not null;

    public string MainPath => Path.Combine(_directory, IsProtected ? "leitura-inicial.bhse" : FileName);
    public string BackupPath => Path.Combine(_directory, IsProtected ? "leitura-inicial.copia.bhse" : BackupFileName);

    /// <summary>Nulo quando ainda não existe. Lança <see cref="InvalidDataException"/> quando existe e não pode ser lida.</summary>
    public MachineBaseline? Load()
    {
        var mainExists = File.Exists(MainPath);
        var backupExists = File.Exists(BackupPath);
        if (!mainExists && !backupExists) return null;
        if (mainExists && TryRead(MainPath) is { } main) return main;
        if (backupExists && TryRead(BackupPath) is { } backup) return backup;
        throw new InvalidDataException("A leitura inicial da máquina não pôde ser lida; os arquivos foram preservados.");
    }

    public MachineBaselineCapture CaptureIfMissing(
        IEnumerable<PlannedChange> targets,
        ISystemStateAccessor reader,
        Func<IReadOnlyDictionary<string, string>> machineSummary,
        DateTimeOffset now,
        string? userSid = null,
        ChangeJournalSnapshot? journal = null)
    {
        var existing = Load();
        var entries = existing?.Entries.ToList() ?? new List<BaselineEntry>();
        var indexByTarget = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < entries.Count; index++) indexByTarget[entries[index].Target.Key] = index;
        var journaled = (journal?.Entries ?? Array.Empty<ChangeEntry>())
            .GroupBy(entry => entry.Target.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Before, StringComparer.Ordinal);

        var added = 0;
        foreach (var change in targets)
        {
            var resolved = change.Target.ForUser(userSid);
            var known = indexByTarget.TryGetValue(resolved.Key, out var position);
            if (known && entries[position].Original is not null) continue;

            var captured = Capture(change, resolved, reader, journaled);
            if (known)
            {
                if (captured.Original is null) continue;
                entries[position] = captured;
            }
            else
            {
                indexByTarget[resolved.Key] = entries.Count;
                entries.Add(captured);
            }
            added++;
        }

        if (existing is not null && added == 0) return new MachineBaselineCapture(existing, false, 0);

        var baseline = existing is null
            ? new MachineBaseline(SchemaVersion, now, new Dictionary<string, string>(machineSummary()), entries)
            : existing with { Entries = entries };
        var json = JsonSerializer.Serialize(baseline, JsonOptions);
        DurableFile.WriteAllBytes(MainPath, Encode(json));
        DurableFile.WriteAllBytes(BackupPath, Encode(json));
        return new MachineBaselineCapture(baseline, existing is null, added);
    }

    private static BaselineEntry Capture(
        PlannedChange change,
        ChangeTarget resolved,
        ISystemStateAccessor reader,
        IReadOnlyDictionary<string, ChangeValue> journaled)
    {
        // O diário e o backup antigo já guardam o original de um alvo que o app alterou;
        // ler o valor atual só é correto para o que ainda não foi tocado.
        if (journaled.TryGetValue(resolved.Key, out var before))
            return new BaselineEntry(change.ActionId, change.Title, resolved, before);
        if (change.KnownBefore is not null)
            return new BaselineEntry(change.ActionId, change.Title, resolved, change.KnownBefore);
        try
        {
            return new BaselineEntry(change.ActionId, change.Title, resolved, reader.Read(change.Target));
        }
        catch (Exception ex)
        {
            return new BaselineEntry(change.ActionId, change.Title, resolved, null, ex.Message);
        }
    }

    private byte[] Encode(string json) => _envelope is null ? System.Text.Encoding.UTF8.GetBytes(json) : _envelope.Seal(SealPurpose, json);

    private MachineBaseline? TryRead(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            // Com proteção, só arquivo selado; sem proteção, só JSON. Qualquer mistura é recusada.
            if ((_envelope is null) == SecureEnvelope.LooksSealed(bytes)) return null;
            var text = _envelope is null ? System.Text.Encoding.UTF8.GetString(bytes) : _envelope.Open(SealPurpose, bytes);
            var baseline = JsonSerializer.Deserialize<MachineBaseline>(text, JsonOptions);
            return baseline is { SchemaVersion: SchemaVersion, Entries: not null, Machine: not null } &&
                   baseline.Entries.All(entry => entry?.Target is not null)
                ? baseline
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or UntrustedDataException)
        {
            return null;
        }
    }
}
