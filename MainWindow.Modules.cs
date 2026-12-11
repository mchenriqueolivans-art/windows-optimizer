using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// Botão azul OTIMIZAR AGORA: abre os 2 módulos (1 · PREPARAR e 2 · OTIMIZAR) por cima da janela.
/// A trava é a mesma da página Otimizações (<see cref="OptimizationPageState.ButtonsWhile"/>): um liberado por vez,
/// o 2 só depois do reinício, o Modo de Jogo só depois do 2º reinício. O clique num módulo liberado leva à página
/// Otimizações e chama o mesmo handler do cartão de lá (com ADM, confirmação e animação). Aqui nada é aplicado.
///
/// Menu: "Otimizações" e "Modo Gamer" usam a mesma página (o núcleo animado é o mesmo); muda só o que aparece embaixo.
/// </summary>
public partial class MainWindow
{
    /// <summary>true = visão Modo Gamer (só o Modo de Jogo); false = visão Otimizações (cartões 1 e 2).</summary>
    private bool _gameView;
    private bool _modulesKeysHooked;

    /// <summary>Pedido do dono (3 Dez 2026): OTIMIZAR AGORA leva direto à página Otimizações, sem a janela "Escolha a etapa".</summary>
    private async void DashOptimize_Click(object sender, RoutedEventArgs e)
    {
        // Com versão nova o botão é ATUALIZAR AGORA (MainWindow.Update); as etapas seguem no menu Otimizações.
        if (_updateRunning) return;
        if (_updateOffer is not null)
        {
            try { await StartUpdateAsync(); }
            catch (Exception ex) { App.ReportUnexpected(ex, "Atualização"); }
            return;
        }
        OpenOptimizeView(game: false);
    }

    // ---------------- Modo Gamer bloqueado: aviso no meio da tela em vez da página ----------------

    /// <summary>Cartão Modo de Jogo do menu: abre a janela no meio da tela (sem aba própria), o que falta ou o resultado.</summary>
    private void SideGameMode_Click(object sender, RoutedEventArgs e) => OpenGameMode();

    private bool _gameLockKeysHooked;

    private void ShowGameLock()
    {
        if (_gameLock is not { } reason) return;
        GameLockTitle.Text = reason.Title;
        GameLockText.Text = reason.Text;
        PaintUnlockSteps(GameLockSteps, _unlockSteps);
        if (!_gameLockKeysHooked)
        {
            _gameLockKeysHooked = true;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && GameLockSheet.Visibility == Visibility.Visible)
                {
                    CloseGameLock();
                    e.Handled = true;
                }
            };
        }
        GameLockSheet.Visibility = Visibility.Visible;
        if (IsLoaded) Entrance.Play(GameLockCard);
        Dispatcher.BeginInvoke(new Action(() => GameLockGo.Focus()), DispatcherPriority.Input);
    }

    private void CloseGameLock() => GameLockSheet.Visibility = Visibility.Collapsed;
    private void GameLockBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseGameLock();
    private void GameLockClose_Click(object sender, RoutedEventArgs e) => CloseGameLock();

    private void GameLockGo_Click(object sender, RoutedEventArgs e)
    {
        CloseGameLock();
        OpenOptimizeView(game: false);
    }

    private void OpenModules()
    {
        var state = CurrentPageState();
        var buttons = state.ButtonsWhile(_runningStage);
        // Uma etapa já está rodando: mostra o andamento em vez dos módulos.
        if (buttons.RunningAction != StageAction.None)
        {
            if (buttons.RunningAction != StageAction.GameMode) OpenOptimizeView(game: false);
            return;
        }

        if (!_modulesKeysHooked)
        {
            _modulesKeysHooked = true;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && ModulesSheet.Visibility == Visibility.Visible)
                {
                    CloseModules();
                    e.Handled = true;
                }
            };
        }

        PaintModules(state, buttons);
        ModulesSheet.Visibility = Visibility.Visible;
        if (IsLoaded) Entrance.Play(ModulesCard);
        Dispatcher.BeginInvoke(new Action(() =>
            (ModulePrepare.IsEnabled ? ModulePrepare : ModuleFinish.IsEnabled ? ModuleFinish
                : ModulesGameMode.IsVisible ? ModulesGameMode : ModulesClose).Focus()), DispatcherPriority.Input);
    }

    private void CloseModules() => ModulesSheet.Visibility = Visibility.Collapsed;

    /// <summary>Os dois módulos com a trava de agora, a linha de estado e, na janela de 10 dias, o atalho para o Modo Gamer.</summary>
    private void PaintModules(OptimizationPageState state, StageButtons buttons)
    {
        PaintStageButton(ModulePrepare, buttons.Prepare);
        PaintStageButton(ModuleFinish, buttons.Finish);
        var retry = state.FinishFailedItems > 0 && buttons.Finish == StageButtonState.Available;
        ModuleFinishRetry.Text = retry ? (state.FinishFailedItems == 1 ? "1 FALHOU" : $"{state.FinishFailedItems} FALHARAM") : "";
        ModuleFinishRetry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;

        bool gameStage = state.Stage == OptimizationStage.GameMode;
        ModulesGameMode.Visibility = gameStage ? Visibility.Visible : Visibility.Collapsed;

        var line = StageStatusLine(state, buttons);
        if (line.Length == 0)
            line = buttons.AvailableAction switch
            {
                StageAction.Prepare => "Módulo 1 liberado. O 2 libera depois do reinício.",
                StageAction.Finish => "Módulo 2 liberado. Depois dele, o 2º reinício libera o Modo de Jogo.",
                _ => gameStage ? "As 2 etapas estão concluídas." : "",
            };
        ModulesStatus.Text = line;
        ModulesStatus.Visibility = line.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ModulesBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseModules();
    private void ModulesClose_Click(object sender, RoutedEventArgs e) => CloseModules();

    private void ModulePrepare_Click(object sender, RoutedEventArgs e)
    {
        CloseModules();
        OpenOptimizeView(game: false);
        WorkflowPrepare_Click(sender, e);
    }

    private void ModuleFinish_Click(object sender, RoutedEventArgs e)
    {
        CloseModules();
        OpenOptimizeView(game: false);
        WorkflowFinish_Click(sender, e);
    }

    private void ModulesGameMode_Click(object sender, RoutedEventArgs e)
    {
        CloseModules();
        OpenGameMode();
    }

    /// <summary>Abre Otimizações ou Modo Gamer pelo menu (o Checked do item troca a visão e redesenha).</summary>
    private void OpenOptimizeView(bool game)
    {
        var nav = game ? NavGame : NavOptimizeMain;
        if (nav.IsChecked == true) return;
        nav.IsChecked = true;
    }

    /// <summary>Cabeçalho da página conforme a visão. Os cartões são decididos em RefreshOptimizationPageState.</summary>
    private void ApplyOptimizeView()
    {
        if (_gameView)
        {
            OptEyebrow.Text = "MODO GAMER";
            OptTitle.Text = "Modo de Jogo";
            OptSub.Text = $"Ajusta o PC para o jogo escolhido. Libera depois das 2 etapas de Otimizações e do 2º reinício; " +
                          $"a otimização vale {OptimizationLifecycle.GameAccessWindow.TotalDays:0} dias.";
        }
        else
        {
            OptEyebrow.Text = "OTIMIZAÇÕES";
            OptTitle.Text = "Otimizar o PC";
            OptSub.Text = "Duas etapas com um reinício no meio. Tudo é salvo antes e pode ser desfeito em Restauração.";
        }
    }
}
