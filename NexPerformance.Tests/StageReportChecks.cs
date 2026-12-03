using ResetExplode;

/// <summary>Relatório das etapas e Modo de Jogo com algo aberto (3 Dez 2026). Só conta o que os itens devolveram.</summary>
static class StageReportChecks
{
    private static ItemOutcome O(string id, ItemOutcomeKind kind, string detail = "", string? title = null) =>
        new("etapa", id, title ?? id, kind, detail);

    public static void Run(Action<bool, string> check)
    {
        var outcomes = new List<ItemOutcome>
        {
            O("a", ItemOutcomeKind.Applied), O("b", ItemOutcomeKind.Applied), O("c", ItemOutcomeKind.Applied),
            O("d", ItemOutcomeKind.AlreadySet), O("e", ItemOutcomeKind.AlreadySet),
            O("f", ItemOutcomeKind.Skipped, "Notebook: economia de bateria mantida."),
            O("g", ItemOutcomeKind.Skipped, "Notebook: economia de bateria mantida."),
            O("h", ItemOutcomeKind.Skipped, "Recurso do Windows 11."),
            O("i", ItemOutcomeKind.Failed, "Acesso negado.", "Serviço protegido"),
            O("j", ItemOutcomeKind.Skipped, ""), // pulado sem motivo conta como falha (mesma regra do StageVerdict)
        };
        var report = StageReport.Build(prepare: true, outcomes, TimeSpan.FromSeconds(125), simulated: false);
        var text = string.Join("|", report.Rows.Select(r => r.Text));
        check(text.Contains("3 ajustes aplicados neste PC.") && text.Contains("2 já estavam no ponto certo") &&
              text.Contains("3 pulados porque não servem neste PC.") && text.Contains("2 itens não aplicados."),
            "Stage report: counts applied, already set, skipped with a reason and failures exactly as the items returned");
        var skippedRow = report.Rows.First(r => r.Text.StartsWith("3 pulados"));
        check(skippedRow.Detail == "Notebook: economia de bateria mantida. (2)\nRecurso do Windows 11.",
            "Stage report: skip reasons are grouped, most frequent first, with the count");
        check(report.Rows.Single(r => r.Warn).Detail!.Contains("Serviço protegido") && report.Rows.Any(r => r.Text == "Levou 2 min 5 s."),
            "Stage report: failures are flagged with their names; the real elapsed time is shown");
        check(report.Title == "Etapa 1 concluída" && report.Note.Contains("etapa 2") &&
              report.Rows.Any(r => r.Text.Contains("desfazer em Restauração")),
            "Stage report: step 1 says the next step is restarting for step 2 and that everything can be undone");

        var finish = StageReport.Build(prepare: false, new[] { O("a", ItemOutcomeKind.Applied) }, TimeSpan.FromSeconds(40), simulated: false);
        check(finish.Title == "Otimização concluída" && finish.Rows[0].Text == "1 ajuste aplicado neste PC." &&
              finish.Note.Contains("Modo de Jogo") && finish.Rows.Any(r => r.Text == "Levou 40 s.") && !finish.Rows.Any(r => r.Warn),
            "Stage report: step 2 without failures says the Game Mode unlocks after the restart (singular wording)");
        var pending = StageReport.Build(prepare: false, new[] { O("a", ItemOutcomeKind.Failed, "x") }, TimeSpan.FromSeconds(5), simulated: false);
        check(pending.Title == "Etapa 2 com pendências" && pending.Note.Contains("botão 2"),
            "Stage report: step 2 with failures is not called 'concluída' and says to retry");
        var simulated = StageReport.Build(prepare: true, new[] { O("a", ItemOutcomeKind.Applied) }, TimeSpan.FromSeconds(3), simulated: true);
        check(simulated.Title.StartsWith("Simulação") && simulated.Rows.Any(r => r.Text == "Simulação: nada foi alterado no Windows."),
            "Stage report: the test-mode report says it is a simulation and nothing changed");
        var nothing = StageReport.Build(prepare: true, new[] { O("a", ItemOutcomeKind.AlreadySet) }, TimeSpan.Zero, simulated: false);
        check(nothing.Rows[0].Text == "Nenhum ajuste precisou ser aplicado." && nothing.Rows.Any(r => r.Text == "Levou 1 s."),
            "Stage report: a PC already in shape is told so (no fake 'applied' count)");

        var profile = TweakSimulation.Context().Profile;
        check(StageReport.ExpectedMinutes(TweakCatalog.Prepare(profile)) >= 1 && StageReport.ExpectedMinutes(TweakCatalog.Finish(profile)) >= 1,
            "Stage confirm: the expected time comes from the steps' own estimates (at least 1 min)");

        check(GameModePanelText.VideoKept(new[] { "VALORANT", "OBS" }) == "Vídeo não reiniciado: VALORANT, OBS aberto. O resto rodou normal." &&
              GameModePanelText.VideoKeptPreview(new[] { "OBS" }).StartsWith("OBS aberto: o vídeo não reinicia no fim"),
            "Game Mode: with the game, OBS or Riot Client open it runs and only skips the video reset (and says why)");
    }
}
