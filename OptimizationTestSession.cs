namespace ResetExplode;

/// <summary>
/// Volatile preview state. It never belongs in AppSettings and therefore cannot be mistaken
/// for a verified optimization.
/// </summary>
public sealed record OptimizationTestSession(
    bool IsEnabled = false,
    bool IsPrepared = false,
    bool IsCompleted = false,
    bool IsGameModeUsed = false)
{
    public static string GetInstanceMutexName(bool testModeEnabled) => testModeEnabled
        ? @"Local\NexPerformance.ResetBase.TestPreview.SingleInstance"
        : @"Local\NexPerformance.ResetBase.SingleInstance";

    public static bool IsRequested(IEnumerable<string> arguments) =>
        arguments.Any(argument => string.Equals(argument, "--test-mode", StringComparison.OrdinalIgnoreCase));

    public bool CanFinish => IsEnabled && IsPrepared && !IsCompleted;
    public bool AllowsSystemMutation => !IsEnabled;
    public bool AllowsPageInteraction(bool isOptimizationPage) => !IsEnabled || isOptimizationPage;
    public bool CanToggleMode(bool workflowActionInProgress) => !workflowActionInProgress;

    public OptimizationTestSession Enable() => new(IsEnabled: true);

    public OptimizationTestSession Disable() => new();

    public OptimizationTestSession Prepare()
    {
        if (!IsEnabled) throw new InvalidOperationException("Ative o modo teste antes de preparar.");
        return this with { IsPrepared = true, IsCompleted = false, IsGameModeUsed = false };
    }

    public OptimizationTestSession Complete()
    {
        if (!CanFinish) throw new InvalidOperationException("Simule a preparação antes de concluir.");
        return this with { IsCompleted = true };
    }

    /// <summary>Simulated Game Mode: like the real one, it runs once and then waits for a restart.</summary>
    public bool CanUseGameMode => IsEnabled && IsCompleted && !IsGameModeUsed;

    public OptimizationTestSession UseGameMode()
    {
        if (!CanUseGameMode) throw new InvalidOperationException("Conclua a simulação antes de usar o Modo de Jogo.");
        return this with { IsGameModeUsed = true };
    }
}
