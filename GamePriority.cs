using System.Diagnostics;
using System.IO;

namespace HIDRA;

public enum GamePriorityOutcome { Raised, Lowered, Kept, Denied }

/// <summary>A mesma regra de hardware vale para a configuração por executável e para a partida.</summary>
public static class GamePriority
{
    private const long GiB = 1024L * 1024 * 1024;

    // CPU lógica disponível e RAM total utilizável. Não classificar o PC pela carga momentânea.
    // Quando a leitura falha (zero), também não elevar.
    public static bool Preserve(long ramBytes, int logicalProcessors) =>
        ramBytes <= 4 * GiB || logicalProcessors <= 2 || (ramBytes <= 8 * GiB && logicalProcessors <= 4);

    public static ProcessPriorityClass? Target(ProcessPriorityClass current, bool preserve) => current switch
    {
        ProcessPriorityClass.RealTime => ProcessPriorityClass.High,
        ProcessPriorityClass.Normal or ProcessPriorityClass.BelowNormal or ProcessPriorityClass.Idle when !preserve
            => ProcessPriorityClass.AboveNormal,
        _ => null,
    };

    /// <summary>
    /// Aplicativo que continua aberto durante a partida (dono, 25 Dez 2026): desce um nível. O Spotify vai direto ao mínimo.
    /// Nulo = já está no mínimo.
    /// </summary>
    public static ProcessPriorityClass? BackgroundTarget(ProcessPriorityClass current, bool music) => current switch
    {
        ProcessPriorityClass.Idle => null,
        _ when music => ProcessPriorityClass.Idle,
        ProcessPriorityClass.RealTime => ProcessPriorityClass.High,
        ProcessPriorityClass.High => ProcessPriorityClass.AboveNormal,
        ProcessPriorityClass.AboveNormal => ProcessPriorityClass.Normal,
        ProcessPriorityClass.Normal => ProcessPriorityClass.BelowNormal,
        ProcessPriorityClass.BelowNormal => ProcessPriorityClass.Idle,
        _ => null,
    };

    public static string Preview(bool preserve) => preserve
        ? "Prioridade preservada neste PC. Tempo real passa para Alta."
        : "Prioridade normal ou inferior passa para Acima do normal. Tempo real passa para Alta.";

    public static string Describe(IReadOnlyCollection<GamePriorityOutcome> changes, bool preserve)
    {
        if (changes.Count == 0) return Preview(preserve);
        var lines = new List<string>();
        if (changes.Contains(GamePriorityOutcome.Lowered)) lines.Add("Prioridade reduzida de Tempo real para Alta.");
        if (changes.Contains(GamePriorityOutcome.Raised)) lines.Add("Prioridade do jogo ajustada para Acima do normal.");
        if (changes.Contains(GamePriorityOutcome.Denied)) lines.Add("Não foi possível ajustar a prioridade de todos os processos do jogo.");
        if (lines.Count == 0) lines.Add("Prioridade do jogo mantida.");
        return string.Join(" ", lines.Select(Loc.T));
    }
}

/// <summary>Reaproveita a lista de processos do monitor de um minuto, inclusive após abrir o launcher.</summary>
internal sealed class GamePrioritySession
{
    private readonly HashSet<string> _paths;
    private readonly bool _preserve;
    private readonly int _session;
    private readonly Dictionary<(int Pid, DateTime Start), GamePriorityOutcome> _results = new();

    public GamePrioritySession(IEnumerable<string> executables, bool preserve, int session)
    {
        _paths = executables.Where(Path.IsPathFullyQualified).Select(GameModeCatalog.CleanPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _preserve = preserve;
        _session = session;
    }

    public string Summary => GamePriority.Describe(_results.Values, _preserve);

    public bool Observe(IEnumerable<ProcessSnapshot> processes,
        Func<ProcessSnapshot, bool, GamePriorityOutcome>? apply = null)
    {
        bool changed = false;
        foreach (var p in processes)
        {
            if (_session < 0 || p.SessionId != _session || p.Owner != ProcessOwner.CurrentUser ||
                p.StartTimeUtc is not { } start || string.IsNullOrEmpty(p.ExePath) ||
                !_paths.Contains(GameModeCatalog.CleanPath(p.ExePath))) continue;
            var key = (p.Pid, start);
            bool seen = _results.TryGetValue(key, out var previous);
            if (seen && previous is GamePriorityOutcome.Lowered or GamePriorityOutcome.Denied) continue;
            // Depois da primeira leitura, só corrigir se o jogo passar para Tempo real por conta própria.
            var result = (apply ?? Apply)(p, _preserve || seen);
            if (seen && result == GamePriorityOutcome.Kept) continue;
            _results[key] = result;
            changed = true;
        }
        return changed;
    }

    private static GamePriorityOutcome Apply(ProcessSnapshot expected, bool preserve)
    {
        try
        {
            using var process = Process.GetProcessById(expected.Pid);
            if (process.StartTime.ToUniversalTime() != expected.StartTimeUtc || process.SessionId != expected.SessionId)
                return GamePriorityOutcome.Denied;
            if (GamePriority.Target(process.PriorityClass, preserve) is not { } target)
                return GamePriorityOutcome.Kept;
            process.PriorityClass = target;
            process.Refresh();
            if (process.PriorityClass != target) return GamePriorityOutcome.Denied;
            return target == ProcessPriorityClass.High ? GamePriorityOutcome.Lowered : GamePriorityOutcome.Raised;
        }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception
            or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            return GamePriorityOutcome.Denied;
        }
    }
}

/// <summary>
/// Baixa a prioridade dos aplicativos comuns que ficaram abertos com o jogo: conversa, navegador, música e nuvem.
/// Lista de permissão: Windows, drivers, anti-cheat, OBS, launchers e o próprio jogo nunca entram. Cada processo é
/// ajustado uma única vez; o nível original volta quando o aplicativo é reaberto.
/// </summary>
internal sealed class BackgroundPrioritySession
{
    private static readonly string[] Groups = { "comunicador", "navegador", "segundo-plano" };
    private readonly HashSet<string> _gamePaths;
    private readonly string? _gameDirectory;
    private readonly int _session;
    private readonly HashSet<(int Pid, DateTime Start)> _done = new();

    public BackgroundPrioritySession(IEnumerable<string> gameExecutables, string? gameDirectory, int session)
    {
        _gamePaths = gameExecutables.Where(Path.IsPathFullyQualified).Select(GameModeCatalog.CleanPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _gameDirectory = gameDirectory;
        _session = session;
    }

    public static bool IsMusic(ProcessSnapshot p) => GameModeCatalog.Normalize(p.Name) == "spotify";

    public bool Eligible(ProcessSnapshot p)
    {
        if (_session < 0 || p.SessionId != _session || p.Owner != ProcessOwner.CurrentUser ||
            p.StartTimeUtc is null || string.IsNullOrEmpty(p.ExePath)) return false;
        var path = GameModeCatalog.CleanPath(p.ExePath);
        if (_gamePaths.Contains(path) || GameModeCatalog.IsUnder(path, _gameDirectory)) return false;
        var name = GameModeCatalog.Normalize(p.Name);
        if (GameModeCatalog.FileNameOf(path) != name || GameModeCatalog.ProtectedGroupOf(name, path) is not null) return false;
        return GameModeCatalog.Communicators.Matches(name, path) ||
               GameModeCatalog.ClosableGroupOf(name, path, true) is { } group && Groups.Contains(group.Id);
    }

    public void Observe(IEnumerable<ProcessSnapshot> processes, Action<ProcessSnapshot, bool>? apply = null)
    {
        foreach (var p in processes)
            if (Eligible(p) && _done.Add((p.Pid, p.StartTimeUtc!.Value))) (apply ?? Apply)(p, IsMusic(p));
    }

    private static void Apply(ProcessSnapshot expected, bool music)
    {
        try
        {
            using var process = Process.GetProcessById(expected.Pid);
            if (process.StartTime.ToUniversalTime() != expected.StartTimeUtc || process.SessionId != expected.SessionId) return;
            if (GamePriority.BackgroundTarget(process.PriorityClass, music) is { } target) process.PriorityClass = target;
        }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception
            or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            // O aplicativo fechou ou recusou: fica como estava.
        }
    }
}
