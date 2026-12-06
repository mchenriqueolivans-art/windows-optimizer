namespace ResetExplode;

public sealed record GamePreferenceRegistryValue(bool Exists, string? Value, int Kind)
{
    public static GamePreferenceRegistryValue Missing { get; } = new(false, null, 0);
}

public sealed record GamePreferenceBackup(
    string ExecutablePath,
    GamePreferenceRegistryValue GpuPreference,
    GamePreferenceRegistryValue CompatibilityFlags);

public interface IGamePreferenceStore
{
    GamePreferenceRegistryValue Read(string key, string executablePath);
    void Write(string key, string executablePath, GamePreferenceRegistryValue value);
}

/// <summary>Journals per-game registry preferences before mutation and restores them after the launcher session or next app start.</summary>
public sealed class GamePreferenceRestoreService(
    IGamePreferenceStore store,
    IDictionary<string, GamePreferenceBackup> pending,
    Action persist,
    ChangeRecorder? recorder = null)
{
    public const string GpuPreferenceKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string CompatibilityFlagsKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

    private readonly object _gate = new();

    public void ApplyTemporarily(string executablePath, Action apply)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentNullException.ThrowIfNull(apply);

        lock (_gate)
        {
            if (pending.ContainsKey(executablePath))
                throw new InvalidOperationException("Este executável já possui uma sessão temporária de preferências.");

            var backup = new GamePreferenceBackup(
                executablePath,
                store.Read(GpuPreferenceKey, executablePath),
                store.Read(CompatibilityFlagsKey, executablePath));
            pending.Add(executablePath, backup);
            try { persist(); }
            catch
            {
                pending.Remove(executablePath);
                throw;
            }

            try { Journaled(backup, restoring: false, apply); }
            catch (Exception applyError)
            {
                try { RestoreCore(executablePath); }
                catch (Exception restoreError) { throw new AggregateException("A aplicação falhou e a restauração ficou pendente.", applyError, restoreError); }
                throw;
            }
        }
    }

    public IReadOnlyList<string> RestoreAll()
    {
        lock (_gate)
        {
            var failures = new List<string>();
            foreach (var executablePath in pending.Keys.ToArray())
            {
                try { RestoreCore(executablePath); }
                catch (Exception ex) { failures.Add($"{executablePath}: {ex.Message}"); }
            }
            return failures;
        }
    }

    private void RestoreCore(string executablePath)
    {
        if (!pending.TryGetValue(executablePath, out var backup)) return;

        Journaled(backup, restoring: true, () =>
        {
            store.Write(GpuPreferenceKey, executablePath, backup.GpuPreference);
            store.Write(CompatibilityFlagsKey, executablePath, backup.CompatibilityFlags);
        });
        pending.Remove(executablePath);
        try { persist(); }
        catch
        {
            pending[executablePath] = backup;
            throw;
        }
    }

    /// <summary>As duas preferências do executável passam pelo diário de alterações, com o valor do backup como original.</summary>
    private void Journaled(GamePreferenceBackup backup, bool restoring, Action action)
    {
        var journal = recorder ?? ChangeRecorder.Ambient;
        if (journal is null)
        {
            action();
            return;
        }
        var changes = new[]
        {
            new PlannedChange("game-preferences", "Preferência de GPU do jogo",
                GamePreferenceStateAccessor.TargetFor(GpuPreferenceKey, backup.ExecutablePath),
                GamePreferenceStateAccessor.ValueOf(backup.GpuPreference)),
            new PlannedChange("game-preferences", "Otimizações de tela cheia do jogo",
                GamePreferenceStateAccessor.TargetFor(CompatibilityFlagsKey, backup.ExecutablePath),
                GamePreferenceStateAccessor.ValueOf(backup.CompatibilityFlags)),
        };
        journal.Run(changes, action, new GamePreferenceStateAccessor(store), restoring);
    }
}
