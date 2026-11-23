namespace ResetExplode;

/// <summary>Where the three-button flow stands: one action is offered at a time.</summary>
public enum OptimizationStage
{
    /// <summary>Button 1 is offered; button 2 is shown locked.</summary>
    Prepare,
    /// <summary>Button 1 ran in this boot; both stay locked until Windows restarts.</summary>
    AwaitingFirstRestart,
    /// <summary>Windows restarted after button 1; only button 2 remains.</summary>
    Finish,
    /// <summary>Button 2 ran in this boot; nothing is offered until Windows restarts.</summary>
    AwaitingSecondRestart,
    /// <summary>Both phases done and restarted; only Game Mode remains.</summary>
    GameMode,
    /// <summary>A phase is recorded but the current boot cannot be read, so nothing unlocks.</summary>
    RestartUnconfirmed,
}

/// <summary>
/// Decides which experience is shown by the single optimization navigation entry.
/// </summary>
public sealed record OptimizationPageState(string NavigationLabel, bool ShowGameMode, bool CanPrepare, bool CanFinish)
{
    public OptimizationStage Stage { get; init; } = OptimizationStage.Prepare;
    public bool ShowPrepareButton { get; init; } = true;
    public bool ShowFinishButton { get; init; } = true;
    /// <summary>A phase finished in this boot and Windows must restart before the next one.</summary>
    public bool RestartPending { get; init; }
    /// <summary>Game Mode may be started now; it runs once per boot.</summary>
    public bool CanActivateGameMode { get; init; }

    public static bool AnyOperationInProgress(
        bool workflowActionInProgress = false,
        bool dnsActionInProgress = false,
        bool cleanupActionInProgress = false) =>
        workflowActionInProgress || dnsActionInProgress || cleanupActionInProgress;

    public static IReadOnlyList<string> GameModeTweakOrder { get; } = Array.AsReadOnly(new[]
    {
        "power", "gamemode", "gamedvr", "hags", "windowed", "mouse", "nex-transparency", "nex-animations", "nex-shadows", "nex-startup-delay"
    });

    public static OptimizationPageState From(
        OptimizationLifecycle? lifecycle,
        DateTimeOffset now,
        bool testModeEnabled = false,
        bool testModeCompleted = false,
        bool preparationInProgress = false,
        bool canFinish = false,
        bool workflowActionInProgress = false,
        bool workflowPersistenceAvailable = true,
        string? currentBootId = null)
    {
        var stage = testModeEnabled
            ? testModeCompleted ? OptimizationStage.GameMode
                : canFinish ? OptimizationStage.Finish : OptimizationStage.Prepare
            : RealStage(lifecycle, now, currentBootId);

        var canPrepare = !preparationInProgress && !workflowActionInProgress && (testModeEnabled
            ? !testModeCompleted
            : stage == OptimizationStage.Prepare && workflowPersistenceAvailable && (lifecycle?.CanStartNewCycle(now) ?? true));
        var canComplete = !workflowActionInProgress && canFinish && (testModeEnabled
            ? true
            : workflowPersistenceAvailable && stage == OptimizationStage.Finish);
        var gameMode = stage == OptimizationStage.GameMode;
        var canActivateGameMode = gameMode && !workflowActionInProgress && (testModeEnabled
            || lifecycle?.CanActivateGameMode(currentBootId, now) == true);

        return new OptimizationPageState(gameMode ? "Modo de Jogo" : "Otimizar", gameMode, canPrepare, canComplete)
        {
            Stage = stage,
            ShowPrepareButton = stage is OptimizationStage.Prepare or OptimizationStage.AwaitingFirstRestart,
            // O botão 2 só aparece depois que o botão 1 terminou.
            ShowFinishButton = stage is OptimizationStage.AwaitingFirstRestart
                or OptimizationStage.Finish or OptimizationStage.RestartUnconfirmed,
            RestartPending = stage is OptimizationStage.AwaitingFirstRestart or OptimizationStage.AwaitingSecondRestart,
            CanActivateGameMode = canActivateGameMode,
        };
    }

    private static OptimizationStage RealStage(OptimizationLifecycle? lifecycle, DateTimeOffset now, string? currentBootId)
    {
        if (lifecycle is null) return OptimizationStage.Prepare;
        var bootKnown = !string.IsNullOrWhiteSpace(currentBootId);

        if (lifecycle.CompletedAtUtc is not null)
        {
            // An expired completion starts over; one still inside its window but without
            // valid access (clock set back, missing evidence) falls through and unlocks nothing.
            if (lifecycle.CanStartNewCycle(now)) return OptimizationStage.Prepare;
            if (!bootKnown) return OptimizationStage.RestartUnconfirmed;
            if (!lifecycle.HasGameAccess(now)) return OptimizationStage.RestartUnconfirmed;
            return lifecycle.AwaitsSecondRestart(currentBootId, now)
                ? OptimizationStage.AwaitingSecondRestart
                : OptimizationStage.GameMode;
        }

        // A preparation dated in the future (Windows clock set back) can never be finished,
        // so it counts as not prepared and button 1 is offered again instead of a dead end.
        if (lifecycle.PreparedAtUtc is not { } preparedAt || preparedAt > now ||
            string.IsNullOrWhiteSpace(lifecycle.PreparationBootId))
            return OptimizationStage.Prepare;
        if (!bootKnown) return OptimizationStage.RestartUnconfirmed;
        return currentBootId == lifecycle.PreparationBootId
            ? OptimizationStage.AwaitingFirstRestart
            : OptimizationStage.Finish;
    }
}
