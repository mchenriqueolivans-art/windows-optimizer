using System.Management;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// Painel flutuante do BitLocker (pedido do dono, 11 Dez 2026): depois do RESOLVER, mostra quanto falta para o disco
/// ficar descriptografado, lido do próprio Windows (Win32_EncryptableVolume.GetConversionStatus) a cada 3 s.
/// A leitura só roda com o painel à vista; fechar não interrompe nada, o Windows continua sozinho.
/// </summary>
public sealed class BitLockerProgressWindow : Window
{
    private readonly string _drive;
    private readonly bool _simulated;
    private readonly DispatcherTimer _poll;
    private readonly TextBlock _percent, _status;
    private readonly ScaleTransform _barScale = new(0, 1);
    private double _simulatedLeft = 100;
    private bool _reading;

    public BitLockerProgressWindow(Window owner, string drive, bool simulated)
    {
        _drive = drive;
        _simulated = simulated;
        T Res<T>(string key) => (T)Application.Current.FindResource(key);

        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        Title = "BitLocker"; UseLayoutRounding = true; Topmost = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI, Yu Gothic UI, Malgun Gothic"); FontSize = 13;
        if (owner is { IsLoaded: true }) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var green = Color.FromRgb(0x10, 0xB9, 0x81);
        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = Loc.T("DESLIGANDO O BITLOCKER"), FontSize = 11, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99)), HorizontalAlignment = HorizontalAlignment.Center,
        });
        _percent = new TextBlock
        {
            Text = "…", FontFamily = Res<FontFamily>("Display"), FontSize = 64, FontWeight = FontWeights.Bold,
            Foreground = Res<Brush>("Fg"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
            Effect = new DropShadowEffect { Color = green, BlurRadius = 26, ShadowDepth = 0, Opacity = 0.7 },
        };
        body.Children.Add(_percent);
        body.Children.Add(new TextBlock
        {
            Text = Loc.T("faltam para o disco C: ficar livre da criptografia"), Foreground = Res<Brush>("Muted"),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, 18),
        });

        // Barra: trilho escuro + preenchimento verde que cresce conforme descriptografa.
        var track = new Grid { Height = 12, Margin = new Thickness(0, 0, 0, 10) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)) });
        var fill = new Border
        {
            CornerRadius = new CornerRadius(6), RenderTransform = _barScale,
            Background = new LinearGradientBrush(Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0x6E, 0xE7, 0xB7), 0),
            Effect = new DropShadowEffect { Color = green, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.8 },
        };
        track.Children.Add(fill);
        body.Children.Add(track);

        _status = new TextBlock
        {
            Text = Loc.T("Lendo o disco…"), Foreground = Res<Brush>("Muted"), FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18),
        };
        body.Children.Add(_status);

        body.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 20),
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0x10, 0xB9, 0x81)),
            Child = new TextBlock
            {
                Text = Loc.T("Pois é, meu nobre: essa demora toda é o trabalho que o BitLocker fazia em cada leitura e gravação do seu PC."),
                Foreground = Res<Brush>("Fg"), FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
            },
        });

        var close = new Button { Content = Loc.T("FECHAR"), Style = Res<Style>("OutlineButton"), HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 140, IsCancel = true };
        close.Click += (_, _) => Close();
        body.Children.Add(close);
        body.Children.Add(new TextBlock
        {
            Text = Loc.T("Pode fechar: o Windows continua sozinho, mesmo com o PC em uso."), Foreground = Res<Brush>("Muted"), FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0),
        });

        var root = new Grid { Margin = new Thickness(28) };
        root.Children.Add(new Border { Margin = new Thickness(-22), CornerRadius = new CornerRadius(48), Opacity = 0.4, IsHitTestVisible = false, Background = Res<Brush>("VioletGlow") });
        root.Children.Add(new Border { CornerRadius = new CornerRadius(22), Width = 460, Background = Brushes.White });
        root.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(22), Width = 460, BorderThickness = new Thickness(1), Padding = new Thickness(30, 26, 30, 22),
            Background = Res<Brush>("GlassRaised"), BorderBrush = Res<Brush>("GlassRaisedEdge"), Child = body,
        });
        Content = root;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(simulated ? 0.4 : 3) };
        _poll.Tick += async (_, _) => await ReadAsync();
        // Só lê com o painel à vista (o HIDRA não gasta nada escondido).
        IsVisibleChanged += (_, _) => SyncPoll();
        StateChanged += (_, _) => SyncPoll();
        Loaded += async (_, _) => { Entrance.Play(root, 10, 200); SyncPoll(); await ReadAsync(); };
        Closed += (_, _) => _poll.Stop();
    }

    private void SyncPoll()
    {
        if (IsVisible && WindowState != WindowState.Minimized) _poll.Start(); else _poll.Stop();
    }

    private async Task ReadAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            double? left;
            if (_simulated) { _simulatedLeft = Math.Max(0, _simulatedLeft - 1.7); left = _simulatedLeft; }
            else left = await Task.Run(() => EncryptedPercent(_drive));
            Show(left);
        }
        finally { _reading = false; }
    }

    private void Show(double? left)
    {
        if (left is not { } value)
        {
            _percent.Text = "—";
            _status.Text = Loc.T("Indisponível: o Windows não informou o andamento.");
            return;
        }
        var shown = Math.Round(value, value < 10 ? 1 : 0);
        _percent.Text = shown.ToString(shown % 1 == 0 ? "0" : "0.0") + "%";
        _barScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(Math.Clamp(1 - value / 100, 0, 1), TimeSpan.FromMilliseconds(600)) { EasingFunction = new CubicEase() });
        _status.Text = value <= 0
            ? Loc.T("Pronto: o disco C: não tem mais BitLocker.")
            : Loc.T("Descriptografando…") + " " + Math.Round(100 - value) + "% " + Loc.T("concluído");
        if (value <= 0) _poll.Stop();
    }

    /// <summary>Quanto do disco ainda está criptografado (0–100), lido do Windows; null se não deu para ler.</summary>
    private static double? EncryptedPercent(string drive)
    {
        try
        {
            var scope = new ManagementScope(@"root\CIMV2\Security\MicrosoftVolumeEncryption");
            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery($"SELECT * FROM Win32_EncryptableVolume WHERE DriveLetter = '{drive.TrimEnd('\\')}'"));
            foreach (ManagementObject volume in searcher.Get())
                using (volume)
                {
                    using var result = volume.InvokeMethod("GetConversionStatus", null, null);
                    if (result?["EncryptionPercentage"] is { } pct) return Convert.ToDouble(pct);
                }
        }
        catch (Exception) { /* sem permissão ou sem BitLocker: indisponível */ }
        return null;
    }
}
