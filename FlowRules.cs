using System.IO;

namespace ResetExplode;

/// <summary>Se existe um diário ativo (não arquivado). <see cref="Unknown"/> = não deu para ler (sem administrador, erro).</summary>
public enum JournalPresence { Unknown, None, Active }

/// <summary>
/// O estado do diário que o ciclo dos botões precisa conhecer. <see cref="Identity"/> muda quando a pasta de restauração é
/// recriada (desinstalou e instalou de novo) ou quando um diário é arquivado (tudo restaurado).
/// </summary>
public sealed record JournalState(JournalPresence Presence, string? Identity);

/// <summary>Leitura somente do estado do diário (nada é criado nem alterado).</summary>
public interface IJournalStateQuery
{
    JournalState Read();
}

/// <summary>O ciclo dos três botões vale só para o diário em que foi feito.</summary>
public static class JournalBinding
{
    /// <summary>
    /// Ciclo de outro diário (restaurado, desinstalado, reinstalado) volta ao botão 1. Diário ilegível nunca zera nada.
    /// Ciclo gravado antes desta ligação (sem identidade) só volta ao botão 1 quando não há diário ativo.
    /// </summary>
    public static bool IsStale(OptimizationLifecycle lifecycle, JournalState journal)
    {
        if (lifecycle.PreparedAtUtc is null && lifecycle.CompletedAtUtc is null) return false;
        if (journal.Presence == JournalPresence.Unknown) return false;
        if (lifecycle.JournalIdentity is { } bound) return journal.Identity is not null && bound != journal.Identity;
        return journal.Presence == JournalPresence.None;
    }

    public static OptimizationLifecycle Reconcile(OptimizationLifecycle lifecycle, JournalState journal) =>
        IsStale(lifecycle, journal) ? new OptimizationLifecycle() : lifecycle;
}

/// <summary>
/// Estado do diário lido direto da pasta de restauração, sem abrir nem decifrar nada: arquivos do diário ativo,
/// quantidade de diários arquivados e a data de criação da pasta.
/// </summary>
public sealed class RestoreJournalQuery(string root) : IJournalStateQuery
{
    public const string NoJournal = "sem-diario";

    private static readonly string[] ActiveFiles =
    {
        ChangeJournal.SealedMainFileName, ChangeJournal.SealedBackupFileName, ChangeJournal.MainFileName, ChangeJournal.BackupFileName,
    };

    public JournalState Read()
    {
        try
        {
            if (!Directory.Exists(root)) return new JournalState(JournalPresence.None, NoJournal);
            var files = Directory.GetFiles(root).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var archive = Path.Combine(root, ChangeJournal.ArchiveFolderName);
            var archived = Directory.Exists(archive) ? Directory.GetFiles(archive).Length : 0;
            var identity = Directory.GetCreationTimeUtc(root).Ticks + ":" + archived;
            var active = ActiveFiles.Any(files.Contains);
            return new JournalState(active ? JournalPresence.Active : JournalPresence.None, identity);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new JournalState(JournalPresence.Unknown, null);
        }
    }
}

/// <summary>Resultado de uma etapa pelos itens: só aplicado, já estava ou pulado com motivo contam como limpo.</summary>
public static class StageVerdict
{
    private static bool IsFailure(ItemOutcome outcome) =>
        outcome.Kind == ItemOutcomeKind.Failed ||
        outcome.Kind == ItemOutcomeKind.Skipped && string.IsNullOrWhiteSpace(outcome.Detail);

    public static int FailedItems(IEnumerable<ItemOutcome> outcomes) => outcomes.Count(IsFailure);

    /// <summary>Identidade dos itens que falharam ("etapa/item"), para saber se a nova tentativa falhou nos mesmos (R6).</summary>
    public static IReadOnlyList<string> FailedItemIds(IEnumerable<ItemOutcome> outcomes) =>
        outcomes.Where(IsFailure).Select(outcome => outcome.StepId + "/" + outcome.ItemId)
            .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();

    /// <summary>Nomes dos itens que falharam, na ordem da etapa (para a confirmação de "Concluir assim mesmo").</summary>
    public static IReadOnlyList<string> FailedItemTitles(IEnumerable<ItemOutcome> outcomes) =>
        outcomes.Where(IsFailure).Select(outcome => outcome.Title).Distinct(StringComparer.Ordinal).ToArray();
}

/// <summary>"Desfazer otimização": o ciclo volta ao botão 1 só quando a restauração rodou de fato.</summary>
public static class CycleAfterRestore
{
    public static bool ShouldReset(RestoreResult result) =>
        result.JournalFailure is null && (result.Items.Count == 0 || result.Succeeded || result.Restored.Count > 0);
}

/// <summary>Remover da Inicialização: o backup é gravado antes de remover; sem gravar, nada sai.</summary>
public static class StartupRemoval
{
    /// <param name="provisional">O backup já conhecido antes de remover (gravado primeiro).</param>
    /// <param name="remove">Remove e devolve o backup definitivo.</param>
    public static T Run<T>(List<T> list, T provisional, Func<T> remove, Action save) where T : class
    {
        list.Add(provisional);
        try { save(); }
        catch
        {
            list.Remove(provisional);
            throw;
        }

        T final;
        try { final = remove(); }
        catch
        {
            list.Remove(provisional);
            try { save(); } catch (Exception) { /* o provisório sem efeito sai na próxima gravação */ }
            throw;
        }

        list[list.IndexOf(provisional)] = final;
        save();
        return final;
    }
}

/// <summary>Fechar a janela durante uma etapa deixaria o Windows pela metade.</summary>
public static class CloseGuard
{
    public static bool ShouldBlock(bool stepRunning) => stepRunning;
}
