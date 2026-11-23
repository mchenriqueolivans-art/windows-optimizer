namespace ResetExplode;

public sealed record OptimizationTransactionStep(
    string Id,
    string SourceId,
    Func<string> CaptureState,
    Action Apply,
    Func<bool> Verify,
    Action<string> Rollback,
    Func<string, bool>? VerifyRollback = null,
    IReadOnlyList<PlannedChange>? Changes = null)
{
    public OptimizationTransactionStep(string id, Action apply, Func<bool> verify, Action rollback)
        : this(id, id, () => string.Empty, apply, verify, _ => rollback(), _ => true) { }
}

public sealed record OptimizationTransactionResult(
    bool Succeeded,
    IReadOnlyList<string> AppliedIds,
    IReadOnlyList<string> RolledBackIds,
    IReadOnlyList<string> RollbackFailures,
    string? FailedActionId,
    string? Failure,
    OptimizationRunSnapshot? Snapshot)
{
    public bool RollbackCompleted => !Succeeded && RollbackFailures.Count == 0;
}

/// <summary>Captures every prior state before mutation, then journals each verified action.</summary>
public static class OptimizationTransaction
{
    public static OptimizationTransactionResult Execute(IEnumerable<OptimizationTransactionStep> steps) =>
        Execute(steps, snapshotStore: null);

    public static OptimizationTransactionResult Execute(
        IEnumerable<OptimizationTransactionStep> steps,
        OptimizationRunSnapshotStore? snapshotStore) =>
        Execute(steps, snapshotStore, recorder: null);

    /// <summary>
    /// Ações que declaram <see cref="OptimizationTransactionStep.Changes"/> passam pelo diário de alterações
    /// (o informado ou o do aplicativo), tanto ao aplicar quanto ao desfazer.
    /// </summary>
    public static OptimizationTransactionResult Execute(
        IEnumerable<OptimizationTransactionStep> steps,
        OptimizationRunSnapshotStore? snapshotStore,
        ChangeRecorder? recorder)
    {
        recorder ??= ChangeRecorder.Ambient;
        void Journaled(OptimizationTransactionStep step, Action action, bool restoring)
        {
            if (recorder is null || step.Changes is not { Count: > 0 }) action();
            else recorder.Run(step.Changes, action, restoring: restoring);
        }

        var plan = steps.ToArray();
        if (plan.Length == 0) throw new ArgumentException("A transação precisa conter ações.", nameof(steps));
        if (plan.Select(step => step.Id).Distinct(StringComparer.Ordinal).Count() != plan.Length)
            throw new ArgumentException("A transação não aceita IDs de ação duplicados.", nameof(steps));
        if (snapshotStore is not null && plan.Any(step => step.VerifyRollback is null))
            return FailedBeforeMutation(null, "Transações com snapshot exigem verificação da restauração em cada ação.");

        var captured = new string[plan.Length];
        for (int index = 0; index < plan.Length; index++)
        {
            try { captured[index] = plan[index].CaptureState(); }
            catch (Exception ex)
            {
                return FailedBeforeMutation(plan[index].Id, "Não foi possível capturar o estado anterior: " + ex.Message);
            }
        }

        OptimizationRunSnapshot? snapshot = null;
        if (snapshotStore is not null)
        {
            try
            {
                snapshot = snapshotStore.Create(plan.Select((step, index) => new OptimizationRunSnapshotAction(
                    step.Id,
                    step.SourceId,
                    captured[index],
                    OptimizationSnapshotActionStatus.Pending)).ToArray());
            }
            catch (Exception ex)
            {
                return FailedBeforeMutation(null, "Não foi possível persistir o snapshot antes das alterações: " + ex.Message);
            }
        }

        var attempted = new List<int>();
        var applied = new List<string>();
        var rolledBack = new List<string>();
        var rollbackFailures = new List<string>();
        string? failedAction = null;
        string? failure = null;

        void UpdateAction(int index, OptimizationSnapshotActionStatus status, string? error = null)
        {
            if (snapshot is null || snapshotStore is null) return;
            var actions = snapshot.Actions.ToArray();
            actions[index] = actions[index] with { Status = status, Error = error };
            snapshot = snapshot with { Status = OptimizationSnapshotRunStatus.Running, Actions = actions };
            snapshotStore.Save(snapshot);
        }

        try
        {
            if (snapshot is not null && snapshotStore is not null)
            {
                snapshot = snapshot with { Status = OptimizationSnapshotRunStatus.Running };
                snapshotStore.Save(snapshot);
            }

            for (int index = 0; index < plan.Length; index++)
            {
                var step = plan[index];
                failedAction = step.Id;
                UpdateAction(index, OptimizationSnapshotActionStatus.Running);
                attempted.Add(index);
                Journaled(step, step.Apply, restoring: false);
                applied.Add(step.Id);
                UpdateAction(index, OptimizationSnapshotActionStatus.Applied);
                if (!step.Verify())
                    throw new InvalidOperationException("A releitura não confirmou o estado esperado.");
                UpdateAction(index, OptimizationSnapshotActionStatus.Verified);
            }

            if (snapshot is not null && snapshotStore is not null)
            {
                snapshot = snapshot with { Status = OptimizationSnapshotRunStatus.Completed };
                snapshotStore.Save(snapshot);
            }
            return new OptimizationTransactionResult(true, applied, Array.Empty<string>(), Array.Empty<string>(), null, null, snapshot);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
            if (failedAction is not null && snapshot is not null && snapshotStore is not null)
            {
                int failedIndex = Array.FindIndex(plan, step => step.Id == failedAction);
                if (failedIndex >= 0)
                {
                    try { UpdateAction(failedIndex, OptimizationSnapshotActionStatus.Failed, failure); }
                    catch (Exception journalError) { rollbackFailures.Add("Journal: " + journalError.Message); }
                }
            }
        }

        foreach (int index in attempted.AsEnumerable().Reverse())
        {
            var step = plan[index];
            try
            {
                UpdateAction(index, OptimizationSnapshotActionStatus.RollingBack);
                Journaled(step, () => step.Rollback(captured[index]), restoring: true);
                if (step.VerifyRollback is not null && !step.VerifyRollback(captured[index]))
                    throw new InvalidOperationException("A releitura não confirmou a restauração do estado anterior.");
                rolledBack.Add(step.Id);
                UpdateAction(index, OptimizationSnapshotActionStatus.RolledBack);
            }
            catch (Exception ex)
            {
                var message = $"{step.Id}: {ex.Message}";
                rollbackFailures.Add(message);
                try { UpdateAction(index, OptimizationSnapshotActionStatus.RollbackFailed, ex.Message); }
                catch (Exception journalError) { rollbackFailures.Add("Journal: " + journalError.Message); }
            }
        }

        if (snapshot is not null && snapshotStore is not null)
        {
            var status = rollbackFailures.Count > 0
                ? OptimizationSnapshotRunStatus.RollbackFailed
                : attempted.Count > 0 ? OptimizationSnapshotRunStatus.RolledBack : OptimizationSnapshotRunStatus.Failed;
            snapshot = snapshot with { Status = status, Failure = failure };
            try { snapshotStore.Save(snapshot); }
            catch (Exception ex) { rollbackFailures.Add("Journal final: " + ex.Message); }
        }

        return new OptimizationTransactionResult(false, applied, rolledBack, rollbackFailures, failedAction, failure, snapshot);
    }

    private static OptimizationTransactionResult FailedBeforeMutation(string? actionId, string failure) =>
        new(false, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), actionId, failure, null);
}
