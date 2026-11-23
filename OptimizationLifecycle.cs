namespace ResetExplode;

/// <summary>Persistent evidence of the two-stage workflow; UI clicks never grant access.</summary>
public sealed record OptimizationLifecycle
{
    public DateTimeOffset? PreparedAtUtc { get; init; }
    public string? PreparationBootId { get; init; }
    public string? PreparationSnapshotId { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
    public string? VerificationReportId { get; init; }

    public bool CanFinish(string? currentBootId, DateTimeOffset now) =>
        PreparedAtUtc is { } prepared && prepared <= now &&
        !string.IsNullOrWhiteSpace(PreparationBootId) &&
        !string.IsNullOrWhiteSpace(PreparationSnapshotId) &&
        !string.IsNullOrWhiteSpace(currentBootId) && currentBootId != PreparationBootId;

    public bool HasGameAccess(DateTimeOffset now) =>
        CompletedAtUtc is { } completed && completed <= now &&
        now - completed < TimeSpan.FromDays(7) &&
        !string.IsNullOrWhiteSpace(VerificationReportId);

    public bool CanStartNewCycle(DateTimeOffset now) =>
        CompletedAtUtc is not { } completed ||
        completed <= now && now - completed >= TimeSpan.FromDays(7);

    public OptimizationLifecycle Prepare(DateTimeOffset now, string bootId, string snapshotId)
    {
        if (!CanStartNewCycle(now))
            throw new InvalidOperationException("A próxima otimização estará disponível sete dias após a conclusão atual.");
        ArgumentException.ThrowIfNullOrWhiteSpace(bootId);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);
        return new() { PreparedAtUtc = now, PreparationBootId = bootId, PreparationSnapshotId = snapshotId };
    }

    public OptimizationLifecycle Complete(DateTimeOffset now, string bootId, string reportId, bool verified)
    {
        if (!verified || !CanFinish(bootId, now))
            throw new InvalidOperationException("A conclusão exige reinicialização e verificação bem-sucedida.");
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        return this with { CompletedAtUtc = now, VerificationReportId = reportId };
    }
}
