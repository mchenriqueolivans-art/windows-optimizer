using System.IO;
using System.Text;

namespace ResetExplode;

public enum RestoreOutcome
{
    Restored,
    /// <summary>O valor atual já era o original; nada foi escrito.</summary>
    AlreadyOriginal,
    /// <summary>Mudou fora do aplicativo depois da alteração; fica como a pessoa deixou.</summary>
    Kept,
    Failed,
    /// <summary>Exceção declarada: registro informativo, sem volta por natureza.</summary>
    NotRestorable,
    /// <summary>Fora da lista permitida: nada foi gravado; o registro fica no diário para inspeção.</summary>
    Rejected,
}

/// <summary>Decide se o restaurador pode gravar um valor num alvo. Nulo = pode; senão, o motivo da recusa.</summary>
public interface IRestoreTargetPolicy
{
    string? Reject(ChangeTarget target, ChangeValue value);
}

public sealed record RestoreItem(ChangeEntry Entry, RestoreOutcome Outcome, string Detail, ChangeValue? Current = null);

public sealed record RestoreResult(
    DateTimeOffset RanAtUtc,
    string Reason,
    IReadOnlyList<RestoreItem> Items,
    bool JournalRecoveredFromBackup,
    string? JournalFailure,
    string? ArchivePath,
    string? JournalNote = null)
{
    private static readonly string[] Months = { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" };

    public IReadOnlyList<RestoreItem> Restored => Items.Where(item => item.Outcome is RestoreOutcome.Restored or RestoreOutcome.AlreadyOriginal).ToArray();
    public IReadOnlyList<RestoreItem> Kept => Items.Where(item => item.Outcome == RestoreOutcome.Kept).ToArray();
    public IReadOnlyList<RestoreItem> Failed => Items.Where(item => item.Outcome == RestoreOutcome.Failed).ToArray();
    public IReadOnlyList<RestoreItem> NotRestorable => Items.Where(item => item.Outcome == RestoreOutcome.NotRestorable).ToArray();
    public IReadOnlyList<RestoreItem> Rejected => Items.Where(item => item.Outcome == RestoreOutcome.Rejected).ToArray();

    /// <summary>Verdadeiro quando nada ficou por restaurar: sem falhas, sem recusas e com o diário lido e atualizado.</summary>
    public bool Succeeded => JournalFailure is null && Failed.Count == 0 && Rejected.Count == 0;

    /// <summary>Relatório em texto simples: o que voltou, o que foi mantido e o que não pôde voltar.</summary>
    public string ToReport()
    {
        var utc = RanAtUtc.UtcDateTime;
        var text = new StringBuilder();
        text.AppendLine("BLACK HOLE — RELATÓRIO DE RESTAURAÇÃO");
        text.AppendLine($"Data: {utc.Day} {Months[utc.Month - 1]} {utc.Year} {utc:HH:mm} (UTC)");
        text.AppendLine("Motivo: " + Reason);
        text.AppendLine("Resultado: " + Verdict());
        if (JournalRecoveredFromBackup)
            text.AppendLine("Atenção: o diário principal estava ilegível; foi usada a cópia de recuperação." + (JournalNote is null ? "" : " " + JournalNote));
        if (JournalFailure is not null) text.AppendLine("Diário: " + JournalFailure);
        if (ArchivePath is not null) text.AppendLine("Diário arquivado em: " + ArchivePath);

        text.AppendLine();
        text.AppendLine($"RESTAURADOS ({Restored.Count})");
        foreach (var item in Restored)
            text.AppendLine(item.Outcome == RestoreOutcome.AlreadyOriginal
                ? $"- {Label(item)}: já estava no valor original {item.Entry.Before.Describe()}"
                : $"- {Label(item)}: voltou de {item.Current?.Describe() ?? "valor aplicado"} para {item.Entry.Before.Describe()}");

        text.AppendLine();
        text.AppendLine($"MANTIDOS — ALTERADOS FORA DO APLICATIVO ({Kept.Count})");
        foreach (var item in Kept)
            text.AppendLine($"- {Label(item)}: valor atual {item.Current?.Describe() ?? "desconhecido"}; o aplicativo tinha colocado " +
                            $"{item.Entry.Applied?.Describe() ?? "um valor não confirmado"}; o original era {item.Entry.Before.Describe()}. Nada foi alterado.");

        text.AppendLine();
        text.AppendLine($"FALHARAM ({Failed.Count})");
        foreach (var item in Failed) text.AppendLine($"- {Label(item)}: {item.Detail}");

        if (Rejected.Count > 0)
        {
            text.AppendLine();
            text.AppendLine($"RECUSADOS — FORA DA LISTA PERMITIDA ({Rejected.Count})");
            foreach (var item in Rejected) text.AppendLine($"- {Label(item)}: {item.Detail} Nada foi gravado; o registro ficou guardado para inspeção.");
        }

        if (NotRestorable.Count > 0)
        {
            text.AppendLine();
            text.AppendLine($"NÃO RESTAURÁVEIS — EXCEÇÕES DECLARADAS ({NotRestorable.Count})");
            foreach (var item in NotRestorable) text.AppendLine($"- {item.Entry.Title}: {item.Detail}");
        }
        return text.ToString();
    }

    private string Verdict() =>
        JournalFailure is not null && Items.Count == 0 ? "não foi possível ler o diário; nada foi alterado"
        : Items.Count == 0 ? "nenhuma alteração registrada; nada a restaurar"
        : Failed.Count > 0 ? $"restauração incompleta — {Failed.Count} item(ns) não puderam voltar e serão tentados de novo"
        : Rejected.Count > 0 ? $"restauração incompleta — {Rejected.Count} registro(s) recusado(s) pela lista permitida"
        : JournalFailure is not null ? "valores restaurados, mas o diário não pôde ser atualizado"
        : "restauração completa";

    private static string Label(RestoreItem item) => $"{item.Entry.Title} — {item.Entry.Target.Describe()}";
}

/// <summary>
/// Desfaz o que o diário registra, do mais novo para o mais antigo. Só volta o que ainda está com o valor
/// que o aplicativo colocou; o que mudou depois fica como está. Cada item é conferido por releitura, uma
/// falha não interrompe os demais, e rodar de novo (depois de falha ou interrupção) converge.
/// </summary>
public sealed class RestoreEngine
{
    private readonly ChangeJournal _journal;
    private readonly ISystemStateAccessor _accessor;
    private readonly Func<DateTimeOffset> _clock;
    private readonly IRestoreTargetPolicy _policy;

    /// <param name="policy">
    /// Lista do que pode ser gravado. Obrigatória: no aplicativo é <see cref="RestoreAllowList.ForApp"/>.
    /// </param>
    public RestoreEngine(ChangeJournal journal, ISystemStateAccessor accessor, Func<DateTimeOffset>? clock, IRestoreTargetPolicy policy)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public RestoreResult Run(string reason) => Run(reason, scope: null);

    /// <param name="scope">
    /// Nulo = tudo (e o diário é arquivado quando tudo voltou). Com filtro, só os registros cujo alvo passa nele
    /// (ex.: <see cref="WindowsUpdateRestoreScope.Matches"/> para "Religar"): os que voltaram saem do diário, os
    /// que falharam ou foram mantidos ficam, e os de fora do filtro não são tocados. O diário nunca é arquivado.
    /// </param>
    public RestoreResult Run(string reason, Func<ChangeTarget, bool>? scope)
    {
        var now = _clock();
        ChangeJournalSnapshot snapshot;
        try { snapshot = _journal.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RestoreResult(now, reason, Array.Empty<RestoreItem>(), false, ex.Message, null);
        }

        // Os estados só são gravados no fim: se o processo morrer no meio, o diário continua íntegro
        // e a próxima execução decide de novo pelo valor real de cada alvo.
        var items = snapshot.NewestFirst.Where(entry => scope is null || scope(entry.Target)).Select(RestoreOne).ToArray();
        if (items.Length == 0)
            return new RestoreResult(now, reason, items, snapshot.RecoveredFromBackup, null, null, snapshot.RecoveryNote);

        string? journalFailure = null;
        string? archivePath = null;
        try
        {
            var processed = items.ToDictionary(item => item.Entry.Target.Key, item => item.Entry, StringComparer.Ordinal);
            var allSettled = true;
            _journal.Update(entries => entries.Select(entry =>
            {
                // Um registro refeito por outro processo durante a restauração fica como está.
                if (processed.TryGetValue(entry.Target.Key, out var updated) && updated.Sequence == entry.Sequence) return updated;
                if (scope is null || scope(entry.Target)) allSettled = false;
                return entry;
            })
            // Restauração parcial: o que voltou ao original deixa de ser alteração do app.
            .Where(entry => scope is null || !(entry.Status == ChangeStatus.Restored &&
                                               processed.TryGetValue(entry.Target.Key, out var mine) && ReferenceEquals(entry, mine)))
            .ToArray());
            if (scope is null && allSettled && items.All(item => item.Outcome is not (RestoreOutcome.Failed or RestoreOutcome.Rejected)))
                archivePath = _journal.Archive(now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            journalFailure = "Os valores foram tratados, mas o diário não pôde ser atualizado: " + ex.Message;
        }

        return new RestoreResult(now, reason, items, snapshot.RecoveredFromBackup, journalFailure, archivePath, snapshot.RecoveryNote);
    }

    private RestoreItem RestoreOne(ChangeEntry entry)
    {
        if (entry.Target.Kind == ChangeKind.NonRestorable)
            return new RestoreItem(entry, RestoreOutcome.NotRestorable,
                entry.Applied is { Exists: true, Data.Length: > 0 } applied ? applied.Data : "Sem volta por natureza.");

        // Mesmo com o diário autenticado, só se grava o que o próprio aplicativo produz.
        if (_policy.Reject(entry.Target, entry.Before) is { } rejection)
            return new RestoreItem(entry with { Status = ChangeStatus.Failed, Note = "Recusado: " + rejection },
                RestoreOutcome.Rejected, rejection);

        try
        {
            var current = _accessor.Read(entry.Target);
            if (current.SameAs(entry.Before))
                return new RestoreItem(entry with { Status = ChangeStatus.Restored, Note = null },
                    RestoreOutcome.AlreadyOriginal, "Já estava no valor original.", current);

            // Registro pendente = alteração interrompida antes de confirmar o valor aplicado:
            // o valor diferente do original é atribuído ao aplicativo.
            var appliedByApp = entry.Applied is null || entry.Status == ChangeStatus.Pending || current.SameAs(entry.Applied);
            if (!appliedByApp)
                return new RestoreItem(entry with { Status = ChangeStatus.Kept, Note = "Alterado fora do aplicativo; mantido." },
                    RestoreOutcome.Kept, "Alterado fora do aplicativo; mantido como está.", current);

            _accessor.Write(entry.Target, entry.Before);
            if (!_accessor.Read(entry.Target).SameAs(entry.Before))
                return Failure(entry, "A releitura não confirmou o valor original.", current);

            return new RestoreItem(entry with { Status = ChangeStatus.Restored, Note = null },
                RestoreOutcome.Restored, "Valor original restaurado e conferido.", current);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return Failure(entry, ex.Message, null);
        }
    }

    private static RestoreItem Failure(ChangeEntry entry, string detail, ChangeValue? current) =>
        new(entry with { Status = ChangeStatus.Failed, Note = detail }, RestoreOutcome.Failed, detail, current);
}
