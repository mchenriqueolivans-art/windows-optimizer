namespace ResetExplode;

/// <summary>Uma linha do relatório de etapa (ícone do tema, texto, detalhe opcional, aviso).</summary>
public sealed record StageReportRow(string Icon, string Text, string? Detail = null, bool Warn = false);

public sealed record StageReportView(string Title, IReadOnlyList<StageReportRow> Rows, string Note);

/// <summary>
/// Relatório do que a etapa fez DE VERDADE neste PC (pedido do dono, 3 Dez 2026: "mais inteligente, perfeito para
/// vender"). Só conta o que os itens devolveram: aplicados, já estavam certos, pulados (com o motivo de cada um) e não
/// aplicados. Nada é estimado nem inventado. Puro e testado.
/// </summary>
public static class StageReport
{
    public static StageReportView Build(bool prepare, IReadOnlyList<ItemOutcome> outcomes, TimeSpan elapsed, bool simulated,
        Func<string, string>? translate = null)
    {
        translate ??= text => text;
        var applied = outcomes.Count(o => o.Kind == ItemOutcomeKind.Applied);
        var already = outcomes.Count(o => o.Kind == ItemOutcomeKind.AlreadySet);
        var skipped = outcomes.Where(o => o.Kind == ItemOutcomeKind.Skipped && !string.IsNullOrWhiteSpace(o.Detail)).ToList();
        var failed = StageVerdict.FailedItems(outcomes);

        var rows = new List<StageReportRow>
        {
            new("Ico.CheckCircle", Count(applied, "Nenhum ajuste precisou ser aplicado.", "1 ajuste aplicado neste PC.", "{0} ajustes aplicados neste PC.")),
        };
        if (already > 0)
            rows.Add(new("Ico.ShieldCheck", Count(already, "", "1 já estava no ponto certo (não foi mexido).", "{0} já estavam no ponto certo (não foram mexidos).")));
        if (skipped.Count > 0)
        {
            var reasons = skipped.GroupBy(o => o.Detail.Trim(), StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Take(3).Select(g => g.Count() > 1 ? $"{translate(g.Key)} ({g.Count()})" : translate(g.Key)).ToList();
            rows.Add(new("Ico.Info", Count(skipped.Count, "", "1 pulado porque não serve neste PC.", "{0} pulados porque não servem neste PC."),
                string.Join("\n", reasons)));
        }
        if (failed > 0)
        {
            var titles = StageVerdict.FailedItemTitles(outcomes);
            rows.Add(new("Ico.Alert", Count(failed, "", "1 item não aplicado.", "{0} itens não aplicados."),
                string.Join("\n", titles.Take(3).Select(translate)) + (titles.Count > 3 ? "\n" + translate(string.Format("e mais {0}", titles.Count - 3)) : ""), Warn: true));
        }
        rows.Add(new("Ico.Clock", Duration(elapsed)));
        rows.Add(new("Ico.History", simulated
            ? "Simulação: nada foi alterado no Windows."
            : "Tudo foi salvo antes: dá para desfazer em Restauração."));

        var title = prepare
            ? simulated ? "Simulação · Etapa 1 concluída" : "Etapa 1 concluída"
            : simulated ? "Simulação · Otimização concluída" : failed > 0 ? "Etapa 2 com pendências" : "Otimização concluída";
        var note = prepare
            ? "Próximo passo: reiniciar o PC para liberar a etapa 2."
            : failed > 0
                ? "Tente de novo no botão 2; se os mesmos itens falharem, dá para concluir assim mesmo."
                : "Próximo passo: reiniciar o PC. Depois do reinício o Modo de Jogo fica liberado.";
        return new StageReportView(title, rows, note);
    }

    /// <summary>"Levou 12 min 5 s" / "Levou 40 s".</summary>
    public static string Duration(TimeSpan elapsed)
    {
        var seconds = Math.Max(1, (int)Math.Round(elapsed.TotalSeconds));
        return seconds < 60 ? string.Format("Levou {0} s.", seconds) : string.Format("Levou {0} min {1} s.", seconds / 60, seconds % 60);
    }

    /// <summary>Tempo esperado de uma etapa (soma do previsto de cada passo), em minutos inteiros, no mínimo 1.</summary>
    public static int ExpectedMinutes(IEnumerable<TweakStep> steps) =>
        Math.Max(1, (int)Math.Ceiling(TimeSpan.FromTicks(steps.Sum(step => step.Expected.Ticks)).TotalMinutes));

    private static string Count(int n, string zero, string one, string many) =>
        n == 0 ? zero : n == 1 ? one : string.Format(many, n);
}
