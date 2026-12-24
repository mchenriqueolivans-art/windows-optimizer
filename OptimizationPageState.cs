namespace ResetExplode;

/// <summary>Where the three-button flow stands: one action is offered at a time.</summary>
public enum OptimizationStage
{
    /// <summary>Button 1 is offered; button 2 and Game Mode are locked.</summary>
    Prepare,
    /// <summary>Button 1 ran in this boot; nothing is offered until Windows restarts.</summary>
    AwaitingFirstRestart,
    /// <summary>Windows restarted after button 1; only button 2 is offered.</summary>
    Finish,
    /// <summary>Button 2 ran in this boot; nothing is offered until Windows restarts.</summary>
    AwaitingSecondRestart,
    /// <summary>Both phases done and restarted; only Game Mode is offered.</summary>
    GameMode,
    /// <summary>A phase is recorded but the current boot cannot be read, so nothing unlocks.</summary>
    RestartUnconfirmed,
    /// <summary>The Windows clock is behind the recorded completion: restarting does not help, the date must be fixed.</summary>
    ClockBehind,
}

/// <summary>How one of the three always-visible buttons is drawn. Only <see cref="Available"/> can be clicked.</summary>
public enum StageButtonState
{
    /// <summary>Not its turn: padlock.</summary>
    Locked,
    /// <summary>The single action offered now.</summary>
    Available,
    /// <summary>Its operation is running.</summary>
    Running,
    /// <summary>Already finished in this cycle: check mark, not clickable.</summary>
    Done,
    /// <summary>Locked, and a Windows restart is what opens it.</summary>
    WaitingRestart,
}

/// <summary>Which of the three operations is meant, if any.</summary>
public enum StageAction { None, Prepare, Finish, GameMode }

/// <summary>The three buttons of the Optimize page. At most one is <see cref="StageButtonState.Available"/>.</summary>
public sealed record StageButtons(StageButtonState Prepare, StageButtonState Finish, StageButtonState GameMode)
{
    private IEnumerable<StageButtonState> All => new[] { Prepare, Finish, GameMode };

    public int AvailableCount => All.Count(state => state == StageButtonState.Available);

    /// <summary>The one action the person can start now.</summary>
    public StageAction AvailableAction =>
        Prepare == StageButtonState.Available ? StageAction.Prepare :
        Finish == StageButtonState.Available ? StageAction.Finish :
        GameMode == StageButtonState.Available ? StageAction.GameMode : StageAction.None;

    public StageAction RunningAction =>
        Prepare == StageButtonState.Running ? StageAction.Prepare :
        Finish == StageButtonState.Running ? StageAction.Finish :
        GameMode == StageButtonState.Running ? StageAction.GameMode : StageAction.None;

    public bool WaitsForRestart => All.Any(state => state == StageButtonState.WaitingRestart);
}

/// <summary>
/// Decides what the single optimization page shows: the stage and the state of its three buttons.
/// </summary>
public sealed record OptimizationPageState(string NavigationLabel, bool ShowGameMode, bool CanPrepare, bool CanFinish)
{
    public OptimizationStage Stage { get; init; } = OptimizationStage.Prepare;
    /// <summary>A phase finished in this boot and Windows must restart before the next one.</summary>
    public bool RestartPending { get; init; }
    /// <summary>Game Mode may be started now; it runs once per boot.</summary>
    public bool CanActivateGameMode { get; init; }
    /// <summary>Items that failed in the last attempt of button 2 (shown on the button while it waits for a retry).</summary>
    public int FinishFailedItems { get; init; }
    /// <summary>The three buttons while nothing is running.</summary>
    public StageButtons Buttons { get; init; } =
        new(StageButtonState.Available, StageButtonState.Locked, StageButtonState.Locked);

    /// <summary>The three buttons while <paramref name="running"/> is in progress: it shows Running and nothing is available.</summary>
    public StageButtons ButtonsWhile(StageAction running)
    {
        static StageButtonState Hold(StageButtonState state) =>
            state == StageButtonState.Available ? StageButtonState.Locked : state;
        return running switch
        {
            StageAction.Prepare => new(StageButtonState.Running, Hold(Buttons.Finish), Hold(Buttons.GameMode)),
            StageAction.Finish => new(Hold(Buttons.Prepare), StageButtonState.Running, Hold(Buttons.GameMode)),
            StageAction.GameMode => new(Hold(Buttons.Prepare), Hold(Buttons.Finish), StageButtonState.Running),
            _ => Buttons,
        };
    }

    /// <summary>Game Mode already ran in this boot (used by the simulated flow, which has no boot id).</summary>
    public OptimizationPageState WithGameModeUsed() => Stage != OptimizationStage.GameMode ? this : this with
    {
        CanActivateGameMode = false,
        Buttons = Buttons with { GameMode = StageButtonState.WaitingRestart },
    };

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

        // Um botão por vez: o 1 só pode ser clicado enquanto a etapa é a dele.
        var canPrepare = !preparationInProgress && !workflowActionInProgress && stage == OptimizationStage.Prepare &&
            (testModeEnabled || workflowPersistenceAvailable && (lifecycle?.CanStartNewCycle(now) ?? true));
        var canComplete = !workflowActionInProgress && canFinish && (testModeEnabled
            ? true
            : workflowPersistenceAvailable && stage == OptimizationStage.Finish);
        var gameMode = stage == OptimizationStage.GameMode;
        var canActivateGameMode = gameMode && !workflowActionInProgress && (testModeEnabled
            || lifecycle?.CanActivateGameMode(currentBootId, now) == true);

        return new OptimizationPageState(gameMode ? "Modo de Jogo" : "Otimizar", gameMode, canPrepare, canComplete)
        {
            Stage = stage,
            RestartPending = stage is OptimizationStage.AwaitingFirstRestart or OptimizationStage.AwaitingSecondRestart,
            CanActivateGameMode = canActivateGameMode,
            FinishFailedItems = !testModeEnabled && stage == OptimizationStage.Finish ? lifecycle?.FinishFailedItems ?? 0 : 0,
            Buttons = ButtonsFor(stage, canPrepare, canComplete, canActivateGameMode,
                busy: preparationInProgress || workflowActionInProgress,
                completed: !testModeEnabled && lifecycle?.CompletedAtUtc is not null),
        };
    }

    private static StageButtons ButtonsFor(
        OptimizationStage stage, bool canPrepare, bool canComplete, bool canActivateGameMode, bool busy, bool completed)
    {
        static StageButtonState Offer(bool allowed) => allowed ? StageButtonState.Available : StageButtonState.Locked;
        const StageButtonState locked = StageButtonState.Locked, done = StageButtonState.Done,
            restart = StageButtonState.WaitingRestart;
        return stage switch
        {
            OptimizationStage.Prepare => new(Offer(canPrepare), locked, locked),
            OptimizationStage.AwaitingFirstRestart => new(done, restart, locked),
            OptimizationStage.Finish => new(done, Offer(canComplete), locked),
            OptimizationStage.AwaitingSecondRestart => new(done, done, restart),
            // Usado nesta inicialização: travado até reiniciar. Ocupado com outra operação: só travado.
            OptimizationStage.GameMode => new(done, done,
                canActivateGameMode ? StageButtonState.Available : busy ? locked : restart),
            OptimizationStage.ClockBehind => new(done, done, locked),
            // Inicialização ilegível: nada libera; o reinício é o que destrava a etapa seguinte.
            _ => completed ? new(done, done, restart) : new(done, restart, locked),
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
            // Relógio do Windows antes da conclusão: reiniciar não resolve, é a data que precisa voltar.
            if (lifecycle.CompletedAtUtc > now) return OptimizationStage.ClockBehind;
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
        return !lifecycle.UnifiedRun && currentBootId == lifecycle.PreparationBootId
            ? OptimizationStage.AwaitingFirstRestart
            : OptimizationStage.Finish;
    }
}
