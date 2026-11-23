namespace ResetExplode;

public enum RestartChoice { RestartNow, Postpone, Later }

/// <summary>
/// Decides when the "restart needed" notice may appear. It never restarts by itself:
/// the caller restarts only on <see cref="RestartChoice.RestartNow"/>.
/// The state lives in memory, so a new run of the app asks again.
/// </summary>
public sealed record RestartPrompt(DateTimeOffset? NextShowAtUtc = null, bool Dismissed = false)
{
    public static readonly TimeSpan PostponeDelay = TimeSpan.FromMinutes(10);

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
