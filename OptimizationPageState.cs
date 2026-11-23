namespace ResetExplode;

/// <summary>
/// Decides which experience is shown by the single optimization navigation entry.
/// </summary>
public sealed record OptimizationPageState(string NavigationLabel, bool ShowGameMode, bool CanPrepare, bool CanFinish)
{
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
        bool workflowPersistenceAvailable = true)
    {
        var gameModeAvailable = testModeEnabled
            ? testModeCompleted
            : lifecycle?.HasGameAccess(now) == true;
        var canPrepare = !preparationInProgress && !workflowActionInProgress && (testModeEnabled
            ? !testModeCompleted
            : workflowPersistenceAvailable && (lifecycle?.CanStartNewCycle(now) ?? true));
        var canComplete = !workflowActionInProgress && (testModeEnabled || workflowPersistenceAvailable) && canFinish;
        return gameModeAvailable
            ? new OptimizationPageState("Modo de Jogo", true, canPrepare, canComplete)
            : new OptimizationPageState("Otimizar", false, canPrepare, canComplete);
    }
}
