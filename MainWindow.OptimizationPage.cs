using System.Windows;

namespace ResetExplode;

public partial class MainWindow
{
    private OptimizationTestSession _optimizationTestSession = new();

    private bool IsOptimizationTestMode => _optimizationTestSession.IsEnabled;
    private bool AnySystemOperationInProgress => OptimizationPageState.AnyOperationInProgress(
        _workflowOperationRunning, _dnsBusy, _cleanBusy);

    private void RefreshTestModeIsolation()
    {
        foreach (var page in ContentPages)
        {
            bool allow = _optimizationTestSession.AllowsPageInteraction(ReferenceEquals(page, PageOptimize));
            // Página rolável: bloqueia só o conteúdo. Um ScrollViewer desabilitado não responde
            // à roda do mouse, e a página "somente visualização" precisa continuar rolando.
            if (page is System.Windows.Controls.ScrollViewer { Content: UIElement content } viewer)
            {
                viewer.IsEnabled = true;
                content.IsEnabled = allow;
            }
            else page.IsEnabled = allow;
        }
    }

    private void OptimizationTestMode_Click(object sender, RoutedEventArgs e)
    {
        if (!_optimizationTestSession.CanToggleMode(AnySystemOperationInProgress)) return;

        if (IsOptimizationTestMode)
        {
            _optimizationTestSession = _optimizationTestSession.Disable();
            WorkflowAnimationPanel.Visibility = Visibility.Collapsed;
            foreach (var tweak in _tweaks)
            {
                try { tweak.Refresh(); tweak.Status = ""; }
                catch (Exception ex) { tweak.Status = "Não foi possível reler: " + ex.Message; }
            }
            OptResult.Text = "";
        }
        else
        {
            _optimizationTestSession = _optimizationTestSession.Enable();
            WorkflowAnimationPanel.Visibility = Visibility.Collapsed;
        }

        RefreshTestModeIsolation();
        RefreshWorkflow();
    }

    private void RefreshOptimizationPageState()
    {
        var lifecycle = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
        var state = OptimizationPageState.From(
            IsOptimizationTestMode ? lifecycle : StageLifecycle(),
            DateTimeOffset.UtcNow,
            testModeEnabled: IsOptimizationTestMode,
            testModeCompleted: _optimizationTestSession.IsCompleted,
            preparationInProgress: AnySystemOperationInProgress,
            canFinish: IsOptimizationTestMode && _optimizationTestSession.CanFinish,
            workflowActionInProgress: AnySystemOperationInProgress,
            currentBootId: IsOptimizationTestMode ? null : ReadWorkflowBoot());

        // Um botão por vez: Preparar, reinício, Otimizar, reinício, Modo de Jogo.
        BtnWorkflowPrepare.Visibility = state.ShowPrepareButton ? Visibility.Visible : Visibility.Collapsed;
        BtnWorkflowFinish.Visibility = state.ShowFinishButton ? Visibility.Visible : Visibility.Collapsed;
        BtnOptimize.IsEnabled = state.CanActivateGameMode;

        OptimizationNavLabel.Text = state.NavigationLabel;
        OptimizationSetupPanel.Visibility = state.ShowGameMode ? Visibility.Collapsed : Visibility.Visible;
        GameModePanel.Visibility = state.ShowGameMode ? Visibility.Visible : Visibility.Collapsed;
        GameModeStateBadge.Text = IsOptimizationTestMode
            ? "PRÉVIA · NENHUMA ALTERAÇÃO REAL"
            : state.CanActivateGameMode
                ? "OTIMIZAÇÃO VÁLIDA · MODO DE JOGO DISPONÍVEL"
                : "MODO DE JOGO JÁ USADO · REINICIE O PC PARA ATIVAR DE NOVO";

        BtnOptimizationTestMode.Content = IsOptimizationTestMode ? "SAIR DO MODO TESTE" : "ATIVAR MODO TESTE";
        BtnOptimizationTestMode.IsEnabled = _optimizationTestSession.CanToggleMode(AnySystemOperationInProgress);
        OptimizationTestModeBanner.BorderThickness = IsOptimizationTestMode ? new Thickness(2) : new Thickness(1);
        OptimizationTestModeStatus.Text = !IsOptimizationTestMode
            ? "Veja o fluxo completo sem reiniciar e sem alterar o Windows."
            : _optimizationTestSession.IsCompleted
                ? "MODO TESTE ATIVO · visual do Modo de Jogo liberado"
                : _optimizationTestSession.IsPrepared
                    ? "MODO TESTE ATIVO · preparação simulada; etapa 2 liberada"
                    : "MODO TESTE ATIVO · nenhuma alteração real será executada";

        WorkflowSequenceTitle.Text = IsOptimizationTestMode
            ? "Preparação simulada → aplicação simulada → visual completo"
            : "Preparação → reinicialização → ajustes verificados";
        WorkflowDescription.Text = IsOptimizationTestMode
            ? "Use os dois botões para conhecer o fluxo. Não haverá reinicialização, escrita no Registro, limpeza de memória ou fechamento de programas. As outras abas ficam somente para visualização."
            : "Preparar PC aplica seis ajustes reversíveis do Windows e salva o estado anterior. Após reiniciar, Aplicar/Otimizar verifica e conclui a segunda etapa. Defender, UAC, Integridade de Memória e Windows Update não são alterados.";
        BtnWorkflowPrepare.Content = IsOptimizationTestMode ? "1 · SIMULAR PREPARAÇÃO" : "1 · PREPARAR PC";
        BtnWorkflowFinish.Content = IsOptimizationTestMode ? "2 · SIMULAR APLICAÇÃO" : "2 · OTIMIZAR";
        BtnOptimize.Content = IsOptimizationTestMode ? "SIMULAR PREPARAÇÃO" : "PREPARAR PARA JOGAR";
        BtnRestoreTweaks.Content = IsOptimizationTestMode ? "RESTAURAR SIMULAÇÃO" : "RESTAURAR ORIGINAIS";
        GamePrepareDescription.Text = IsOptimizationTestMode
            ? "Simula a limpeza de memória e o fechamento dos programas selecionados. Nenhum processo ou memória será alterado."
            : "Um clique: limpa a memória em espera e fecha os programas marcados na lista abaixo. Use antes de abrir um jogo.";
        GameTweaksDescription.Text = IsOptimizationTestMode
            ? "Os interruptores mudam somente a prévia visual. Nenhum valor do Windows ou do Registro será escrito."
            : "O interruptor mostra o estado atual e aplica na hora. O valor original é guardado na primeira alteração. Não mexemos em segurança (Defender, Integridade de Memória, UAC, Windows Update).";

        OptimizePageTitle.Text = state.ShowGameMode
            ? IsOptimizationTestMode ? "MODO DE JOGO · TESTE" : "MODO DE JOGO"
            : "OTIMIZAR";
        OptimizePageSubtitle.Text = IsOptimizationTestMode
            ? state.ShowGameMode
                ? "Prévia segura: experimente os controles sem alterar o PC"
                : "Prévia segura: percorra as etapas sem reiniciar ou aplicar ajustes"
            : state.ShowGameMode && lifecycle.CompletedAtUtc is { } completed
                ? $"Prepare o PC para jogar · otimização válida até {completed.AddDays(7).ToLocalTime():dd/MM/yyyy HH:mm}"
                : "Prepare, reinicie, otimize, reinicie: depois é só o Modo de Jogo";
        RefreshDnsControls();
        RefreshCleanControls();
    }
}
