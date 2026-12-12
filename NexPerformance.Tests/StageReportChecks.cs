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
              report.Rows.Any(r => r.Text.Contains("desfazer em Configurações")),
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

        // Componentes do passo 1.3 (Visual C++, DirectX; 5 Dez 2026): linhas próprias, fora da conta de "ajustes".
        static ItemOutcome C(string id, ItemOutcomeKind kind, string detail = "") => new("1.3", id, id, kind, detail);
        var installedRun = StageReport.Build(prepare: true, new[]
        {
            O("a", ItemOutcomeKind.Applied), C("netfx3", ItemOutcomeKind.Applied),
            C("vcredist-2010-x64", ItemOutcomeKind.Applied, "Instalado."), C("directx", ItemOutcomeKind.Applied, "Instalado."),
            C("vcredist-2005-x86", ItemOutcomeKind.AlreadySet, "Já instalado."),
            new ItemOutcome("etapa", "directx", "directx", ItemOutcomeKind.Applied, ""), // mesmo id fora do 1.3 é ajuste comum
        }, TimeSpan.FromSeconds(30), simulated: false);
        var installedText = installedRun.Rows.Select(r => r.Text).ToArray();
        check(installedText.Contains("3 ajustes aplicados neste PC.") &&
              installedText.Contains("2 componentes instalados (ficam no PC; o Desfazer não remove).") &&
              installedText.Contains("1 já estava no ponto certo (não foi mexido).") && !installedRun.Rows.Any(r => r.Warn),
            "Stage report: installed components get their own row (they stay on the PC) and are not counted as settings");
        var noWinget = StageReport.Build(prepare: true, TweakCatalog.RuntimePackages
            .Select(package => C(package.Id, ItemOutcomeKind.Skipped, "O winget não está disponível neste PC; o componente não foi instalado.")).ToArray(),
            TimeSpan.FromSeconds(2), simulated: false);
        var notInstalledRow = noWinget.Rows.SingleOrDefault(r => r.Text == "13 componentes não instalados.");
        check(notInstalledRow is { Warn: true } && notInstalledRow.Detail == "O winget não está disponível neste PC; o componente não foi instalado. (13)" &&
              !noWinget.Rows.Any(r => r.Text.Contains("não servem")) && !noWinget.Rows.Any(r => r.Text.Contains("itens não aplicados")),
            "Stage report: components winget could not install are flagged as not installed with the reason, never as 'does not apply to this PC'");
        var vanished = StageReport.Build(prepare: true, new[]
        {
            C("vcredist-2005-x64", ItemOutcomeKind.AlreadySet, "Já instalado."), C("vcredist-2005-x86", ItemOutcomeKind.Applied, "Instalado."),
            new ItemOutcome("1.3", "vcredist-2005-x64", "Visual C++ 2005 x64", ItemOutcomeKind.Failed, "Sumiu depois que o winget instalou Visual C++ 2005 x86."),
            new ItemOutcome("1.3", "netfx3", ".NET 3.5", ItemOutcomeKind.Failed, "Acesso negado."), // ajuste: só o nome
        }, TimeSpan.FromSeconds(2), simulated: false);
        check(!vanished.Rows.Any(r => r.Text.Contains("já estava")) && vanished.Rows.Any(r => r.Text == "1 componente instalado (fica no PC; o Desfazer não remove).") &&
              vanished.Rows.Any(r => r.Warn && r.Text == "2 itens não aplicados." &&
                  r.Detail == "Visual C++ 2005 x64: Sumiu depois que o winget instalou Visual C++ 2005 x86.\n.NET 3.5"),
            "Stage report: a component's final state counts and its failure shows the reason; settings keep showing only the name");
        // Ordem inversa: sumiu e foi reinstalado na vez dele no mesmo passo → instalado, sem falha (tela e linha de status).
        var reinstalledOutcomes = new[]
        {
            new ItemOutcome("1.3", "vcredist-2005-x64", "Visual C++ 2005 x64", ItemOutcomeKind.Failed, "Sumiu depois que o winget instalou Visual C++ 2005 x86."),
            C("vcredist-2005-x64", ItemOutcomeKind.Applied, "Instalado."),
        };
        var reinstalled = StageReport.Build(prepare: true, reinstalledOutcomes, TimeSpan.FromSeconds(2), simulated: false);
        check(!reinstalled.Rows.Any(r => r.Warn) && reinstalled.Rows.Any(r => r.Text == "1 componente instalado (fica no PC; o Desfazer não remove).") &&
              StageVerdict.FailedItems(StageReport.FinalOutcomes(reinstalledOutcomes)) == 0 &&
              StageVerdict.FailedItems(StageReport.FinalOutcomes(new[] { O("x", ItemOutcomeKind.Failed, "a"), O("x", ItemOutcomeKind.Applied) })) == 1,
            "Stage report: a component that vanished and was reinstalled later in the same step is not a failure (settings are never collapsed)");
        // Modo de teste: nada foi instalado, então nada "fica no PC".
        var simulatedComponents = StageReport.Build(prepare: true, new[] { C("vcredist-2010-x64", ItemOutcomeKind.Applied, "Instalado."), C("directx", ItemOutcomeKind.Applied, "Instalado.") },
            TimeSpan.FromSeconds(2), simulated: true);
        check(simulatedComponents.Rows.Any(r => r.Text == "2 componentes seriam instalados.") && !simulatedComponents.Rows.Any(r => r.Text.Contains("ficam no PC")),
            "Stage report: in test mode components 'would be installed' (never 'stay on the PC')");

        var profile = TweakSimulation.Context().Profile;
        check(StageReport.ExpectedMinutes(TweakCatalog.Prepare(profile)) >= 1 && StageReport.ExpectedMinutes(TweakCatalog.Finish(profile)) >= 1,
            "Stage confirm: the expected time comes from the steps' own estimates (at least 1 min)");

        check(GameModePanelText.VideoKept(new[] { "VALORANT", "OBS" }) == "Vídeo não reiniciado: VALORANT, OBS aberto. O resto rodou normal." &&
              GameModePanelText.VideoKeptPreview(new[] { "OBS" }).StartsWith("OBS aberto: o vídeo não reinicia no fim"),
            "Game Mode: with the game, OBS or Riot Client open it runs and only skips the video reset (and says why)");
    }
}
