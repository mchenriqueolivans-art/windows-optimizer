using System.Diagnostics;
using System.IO;

namespace ResetExplode;

public enum GamePriorityOutcome { Raised, KeptHigher, Denied }

public sealed record GamePriorityChange(string Process, GamePriorityOutcome Outcome);

/// <summary>
/// Prioridade do jogo no Modo de Jogo (pedido do dono, 3 Dez 2026): Normal (ou abaixo) sobe para Acima do normal;
/// Acima do normal, Alta (ex.: a da etapa 2) ou Tempo real ficam como estão. Só o processo em execução: nada é gravado
/// no Windows e tudo volta ao normal quando o jogo fecha.
/// </summary>
public static class GamePriority
{
    /// <summary>Nova prioridade, ou nulo quando já está em Acima do normal ou mais alta. Puro.</summary>
    public static ProcessPriorityClass? RaiseTo(ProcessPriorityClass current) =>
        current is ProcessPriorityClass.Normal or ProcessPriorityClass.BelowNormal or ProcessPriorityClass.Idle
            ? ProcessPriorityClass.AboveNormal : null;

    /// <summary>Nomes de processo (sem .exe) do pacote do jogo. Puro.</summary>
    public static IReadOnlyList<string> ProcessNames(IEnumerable<string> executables) =>
        executables.Select(path => Path.GetFileNameWithoutExtension(path ?? "")).Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Uma linha para o relatório. Puro.</summary>
    public static string Describe(IReadOnlyList<GamePriorityChange> changes)
    {
        if (changes.Count == 0) return "Quando o jogo abrir, a prioridade sobe para Acima do normal (se estiver Normal).";
        if (changes.Any(change => change.Outcome == GamePriorityOutcome.Raised))
            return "Prioridade do jogo: Normal → Acima do normal.";
        if (changes.All(change => change.Outcome == GamePriorityOutcome.KeptHigher))
            return "Prioridade do jogo já estava alta: mantida.";
        return "O anti-cheat não deixou mudar a prioridade com o jogo aberto. A prioridade alta da etapa 2 vale quando o jogo abre.";
    }

    /// <summary>Aplica nos processos abertos agora que ainda não foram vistos. Nunca lança.</summary>
    public static List<GamePriorityChange> ApplyToRunning(IReadOnlyList<string> processNames, HashSet<int> seen)
    {
        var changes = new List<GamePriorityChange>();
        foreach (var name in processNames)
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { continue; }
            foreach (var process in processes)
                using (process)
                {
                    if (!seen.Add(process.Id)) continue;
                    try
                    {
                        if (RaiseTo(process.PriorityClass) is { } raised)
                        {
                            process.PriorityClass = raised;
                            changes.Add(new(name, GamePriorityOutcome.Raised));
                        }
                        else changes.Add(new(name, GamePriorityOutcome.KeptHigher));
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                    {
                        changes.Add(new(name, GamePriorityOutcome.Denied)); // processo protegido (anti-cheat) ou já fechou
                    }
                }
        }
        return changes;
    }

    /// <summary>
    /// Espera o jogo abrir (até <paramref name="window"/>) e aplica em cada processo do pacote. Termina quando o
    /// executável principal foi visto, ou no fim da janela. Roda fora da interface; <paramref name="report"/> recebe o resultado.
    /// </summary>
    public static async Task WatchAsync(IReadOnlyList<string> processNames, string? mainName, TimeSpan window,
        HashSet<int> seen, List<GamePriorityChange> all, Action<IReadOnlyList<GamePriorityChange>> report, CancellationToken cancel)
    {
        var until = DateTime.UtcNow + window;
        while (DateTime.UtcNow < until && !cancel.IsCancellationRequested)
        {
            var changes = ApplyToRunning(processNames, seen);
            if (changes.Count > 0)
            {
                all.AddRange(changes);
                report(all.ToArray());
            }
            if (mainName is not null && all.Any(change => change.Process.Equals(mainName, StringComparison.OrdinalIgnoreCase))) return;
            try { await Task.Delay(TimeSpan.FromSeconds(3), cancel); }
            catch (OperationCanceledException) { return; }
        }
    }
}
