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
        // Componentes do passo 1.3 (Visual C++, DirectX) têm linhas próprias: são programas instalados que ficam no PC,
        // não ajustes que o Desfazer volta; e o que não deu para instalar não "deixou de servir" (revisão de 5 Dez 2026).
        var settings = outcomes.Where(o => !IsComponent(o)).ToList();
        // Vale o estado FINAL de cada componente: um que já estava (ou acabou de entrar) e sumiu quando o winget instalou
        // outro aparece só como não aplicado, nunca também como "já estava" ou "instalado".
        var components = outcomes.Where(IsComponent).GroupBy(o => o.ItemId, StringComparer.Ordinal).Select(g => g.Last()).ToList();
        var applied = settings.Count(o => o.Kind == ItemOutcomeKind.Applied);
        var installed = components.Count(o => o.Kind == ItemOutcomeKind.Applied);
        var already = settings.Count(o => o.Kind == ItemOutcomeKind.AlreadySet) + components.Count(o => o.Kind == ItemOutcomeKind.AlreadySet);
        var skipped = settings.Where(o => o.Kind == ItemOutcomeKind.Skipped && !string.IsNullOrWhiteSpace(o.Detail)).ToList();
        var notInstalled = components.Where(o => o.Kind == ItemOutcomeKind.Skipped && !string.IsNullOrWhiteSpace(o.Detail)).ToList();
        var final = FinalOutcomes(outcomes);
        var failed = StageVerdict.FailedItems(final);

        var rows = new List<StageReportRow>
        {
            new("Ico.CheckCircle", Count(applied, "Nenhum ajuste precisou ser aplicado.", "1 ajuste aplicado neste PC.", "{0} ajustes aplicados neste PC.")),
        };
        var retries = outcomes.Sum(o => o.Retries);
        if (retries > 0) rows.Add(new("Ico.Refresh", $"{retries} nova(s) tentativa(s) após falha temporária."));
        if (installed > 0)
            rows.Add(new("Ico.Box", simulated
                ? Count(installed, "", "1 componente seria instalado.", "{0} componentes seriam instalados.")
                : Count(installed, "", "1 componente instalado (fica no PC; o Desfazer não remove).",
                    "{0} componentes instalados (ficam no PC; o Desfazer não remove).")));
        if (already > 0)
            rows.Add(new("Ico.ShieldCheck", Count(already, "", "1 já estava no ponto certo (não foi mexido).", "{0} já estavam no ponto certo (não foram mexidos).")));
        if (skipped.Count > 0)
            rows.Add(new("Ico.Info", Count(skipped.Count, "", "1 pulado porque não serve neste PC.", "{0} pulados porque não servem neste PC."),
                Reasons(skipped, translate)));
        if (notInstalled.Count > 0)
            rows.Add(new("Ico.Alert", Count(notInstalled.Count, "", "1 componente não instalado.", "{0} componentes não instalados."),
                Reasons(notInstalled, translate), Warn: true));
        if (failed > 0)
        {
            // Ajuste: o nome. Componente: o nome e o motivo (ex.: sumiu depois de outra instalação).
            var titles = final.Where(o => o.Kind == ItemOutcomeKind.Failed || o.Kind == ItemOutcomeKind.Skipped && string.IsNullOrWhiteSpace(o.Detail))
                .Select(o => IsComponent(o) && !string.IsNullOrWhiteSpace(o.Detail) ? translate(o.Title) + ": " + translate(o.Detail.Trim()) : translate(o.Title))
                .Distinct(StringComparer.Ordinal).ToList();
            rows.Add(new("Ico.Alert", Count(failed, "", "1 item não aplicado.", "{0} itens não aplicados."),
                string.Join("\n", titles.Take(3)) +(titles.Count > 3 ? "\n" + translate(string.Format("e mais {0}", titles.Count - 3)) : ""), Warn: true));
        }
        rows.Add(new("Ico.Clock", Duration(elapsed)));
        rows.Add(new("Ico.History", simulated
            ? "Simulação: nada foi alterado no Windows."
            : "Tudo foi salvo antes: dá para desfazer no Perfil."));

        var title = prepare
            ? simulated ? "Simulação · Etapa 1 concluída" : "Etapa 1 concluída"
            : simulated ? "Simulação · Otimização concluída" : failed > 0 ? "Etapa 2 com pendências" : "Otimização concluída";
        var note = prepare
            ? "Próximo passo: reiniciar o PC para liberar a etapa 2."
            : failed > 0
                ? "Use Tentar de novo para revisar os itens pendentes."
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

    /// <summary>
    /// Os resultados que valem para contar falhas: os ajustes como vieram e só o ÚLTIMO de cada componente (um que sumiu e
    /// foi reinstalado depois no mesmo passo não é falha).
    /// </summary>
    public static IReadOnlyList<ItemOutcome> FinalOutcomes(IReadOnlyList<ItemOutcome> outcomes)
    {
        var last = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < outcomes.Count; i++)
            if (IsComponent(outcomes[i])) last[outcomes[i].ItemId] = i;
        return outcomes.Where((o, i) => !IsComponent(o) || last[o.ItemId] == i).ToList(); // na ordem em que aconteceram
    }

    /// <summary>Um componente do passo 1.3 (Visual C++, DirectX), inclusive o que sumiu depois de outra instalação.</summary>
    private static bool IsComponent(ItemOutcome outcome) =>
        outcome.StepId == "1.3" && TweakCatalog.RuntimePackages.Any(package => package.Id == outcome.ItemId);

    /// <summary>Os motivos mais comuns primeiro (até 3), com a contagem quando repetem.</summary>
    private static string Reasons(IEnumerable<ItemOutcome> outcomes, Func<string, string> translate) =>
        string.Join("\n", outcomes.GroupBy(o => o.Detail.Trim(), StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(3).Select(g => g.Count() > 1 ? $"{translate(g.Key)} ({g.Count()})" : translate(g.Key)));
}
