namespace ResetExplode;

public enum RestartChoice { RestartNow, Postpone, Later }

/// <summary>
/// Decides when the "restart needed" notice may appear. The notice itself counts down and, when it reaches zero,
/// closes with <see cref="RestartChoice.RestartNow"/> so the caller restarts — "Adiar" or closing it (X, Esc)
/// postpones ten minutes and it returns with a fresh countdown. The state lives in memory, so a new run asks again.
/// </summary>
public sealed record RestartPrompt(DateTimeOffset? NextShowAtUtc = null, bool Dismissed = false)
{
    public static readonly TimeSpan PostponeDelay = TimeSpan.FromMinutes(10);

    /// <summary>Quanto o aviso espera, contando na tela, antes de reiniciar sozinho.</summary>
    public static readonly TimeSpan AutoRestartDelay = TimeSpan.FromSeconds(10); // dono, 11 Dez 2026

    /// <summary>A contagem como "m:ss" (60 → "1:00", 5 → "0:05"), nunca negativa. Puro.</summary>
    public static string FormatCountdown(int secondsLeft) =>
        TimeSpan.FromSeconds(Math.Max(0, secondsLeft)).ToString(@"m\:ss");

    /// <summary>What closing the notice without a button (X, Esc, Alt+F4) means.</summary>
    public static RestartChoice ClosedWithoutChoice => RestartChoice.Postpone;

    public bool ShouldShow(DateTimeOffset now, bool restartPending, bool gameRunning, bool testMode) =>
        restartPending && !testMode && !gameRunning && !Dismissed &&
        (NextShowAtUtc is not { } next || now >= next);

    public RestartPrompt Apply(RestartChoice choice, DateTimeOffset now) => choice switch
    {
        RestartChoice.Postpone => new RestartPrompt(now + PostponeDelay, false),
        RestartChoice.Later => this with { Dismissed = true },
        _ => this,
    };
}
