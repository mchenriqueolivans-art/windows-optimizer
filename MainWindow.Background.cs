using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// Modo leve da janela (<see cref="BackgroundModeRules"/>): minimizada ou na bandeja, para as animações, entra no modo
/// de eficiência do Windows e, depois de alguns segundos, devolve a memória que não está usando. Ao voltar, tudo
/// religa na hora. Os relógios do Dashboard e do Meu PC já paravam sozinhos; aqui entra o resto.
/// </summary>
public partial class MainWindow
{
    private bool _light;
    private Storyboard? _sidePulse;
    private DispatcherTimer? _trimTimer;

    /// <summary>Liga os ganchos do modo leve (fim do construtor).</summary>
    private void InitBackgroundMode()
    {
        ProcessQos.HonorTimerResolution();
        // Notebook: o timer fino só vale na tomada (TimerTuningPlan.ShouldHold).
        SyncPowerSource();
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        IsVisibleChanged += (_, _) => SyncBackgroundMode();
        StateChanged += (_, _) => SyncBackgroundMode();
        Loaded += (_, _) => SyncBackgroundMode();
    }

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.StatusChange) SyncPowerSource();
    }

    private static void SyncPowerSource()
    {
        try { TimerTuning.SetOnBattery(SystemParameters.PowerLineStatus == System.Windows.PowerLineStatus.Offline); }
        catch (Exception) { /* sem leitura da energia: segue como tomada */ }
    }

    /// <summary>Confere se a janela está à vista e se algo está rodando; liga ou desliga o modo leve.</summary>
    private void SyncBackgroundMode()
    {
        bool hidden = !IsVisible, minimized = WindowState == WindowState.Minimized;
        // O cartão do rodapé saiu (Modo de Jogo foi para a aba Otimização): o anel não anima mais à toa.
        SyncSidePulse(SideGameMode.Visibility == Visibility.Visible && BackgroundModeRules.ShouldAnimate(hidden, minimized));

        bool busy = StepRunning || AnySystemOperationInProgress || _mtRunning;
        bool light = BackgroundModeRules.ShouldBeLight(hidden, minimized, busy);
        if (light == _light) return;
        _light = light;
        ProcessQos.SetEco(light);
        if (light)
        {
            if (_trimTimer is null)
            {
                _trimTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = BackgroundModeRules.TrimDelay };
                _trimTimer.Tick += (_, _) =>
                {
                    _trimTimer.Stop();
                    if (_light) ProcessQos.TrimOwnMemory();
                };
            }
            _trimTimer.Stop();
            _trimTimer.Start();
        }
        else _trimTimer?.Stop();
    }

    /// <summary>
    /// O anel que pulsa em volta do botão Modo de Jogo. Antes começava no XAML e girava para sempre, até com a janela
    /// escondida (era o que ainda gastava CPU na bandeja). Agora só existe com a janela à vista.
    /// </summary>
    private void SyncSidePulse(bool run)
    {
        if (SideGamePulse is null) return;
        if (!run)
        {
            if (_sidePulse is null) return;
            _sidePulse.Stop(SideGamePulse);
            _sidePulse.Remove(SideGamePulse);
            _sidePulse = null;
            return;
        }
        if (_sidePulse != null) return;

        var pulse = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(pulse, 30);
        void Add(DoubleAnimation animation, string path)
        {
            Storyboard.SetTarget(animation, SideGamePulse);
            Storyboard.SetTargetProperty(animation, new PropertyPath(path));
            pulse.Children.Add(animation);
        }
        var grow = TimeSpan.FromSeconds(1.6);
        Add(new DoubleAnimation(0.8, 1.22, grow), "RenderTransform.(ScaleTransform.ScaleX)");
        Add(new DoubleAnimation(0.8, 1.22, grow), "RenderTransform.(ScaleTransform.ScaleY)");
        Add(new DoubleAnimation(0.55, 0, grow), "Opacity");
        Add(new DoubleAnimation(0, 0, TimeSpan.FromSeconds(1.4)) { BeginTime = grow }, "Opacity");
        _sidePulse = pulse;
        pulse.Begin(SideGamePulse, isControllable: true);
    }
}
