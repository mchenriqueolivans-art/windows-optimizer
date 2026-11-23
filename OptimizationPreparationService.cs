namespace ResetExplode;

public sealed record OptimizationPreparationResult(
    bool Succeeded,
    OptimizationLifecycle Lifecycle,
    OptimizationTransactionResult Transaction,
    OptimizationTransactionResult? Compensation,
    string? Failure);

/// <summary>Applies the reversible prepare batch and commits its lifecycle gate only after verification.</summary>
public static class OptimizationPreparationService
{
    public static bool IsVerifiedPreparationSnapshot(OptimizationRunSnapshot? snapshot, string? expectedSnapshotId) =>
        !string.IsNullOrWhiteSpace(expectedSnapshotId) &&
        snapshot is { SchemaVersion: OptimizationRunSnapshot.CurrentSchemaVersion,
            Status: OptimizationSnapshotRunStatus.Completed, Actions.Count: > 0 } &&
        Guid.TryParseExact(snapshot.Id, "N", out _) && snapshot.Id == expectedSnapshotId &&
        snapshot.Actions.Select(action => action.Id).Distinct(StringComparer.Ordinal).Count() == snapshot.Actions.Count &&
        snapshot.Actions.All(action => !string.IsNullOrWhiteSpace(action.Id) &&
            !string.IsNullOrWhiteSpace(action.SourceId) && action.Status == OptimizationSnapshotActionStatus.Verified);

    public static OptimizationPreparationResult Execute(
        OptimizationLifecycle current,
        DateTimeOffset now,
        string bootId,
        IEnumerable<OptimizationTransactionStep> steps,
        OptimizationRunSnapshotStore snapshotStore,
        Action<OptimizationLifecycle> persistLifecycle,
        ChangeRecorder? recorder = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentException.ThrowIfNullOrWhiteSpace(bootId);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(snapshotStore);
        ArgumentNullException.ThrowIfNull(persistLifecycle);

        if (!current.CanStartNewCycle(now))
            throw new InvalidOperationException("A próxima otimização estará disponível sete dias após a conclusão atual.");

        var plan = steps.ToArray();
        if (plan.Length == 0) throw new ArgumentException("A preparação precisa conter ações.", nameof(steps));

        var transaction = OptimizationTransaction.Execute(plan, snapshotStore, recorder);
        if (!transaction.Succeeded)
            return new OptimizationPreparationResult(false, current, transaction, null, transaction.Failure);

        var snapshot = transaction.Snapshot
            ?? throw new InvalidOperationException("A preparação terminou sem snapshot persistido.");
        var prepared = current.Prepare(now, bootId, snapshot.Id);
        try
        {
            persistLifecycle(prepared);
            return new OptimizationPreparationResult(true, prepared, transaction, null, null);
        }
        catch (Exception persistenceError)
        {
            var compensationSteps = plan.Select((step, index) =>
            {
                var before = snapshot.Actions[index].StateBefore;
                var verifyRestore = step.VerifyRollback
                    ?? throw new InvalidOperationException($"A ação {step.Id} não tem verificação de compensação.");
                return new OptimizationTransactionStep(
                    "compensate." + step.Id,
                    "restore::" + step.SourceId,
                    step.CaptureState,
                    () => step.Rollback(before),
                    () => verifyRestore(before),
                    state => step.Rollback(state),
                    verifyRestore,
                    step.Changes);
            }).ToArray();

            OptimizationTransactionResult compensation;
            try { compensation = OptimizationTransaction.Execute(compensationSteps, snapshotStore, recorder); }
            catch (Exception compensationError)
            {
                return new OptimizationPreparationResult(false, current, transaction, null,
                    $"Não foi possível salvar a trava ({persistenceError.Message}) nem iniciar a compensação ({compensationError.Message}).");
            }

            var failure = compensation.Succeeded
                ? "A trava não foi salva; as alterações da preparação foram revertidas e verificadas. " + persistenceError.Message
                : "A trava não foi salva e a compensação não foi concluída: " +
                  string.Join("; ", compensation.RollbackFailures.Prepend(compensation.Failure ?? "falha sem detalhe"));
            return new OptimizationPreparationResult(false, current, transaction, compensation, failure);
        }
    }
}
