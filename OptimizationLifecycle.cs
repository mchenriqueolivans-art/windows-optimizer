namespace ResetExplode;

/// <summary>Persistent evidence of the two-stage workflow; UI clicks never grant access.</summary>
public sealed record OptimizationLifecycle
{
    public bool UnifiedRun { get; init; }
    public bool OpenAfterRestart { get; init; }
    public bool ShouldOpenGamePage(string? boot, DateTimeOffset now) =>
        OpenAfterRestart && UnifiedRun && CanActivateGameMode(boot, now);
    public DateTimeOffset? PreparedAtUtc { get; init; }
    public string? PreparationBootId { get; init; }
    public string? PreparationSnapshotId { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
    public string? VerificationReportId { get; init; }
    /// <summary>Boot in which the second phase finished; Game Mode needs a different one.</summary>
    public string? CompletionBootId { get; init; }
    /// <summary>Boot in which Game Mode was last activated; it runs once per boot.</summary>
    public string? GameModeUsedBootId { get; init; }
    /// <summary>Diário em que este ciclo foi feito (<see cref="JournalBinding"/>); outro diário = ciclo vencido.</summary>
    public string? JournalIdentity { get; init; }
    /// <summary>Itens que falharam na última tentativa da etapa 2 (0 = nenhuma tentativa com falha).</summary>
    public int FinishFailedItems { get; init; }
    public string? FinishAttemptReportId { get; init; }
    /// <summary>Quais itens falharam na última tentativa ("etapa/item"), em ordem.</summary>
    public IReadOnlyList<string>? FinishFailedItemIds { get; init; }
    /// <summary>Tentativas seguidas em que exatamente os mesmos itens falharam (auditoria R6).</summary>
    public int FinishRepeatedAttempts { get; init; }
    /// <summary>Itens que a pessoa aceitou deixar sem aplicar ao "Concluir assim mesmo" (ficam no relatório).</summary>
    public IReadOnlyList<string>? AcceptedFailedItemIds { get; init; }

    /// <summary>Tentativas iguais que liberam "Concluir assim mesmo" (R6).</summary>
    public const int AttemptsBeforeFinishAnyway = 2;

    /// <summary>Etapa 2 terminou com itens não aplicados: não conclui, o botão 2 fica para tentar de novo.</summary>
    public OptimizationLifecycle RecordFinishAttempt(string reportId, int failedItems) =>
        this with { FinishFailedItems = failedItems, FinishAttemptReportId = reportId, FinishFailedItemIds = null, FinishRepeatedAttempts = 0 };

    /// <summary>
    /// Como <see cref="RecordFinishAttempt(string,int)"/>, guardando QUAIS itens falharam: se forem os mesmos da tentativa
    /// anterior, a contagem sobe; com <see cref="AttemptsBeforeFinishAnyway"/> iguais, "Concluir assim mesmo" aparece (R6).
    /// </summary>
    public OptimizationLifecycle RecordFinishAttempt(string reportId, IEnumerable<string> failedItemIds)
    {
        var ids = failedItemIds.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var same = FinishFailedItemIds is { } previous && previous.SequenceEqual(ids, StringComparer.Ordinal);
        return this with
        {
            FinishFailedItems = ids.Length, FinishAttemptReportId = reportId, FinishFailedItemIds = ids,
            FinishRepeatedAttempts = same ? FinishRepeatedAttempts + 1 : 1,
        };
    }

    /// <summary>Os mesmos itens falharam nas últimas tentativas: a pessoa pode concluir mesmo assim.</summary>
    public bool CanFinishAnyway =>
        CompletedAtUtc is null && FinishFailedItems > 0 && FinishFailedItemIds is { Count: > 0 } &&
        FinishRepeatedAttempts >= AttemptsBeforeFinishAnyway;

    /// <summary>"Concluir assim mesmo" (R6): conclui o ciclo com os itens que falharam aceitos e registrados.</summary>
    public OptimizationLifecycle CompleteAnyway(DateTimeOffset now, string bootId, string reportId, IReadOnlyList<string> acceptedFailedItemIds)
    {
        if (!CanFinishAnyway || !acceptedFailedItemIds.SequenceEqual(FinishFailedItemIds!, StringComparer.Ordinal))
            throw new InvalidOperationException("Concluir assim mesmo só vale depois de tentativas seguidas com os mesmos itens falhando.");
        return Complete(now, bootId, reportId, verified: true) with { AcceptedFailedItemIds = acceptedFailedItemIds.ToArray() };
    }

    public bool CanFinish(string? currentBootId, DateTimeOffset now) =>
        PreparedAtUtc is { } prepared && prepared <= now &&
        !string.IsNullOrWhiteSpace(PreparationBootId) &&
        !string.IsNullOrWhiteSpace(PreparationSnapshotId) &&
        !string.IsNullOrWhiteSpace(currentBootId) && (UnifiedRun || currentBootId != PreparationBootId);

    /// <summary>Janela em que a otimização vale: só o Modo de Jogo fica; os botões 1 e 2 somem e voltam quando ela expira (pedido do dono: 10 dias, 11 Dez 2026).</summary>
    public static readonly TimeSpan GameAccessWindow = TimeSpan.FromDays(10);

    public bool HasGameAccess(DateTimeOffset now) =>
        CompletedAtUtc is { } completed && completed <= now &&
        now - completed < GameAccessWindow &&
        !string.IsNullOrWhiteSpace(VerificationReportId);

    /// <summary>True while the completed optimization still waits for its own restart.</summary>
    public bool AwaitsSecondRestart(string? currentBootId, DateTimeOffset now) =>
        HasGameAccess(now) && !string.IsNullOrWhiteSpace(currentBootId) && currentBootId == CompletionBootId;

    /// <summary>
    /// Game Mode needs a readable boot different from the completion boot and not yet used.
    /// A completion saved before <see cref="CompletionBootId"/> existed counts as already restarted.
    /// </summary>
    public bool CanActivateGameMode(string? currentBootId, DateTimeOffset now) =>
        HasGameAccess(now) && !string.IsNullOrWhiteSpace(currentBootId) &&
        currentBootId != CompletionBootId && currentBootId != GameModeUsedBootId;

    public OptimizationLifecycle UseGameMode(string bootId, DateTimeOffset now)
    {
        if (!CanActivateGameMode(bootId, now))
            throw new InvalidOperationException("O Modo de Jogo já foi usado nesta inicialização. Reinicie o PC para ativar de novo.");
        return this with { GameModeUsedBootId = bootId };
    }

    public bool CanStartNewCycle(DateTimeOffset now) =>
        CompletedAtUtc is not { } completed ||
        completed <= now && now - completed >= GameAccessWindow;

    public OptimizationLifecycle Prepare(DateTimeOffset now, string bootId, string snapshotId)
    {
        if (!CanStartNewCycle(now))
            throw new InvalidOperationException("A próxima otimização estará disponível seis dias após a conclusão atual.");
        ArgumentException.ThrowIfNullOrWhiteSpace(bootId);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);
        return new() { PreparedAtUtc = now, PreparationBootId = bootId, PreparationSnapshotId = snapshotId };
    }

    public OptimizationLifecycle Complete(DateTimeOffset now, string bootId, string reportId, bool verified)
    {
        if (!verified || !CanFinish(bootId, now))
            throw new InvalidOperationException("A conclusão exige preparação válida e verificação bem-sucedida.");
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        return this with
        {
            CompletedAtUtc = now, VerificationReportId = reportId, CompletionBootId = bootId, GameModeUsedBootId = null,
            FinishFailedItems = 0, FinishAttemptReportId = null, FinishFailedItemIds = null, FinishRepeatedAttempts = 0, AcceptedFailedItemIds = null,
        };
    }
}
