using System.Windows;
using System.Windows.Controls;

namespace ResetExplode;

/// <summary>
/// Página Otimizar: três botões sempre na tela (1 · PREPARAR, 2 · OTIMIZAR, MODO DE JOGO), um liberado por vez.
/// O estado de cada um vem de <see cref="OptimizationPageState.Buttons"/>; aqui só se desenha.
/// </summary>
public partial class MainWindow
{
    private OptimizationTestSession _optimizationTestSession = new();
    private bool _gameModeRunning;
    /// <summary>Do clique no Modo de Jogo (ou em Trocar jogo) até o fim: escolha, leitura e plano. Trava os botões, não o fechamento.</summary>
    private bool _gameModePlanning;
    /// <summary>Qual dos três botões está rodando (para desenhar "em andamento" no botão certo).</summary>
    private StageAction _runningStage = StageAction.None;

    private bool IsOptimizationTestMode => _optimizationTestSession.IsEnabled;
    private bool AnySystemOperationInProgress => _writingOption || _bitLockerBusy || OptimizationPageState.AnyOperationInProgress(
        _workflowOperationRunning || _gameModeRunning || _gameModePlanning || _updateRunning, _dnsBusy, _cleanBusy);

    /// <summary>Uma etapa que altera o Windows está rodando: fechar a janela agora deixaria tudo pela metade.</summary>
    private bool StepRunning => _writingOption || _workflowOperationRunning || _gameModeRunning || _dnsBusy || _cleanBusy;

    /// <summary>
    /// No modo teste, as páginas que leem ou alteram o PC ficam só para ver. Otimizar (simulada), Visão geral
    /// (só navega) e Conta (o único botão vivo tem ramo de simulação) continuam clicáveis.
    /// </summary>
    private void RefreshTestModeIsolation()
    {
        foreach (var page in ContentPages)
        {
            bool simulated = ReferenceEquals(page, PageOptimize) || ReferenceEquals(page, PageDash) ||
                             ReferenceEquals(page, PageAccount) ||
                             // Diagnóstico só lê (Analisar de novo, Como resolver): pode ser usado no teste (3 Dez 2026).
                             ReferenceEquals(page, PageDiag) || ReferenceEquals(page, PageAntiCheat) ||
                             ReferenceEquals(page, PageMaintenance) ||
                             // Meu PC só lê (atualizar, testar rede, exportar relatório).
                             ReferenceEquals(page, PageMyPc) ||
                             // Teste de Dispositivo só toca som, ouve o microfone e lê o teclado; não muda o Windows (16 Dez 2026).
                             ReferenceEquals(page, PageDevices);
            bool allow = _optimizationTestSession.AllowsPageInteraction(simulated);
            // Página rolável: bloqueia só o conteúdo. Um ScrollViewer desabilitado não responde
            // à roda do mouse, e a página "somente visualização" precisa continuar rolando.
            if (page is ScrollViewer { Content: UIElement content } viewer)
            {
                viewer.IsEnabled = true;
                // A lista permite consultar e filtrar na simulação. Só os interruptores alteram o Windows.
                if (ReferenceEquals(page, PageStartup))
                {
                    StartupList.IsEnabled = allow && !App.StartInOptimizationTestMode;
                }
                else content.IsEnabled = allow;
            }
            else page.IsEnabled = allow;
        }
    }

    /// <summary>
    /// Estado da página agora. Mesmo cálculo de sempre; no modo teste, o Modo de Jogo simulado já usado
    /// fica travado até "reiniciar", como o real.
    /// </summary>
    private OptimizationPageState CurrentPageState()
    {
        if (StagePreview.Requested(IsOptimizationTestMode) is { } preview) return preview;

        var lifecycle = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
        var state = OptimizationPageState.From(
            IsOptimizationTestMode ? lifecycle : StageLifecycle(),
            DateTimeOffset.UtcNow,
            testModeEnabled: IsOptimizationTestMode,
            testModeCompleted: _optimizationTestSession.IsCompleted,
            preparationInProgress: AnySystemOperationInProgress,
            canFinish: IsOptimizationTestMode
                ? _optimizationTestSession.CanFinish
                : _settings.LoadFailure is null && lifecycle.CompletedAtUtc == null &&
                  HasVerifiedPreparationSnapshot(lifecycle) && lifecycle.CanFinish(ReadWorkflowBoot(), DateTimeOffset.UtcNow),
            workflowActionInProgress: AnySystemOperationInProgress,
            workflowPersistenceAvailable: _settings.LoadFailure is null,
            currentBootId: IsOptimizationTestMode ? null : ReadWorkflowBoot());
        return IsOptimizationTestMode && _optimizationTestSession.IsGameModeUsed ? state.WithGameModeUsed() : state;
    }

    /// <summary>Redesenha os três botões, o selo de modo teste e o cartão da Visão geral.</summary>
    private void RefreshOptimizationPageState()
    {
        var state = CurrentPageState();
        var buttons = state.ButtonsWhile(_runningStage);


        PaintStageButton(BtnOptimize, buttons.GameMode);
        // Pedido do dono: Modo de Jogo já usado não mostra "REINICIE O PC" (parecia botão/ação). Vira um selo
        // positivo "ATIVADO" e a legenda abaixo explica que, para usar de novo, é só reiniciar.
        if (buttons.GameMode == StageButtonState.WaitingRestart) BtnOptimize.Tag = "GameModeUsed";
        // Pedido do dono: o Modo de Jogo não divide a linha com os cartões 1 e 2. Visão Otimizações = só 1 e 2;
        // visão Modo Gamer (item do menu) = só o Modo de Jogo, na linha inteira. A trava de cada um não muda.
        BtnOptimize.Visibility = _gameView ? Visibility.Visible : Visibility.Collapsed;
        PaintStageCards(state, buttons);
        var retry = state.FinishFailedItems > 0 && buttons.Finish == StageButtonState.Available;
        FinishRetryNote.Text = retry ? (state.FinishFailedItems == 1 ? "1 FALHOU" : $"{state.FinishFailedItems} FALHARAM") : "";
        FinishRetryNote.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;

        TestModeBadge.Visibility = IsOptimizationTestMode ? Visibility.Visible : Visibility.Collapsed;
        UpdateDashStage(state, buttons);
    }

    /// <summary>O estilo do botão lê a Tag; só o botão liberado aceita clique.</summary>
    private static void PaintStageButton(Button button, StageButtonState state)
    {
        button.Tag = state.ToString();
        button.IsEnabled = state == StageButtonState.Available;
    }

    /// <summary>A única linha de texto da página: curta, e só quando há algo a dizer.</summary>
    private string StageStatusLine(OptimizationPageState state, StageButtons buttons)
    {
        if (buttons.RunningAction != StageAction.None) return "";
        if (state.Stage == OptimizationStage.ClockBehind) return "Ajuste a data e hora do Windows.";
        if (state.FinishFailedItems > 0 && buttons.Finish == StageButtonState.Available)
            return "Use Tentar de novo.";
        if (buttons.Finish == StageButtonState.WaitingRestart) return "Reinicie para liberar a etapa 2 (são 2 reinícios no total).";
        if (buttons.GameMode == StageButtonState.WaitingRestart)
            return state.Stage == OptimizationStage.GameMode
                ? "Modo de Jogo ativo nesta sessão."
                : "Reinicie para liberar o Modo de Jogo.";
        if (buttons.GameMode == StageButtonState.Available && !IsOptimizationTestMode &&
            _settings.OptimizationWorkflow?.CompletedAtUtc is { } completed)
            return $"Otimização válida até {ShortDate.Day(completed.Add(OptimizationLifecycle.GameAccessWindow).ToLocalTime())}.";
        return "";
    }

    /// <summary>A linha da página, com a dica da visão aberta (Otimizações ou Modo Gamer).</summary>
    private string StageStatusLine()
    {
        var state = CurrentPageState();
        var buttons = state.ButtonsWhile(_runningStage);
        var line = StageStatusLine(state, buttons);
        if (buttons.RunningAction != StageAction.None) return line;
        if (_gameView)
            return line.Length == 0 && buttons.GameMode == StageButtonState.Locked
                ? "Libera após otimizar e reiniciar." : line;
        if (state.Stage == OptimizationStage.GameMode)
        {
            var until = !IsOptimizationTestMode && _settings.OptimizationWorkflow?.CompletedAtUtc is { } done
                ? $" e valem até {ShortDate.Day(done.Add(OptimizationLifecycle.GameAccessWindow).ToLocalTime())}" : "";
            return $"As 2 etapas estão concluídas{until}. Ative o Modo de Jogo logo abaixo.";
        }
        return line;
    }

    /// <summary>
    /// Só com <c>--test-mode</c>: <c>--preview-dialog=restart|toast</c> abre o aviso de reinício ou o aviso do canto
    /// para conferência visual. A escolha no aviso de reinício é ignorada (nunca reinicia).
    /// </summary>
    private void ShowPreviewDialogs()
    {
        switch (StagePreview.Dialog(IsOptimizationTestMode))
        {
            case "restart2":
                Dispatcher.BeginInvoke(new Action(() =>
                    ShowCompletion(true, null)));
                break;
            case "restart":
                Dispatcher.BeginInvoke(new Action(() =>
                    new RestartPromptWindow("Etapa 1 concluída. Reinicie para liberar a etapa 2.", celebrateStage: 1) { Owner = this }.ShowDialog()));
                break;
            case "confirm":
                Dispatcher.BeginInvoke(new Action(() => GlassDialog.Ask(this, "Etapa 1 · Preparar",
                    "O estado atual é salvo antes. Tudo pode ser desfeito.", "PREPARAR")));
                break;
            case "toast":
                Toast("Pendrive conectado", "SANDISK (E:) · 28,4 GB livres de 29,8 GB", "");
                break;
        }
    }
}

/// <summary>
/// Só para conferência visual: junto de <c>--test-mode</c>, <c>--preview-stage=wait1|wait2|used|unknown|retry|clock</c>
/// desenha um estado que a simulação não alcança (a simulação nunca pede reinício). Usa a mesma lógica real,
/// com um ciclo fictício em memória; nada é lido nem gravado.
/// </summary>
internal static class StagePreview
{
    private static readonly string? Name = Environment.GetCommandLineArgs()
        .Select(argument => argument.Split('=', 2))
        .Where(parts => parts.Length == 2 && parts[0].Equals("--preview-stage", StringComparison.OrdinalIgnoreCase))
        .Select(parts => parts[1].ToLowerInvariant())
        .FirstOrDefault();

    private static readonly string? DialogName = Environment.GetCommandLineArgs()
        .Select(argument => argument.Split('=', 2))
        .Where(parts => parts.Length == 2 && parts[0].Equals("--preview-dialog", StringComparison.OrdinalIgnoreCase))
        .Select(parts => parts[1].ToLowerInvariant())
        .FirstOrDefault();

    public static string? Dialog(bool testMode) => testMode ? DialogName : null;

    public static OptimizationPageState? Requested(bool testMode)
    {
        if (!testMode || Name is null) return null;
        var now = DateTimeOffset.UtcNow;
        var prepared = new OptimizationLifecycle().Prepare(now.AddMinutes(-20), "boot-1", "preview");
        var completed = prepared.Complete(now.AddMinutes(-10), "boot-2", "preview", verified: true);
        return Name switch
        {
            "game" => OptimizationPageState.From(completed, now, currentBootId: "boot-3"),
            "wait1" => OptimizationPageState.From(prepared, now, currentBootId: "boot-1"),
            "wait2" => OptimizationPageState.From(completed, now, currentBootId: "boot-2"),
            "used" => OptimizationPageState.From(completed.UseGameMode("boot-3", now), now, currentBootId: "boot-3"),
            "unknown" => OptimizationPageState.From(prepared, now, currentBootId: null),
            "retry" => OptimizationPageState.From(prepared.RecordFinishAttempt("preview", 3), now, canFinish: true, currentBootId: "boot-2"),
            "clock" => OptimizationPageState.From(completed, now.AddDays(-1), currentBootId: "boot-3"),
            _ => null,
        };
    }
}
