using System.Runtime.ExceptionServices;

namespace ResetExplode;

/// <summary>
/// Envolve uma alteração real do Windows: lê o valor anterior, grava no diário ANTES de alterar, aplica,
/// relê e confirma o valor aplicado. Se o diário não puder ser gravado, nada é alterado.
/// </summary>
public sealed class ChangeRecorder
{
    private readonly ChangeJournal? _journal;
    private readonly ISystemStateAccessor? _accessor;
    private readonly Func<DateTimeOffset> _clock = () => DateTimeOffset.UtcNow;
    private readonly string? _currentUserSid;
    private readonly Action? _changeRecorded;
    private readonly string? _blockedReason;

    /// <summary>
    /// Diário usado pelos motores quando nenhum é passado. Definido uma vez pelo aplicativo real
    /// (RestoreRuntime); nos testes fica nulo, e os motores se comportam como antes.
    /// </summary>
    public static ChangeRecorder? Ambient { get; set; }

    /// <summary>Nunca registra: para quem já está restaurando a partir do diário.</summary>
    public static ChangeRecorder Disabled { get; } = new(null);

    /// <summary>Recusa qualquer alteração (por exemplo, aplicativo aberto sem administrador).</summary>
    public static ChangeRecorder Blocked(string reason) => new(reason);

    private ChangeRecorder(string? blockedReason) => _blockedReason = blockedReason;

    public ChangeRecorder(
        ChangeJournal journal,
        ISystemStateAccessor accessor,
        Func<DateTimeOffset>? clock = null,
        string? currentUserSid = null,
        Action? changeRecorded = null)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
        if (clock is not null) _clock = clock;
        _currentUserSid = currentUserSid;
        _changeRecorded = changeRecorded;
    }

    public bool IsEnabled => _journal is not null;
    public ChangeJournal? Journal => _journal;

    /// <summary>
    /// Executa <paramref name="apply"/> com as alterações declaradas registradas no diário.
    /// <paramref name="accessor"/> substitui o leitor padrão quando o motor tem o seu (DNS, quarentena...).
    /// </summary>
    /// <param name="restoring">
    /// Verdadeiro quando a ação devolve um estado anterior (rollback, restaurar): nesse caso um diário
    /// indisponível nunca impede a ação.
    /// </param>
    public void Run(IReadOnlyList<PlannedChange> changes, Action apply, ISystemStateAccessor? accessor = null, bool restoring = false)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(apply);
        if (_blockedReason is not null && !restoring) throw new InvalidOperationException(_blockedReason);
        if (_journal is null || changes.Count == 0)
        {
            apply();
            return;
        }

        var reader = accessor ?? _accessor!;
        var tracked = new List<(PlannedChange Change, ChangeEntry Draft)>();
        try
        {
            var existing = _journal.Load().Entries.ToDictionary(entry => entry.Target.Key, StringComparer.Ordinal);
            var now = _clock();
            foreach (var change in changes)
            {
                var resolved = change.Target.ForUser(_currentUserSid);
                if (tracked.Any(item => item.Draft.Target.Key == resolved.Key)) continue;
                // Quem devolve um estado anterior só atualiza o que o diário já conhece: sem original
                // conhecido, o valor atual (o do app) nunca pode virar o "antes".
                if (restoring && !existing.ContainsKey(resolved.Key) && change.KnownBefore is null) continue;
                var before = existing.TryGetValue(resolved.Key, out var known)
                    ? known.Before
                    : change.KnownBefore ?? reader.Read(change.Target);
                tracked.Add((change, new ChangeEntry(change.ActionId, change.Title, resolved, before, null, now, ChangeStatus.Pending)));
            }
            _journal.Append(tracked.Select(item => item.Draft));
        }
        catch (Exception ex)
        {
            if (restoring)
            {
                apply();
                return;
            }
            throw new InvalidOperationException(
                "Não foi possível registrar o estado anterior no diário de alterações; nada foi alterado. " + ex.Message, ex);
        }

        Exception? applyFailure = null;
        try { apply(); }
        catch (Exception ex) { applyFailure = ex; }

        try { Confirm(tracked, reader); }
        catch (Exception) when (applyFailure is not null)
        {
            // A falha original da alteração é a que importa; os registros continuam pendentes no diário.
        }

        if (applyFailure is not null) ExceptionDispatchInfo.Capture(applyFailure).Throw();
    }

    /// <summary>Registra uma ação sem volta por natureza (exceção declarada), só para o relatório ser honesto.</summary>
    public void RecordNonRestorable(string actionId, string title, string summary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionId);
        if (_blockedReason is not null) throw new InvalidOperationException(_blockedReason);
        if (_journal is null) return;
        _journal.Append(new ChangeEntry(actionId, title, new ChangeTarget(ChangeKind.NonRestorable, actionId),
            ChangeValue.Missing, ChangeValue.Of(summary, ChangeDataKinds.Info), _clock(), ChangeStatus.Applied));
    }

    private void Confirm(List<(PlannedChange Change, ChangeEntry Draft)> tracked, ISystemStateAccessor reader)
    {
        var now = _clock();
        var confirmed = new List<ChangeEntry>();
        var somethingToUndo = false;
        foreach (var (change, draft) in tracked)
        {
            ChangeValue current;
            try { current = reader.Read(change.Target); }
            catch (Exception)
            {
                // Sem releitura o registro fica pendente: a restauração trata como alteração do aplicativo.
                somethingToUndo = true;
                continue;
            }
            somethingToUndo |= !current.SameAs(draft.Before);
            confirmed.Add(draft with { Applied = current, Status = ChangeStatus.Applied, TimestampUtc = now });
        }
        if (confirmed.Count > 0) _journal!.Append(confirmed);
        if (!somethingToUndo || _changeRecorded is null) return;
        try { _changeRecorded(); }
        catch (Exception)
        {
            // A alteração já está no diário; a preparação da restauração automática é refeita na próxima vez.
        }
    }
}
