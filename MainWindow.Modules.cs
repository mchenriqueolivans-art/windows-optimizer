using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// Menu: "Otimizações" e "Modo Gamer" usam a mesma página (o núcleo animado é o mesmo); muda só o que aparece embaixo.
/// </summary>
public partial class MainWindow
{
    /// <summary>true = visão Modo Gamer (só o Modo de Jogo); false = visão Otimizações (cartões 1 e 2).</summary>
    private bool _gameView;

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
            OptSub.Text = $"Ajusta o PC para o jogo escolhido. Libera após otimizar e reiniciar. " +
                          $"a otimização vale {OptimizationLifecycle.GameAccessWindow.TotalDays:0} dias.";
        }
        else
        {
            OptEyebrow.Text = IsOptimizationTestMode ? "SIMULAÇÃO" : "HIDRA";
            OptTitle.Text = "Otimização em andamento";
            OptSub.Text = IsOptimizationTestMode ? "Nenhuma alteração será feita no Windows." : "Mantenha o HIDRA aberto até a verificação terminar.";
        }
    }
}
