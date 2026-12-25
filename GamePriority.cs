using System.Diagnostics;
using System.IO;

namespace ResetExplode;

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
