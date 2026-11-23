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
    Action persist)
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

            try { apply(); }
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

        store.Write(GpuPreferenceKey, executablePath, backup.GpuPreference);
        store.Write(CompatibilityFlagsKey, executablePath, backup.CompatibilityFlags);
        pending.Remove(executablePath);
        try { persist(); }
        catch
        {
            pending[executablePath] = backup;
            throw;
        }
    }
}
