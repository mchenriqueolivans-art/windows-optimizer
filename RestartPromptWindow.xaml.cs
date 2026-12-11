using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ResetExplode;

/// <summary>
/// "Reinício necessário": uma contagem regressiva que reinicia o PC sozinho ao chegar a zero.
/// "Reiniciar agora" reinicia na hora; "Adiar 10 minutos" (ou fechar com X/Esc/Alt+F4) adia dez minutos e o aviso
/// volta com uma nova contagem — então o reinício sempre acontece, só pode ser adiado.
/// </summary>
public partial class RestartPromptWindow : Window
{
    private const int MaxListedApps = 8;

    private readonly DispatcherTimer _countdown;
    private int _secondsLeft = (int)RestartPrompt.AutoRestartDelay.TotalSeconds;

    public RestartChoice Choice { get; private set; } = RestartPrompt.ClosedWithoutChoice;

    public RestartPromptWindow(string message, int celebrateStage = 0)
    {
        InitializeComponent();
        PromptText.Text = message;
        if (celebrateStage is 1 or 2)
        {
            if (celebrateStage == 2)
            {
                HeroTitle.Text = "Seu PC foi otimizado!";
                HeroText.Text = "Agora deixe ele respirar: depois do reinício o Windows se acostuma com as mudanças e você vai notar a diferença nas próximas partidas.";
                HeroNote.Text = "O ganho principal não é só FPS: é fluidez. Menos travadinhas e uma resposta mais direta entre você e o jogo.";
            }
            // Etapa 1: o dragão comemora no topo (flutua, respira e brilha); o cabeçalho pequeno sai.
            Hero.Visibility = Visibility.Visible;
            PromptHeader.Visibility = Visibility.Collapsed;
            // Dragão só na etapa 2 (dono, 11 Dez 2026); na etapa 1 ficam só os textos.
            if (celebrateStage == 2) Loaded += (_, _) => AnimateDragon();
            else Loaded += (_, _) => AnimateSymbol();
        }
        // Lista de programas abertos removida (dono, 11 Dez 2026: "info inútil").
        var apps = new List<string>();
        if (apps.Count == 0)
        {
            PromptAppsBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            var listed = string.Join(", ", apps.Take(MaxListedApps));
            PromptApps.Text = apps.Count > MaxListedApps ? $"{listed} e mais {apps.Count - MaxListedApps}" : listed;
        }
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) => Entrance.Play(Body, 10, 200);

        // Contagem regressiva: a cada segundo atualiza o texto; ao chegar a zero, reinicia sozinho.
        UpdateCountdownText();
        _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdown.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0)
            {
                _countdown.Stop();
                Choice = RestartChoice.RestartNow;
                Close();
                return;
            }
            UpdateCountdownText();
        };
        _countdown.Start();
        Closed += (_, _) => _countdown.Stop();
    }

    private static System.Windows.Media.Imaging.BitmapImage Decoded(string asset, int width)
    {
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri("pack://application:,,,/Assets/" + asset);
        image.DecodePixelWidth = width;
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>Etapa 1: o símbolo do dragão pequeno, entrando com um quique, flutuando e brilhando (a primeira versão).</summary>
    private void AnimateSymbol()
    {
        HeroStage.Width = 220; HeroStage.Height = 180;
        DragonRoot.Width = DragonRoot.Height = 140;
        HeroDragon.Source = Decoded("hidra-simbolo-transparente.png", 280);
        RingAEl.Visibility = RingBEl.Visibility = Shock1.Visibility = Shock2.Visibility = Embers.Visibility = Shine.Visibility = Flash.Visibility = Visibility.Collapsed;
        DragonRoot.OpacityMask = null;
        HeroGlow.Width = HeroGlow.Height = 160;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        DoubleAnimation Loop(double from, double to, double s) => new(from, to, TimeSpan.FromSeconds(s)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
        var pop = new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(650)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
        HeroScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        HeroScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        HeroFloat.BeginAnimation(TranslateTransform.YProperty, Loop(4, -6, 1.6));
        HeroTilt.BeginAnimation(RotateTransform.AngleProperty, Loop(-3, 3, 2.2));
        HeroGlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, Loop(0.85, 1.15, 1.3));
        HeroGlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, Loop(0.85, 1.15, 1.3));
        HeroGlow.BeginAnimation(OpacityProperty, Loop(0.35, 0.75, 1.3));
    }

    private void AnimateDragon()
    {
        var art = Decoded("hidra-dragao-dashboard.png", 880);
        HeroDragon.Source = art;
        ShineMask.ImageSource = art;
        // Janela mais larga para o dragão grande.
        CardBack.Width = Card.Width = 620;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        DoubleAnimation Loop(double from, double to, double seconds) => new(from, to, TimeSpan.FromSeconds(seconds))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
        DoubleAnimation Once(double from, double to, double ms, double delayMs = 0, IEasingFunction? fn = null) =>
            new(from, to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delayMs), EasingFunction = fn };

        // 1) Clarão + dragão se desenhando da esquerda para a direita, crescendo de 1,25 para 1.
        Flash.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                          new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))),
                          new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700)), new QuadraticEase()) },
        });
        RevealA.BeginAnimation(GradientStop.OffsetProperty, Once(0, 1, 1100, 80, new CubicEase { EasingMode = EasingMode.EaseOut }));
        RevealB.BeginAnimation(GradientStop.OffsetProperty, Once(0.05, 1.15, 1100, 80, new CubicEase { EasingMode = EasingMode.EaseOut }));
        var grow = Once(1.25, 1, 1100, 0, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut });
        HeroScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        HeroScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

        // 2) Depois: flutua, balança, respira e o brilho pulsa.
        HeroFloat.BeginAnimation(TranslateTransform.YProperty, Loop(5, -7, 1.8));
        HeroTilt.BeginAnimation(RotateTransform.AngleProperty, Loop(-1.5, 1.5, 2.6));
        HeroShadow.BeginAnimation(DropShadowEffect.OpacityProperty, Loop(0.5, 1, 1.2)); // opacidade: bem mais leve que animar o desfoque
        HeroGlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, Loop(0.9, 1.12, 1.4));
        HeroGlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, Loop(0.9, 1.12, 1.4));
        HeroGlow.BeginAnimation(OpacityProperty, Loop(0.35, 0.8, 1.4));

        // 3) Anéis de energia girando em sentidos opostos.
        RingA.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(14)) { RepeatBehavior = RepeatBehavior.Forever });
        RingB.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(360, 0, TimeSpan.FromSeconds(9)) { RepeatBehavior = RepeatBehavior.Forever });

        // 4) Ondas de choque saindo do centro, uma atrás da outra.
        void Shock(Ellipse ring, ScaleTransform scale, double delay)
        {
            var dur = TimeSpan.FromSeconds(2.4);
            var grow = new DoubleAnimation(0.4, 2.4, dur) { BeginTime = TimeSpan.FromSeconds(delay), RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 0, dur) { BeginTime = TimeSpan.FromSeconds(delay), RepeatBehavior = RepeatBehavior.Forever });
        }
        Shock(Shock1, Shock1Scale, 0.6);
        Shock(Shock2, Shock2Scale, 1.8);

        // 5) Faixa de luz passando pelo corpo a cada 3 s.
        var sweep = TimeSpan.FromSeconds(3);
        ShineMid.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(-0.2, 1.2, TimeSpan.FromSeconds(1.2)) { BeginTime = TimeSpan.FromSeconds(1.2), RepeatBehavior = RepeatBehavior.Forever, Duration = sweep });
        ShineEnd.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(-0.05, 1.35, TimeSpan.FromSeconds(1.2)) { BeginTime = TimeSpan.FromSeconds(1.2), RepeatBehavior = RepeatBehavior.Forever, Duration = sweep });

        // 6) Faíscas verdes subindo pela cena.
        var rnd = new Random(7);
        for (int i = 0; i < 34; i++)
        {
            double size = 4 + rnd.NextDouble() * 6;
            var dot = new Ellipse
            {
                Width = size, Height = size, Opacity = 0,
                // Brilho por gradiente (sem efeito por faísca: bem mais leve para a placa de vídeo).
                Fill = new RadialGradientBrush(i % 3 == 0 ? Color.FromRgb(0xEC, 0xFD, 0xF5) : Color.FromRgb(0x6E, 0xE7, 0xB7), Color.FromArgb(0, 0x10, 0xB9, 0x81)),
            };
            Canvas.SetLeft(dot, 40 + rnd.NextDouble() * 460);
            var move = new TranslateTransform();
            dot.RenderTransform = move;
            Embers.Children.Add(dot);
            var life = TimeSpan.FromSeconds(2.2 + rnd.NextDouble() * 2.4);
            var begin = TimeSpan.FromSeconds(rnd.NextDouble() * 3);
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(300, 20 + rnd.NextDouble() * 80, life) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever });
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, rnd.NextDouble() * 40 - 20, life) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever });
            dot.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
            {
                BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, Duration = life,
                KeyFrames = { new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)), new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.2)),
                              new LinearDoubleKeyFrame(0.8, KeyTime.FromPercent(0.7)), new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)) },
            });
        }
    }

    private void UpdateCountdownText() =>
        CountdownText.Text = $"O PC reinicia sozinho em {RestartPrompt.FormatCountdown(_secondsLeft)}";

    /// <summary>Names of the other programs that currently have a visible main window.</summary>
    private static List<string> OpenWindowNames()
    {
        var own = Environment.ProcessId;
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == own || process.MainWindowHandle == IntPtr.Zero) continue;
                    if (string.IsNullOrWhiteSpace(process.MainWindowTitle)) continue;
                    if (process.ProcessName is "explorer" or "TextInputHost" or "ApplicationFrameHost" or "SystemSettings") continue;
                    names.Add(process.ProcessName);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // Processo encerrou ou não permite leitura: fica fora da lista.
                }
            }
        }
        return names.ToList();
    }

    private void RestartNow_Click(object sender, RoutedEventArgs e) { _countdown.Stop(); Choice = RestartChoice.RestartNow; Close(); }
    private void Postpone_Click(object sender, RoutedEventArgs e) { _countdown.Stop(); Choice = RestartChoice.Postpone; Close(); }
}

/// <summary>
/// Confirmation and notice in the app's glass language (replaces the white system MessageBox in the app's own screens).
/// Short title, one short line, at most two buttons. Closing it any other way counts as "no".
/// </summary>
public static class GlassDialog
{
    /// <summary>Asks a yes/no question. Returns true only when the primary button was clicked.</summary>
    public static bool Ask(Window? owner, string title, string text, string yes = "CONTINUAR", string no = "CANCELAR") =>
        Show(owner, title, text, yes, no, danger: false);

    /// <summary>Same as <see cref="Ask"/>, with the primary button in red (irreversible actions such as uninstalling).</summary>
    public static bool AskDanger(Window? owner, string title, string text, string yes, string no = "CANCELAR") =>
        Show(owner, title, text, yes, no, danger: true);

    /// <summary>Shows a notice with a single OK button.</summary>
    public static void Tell(Window? owner, string title, string text) => Show(owner, title, text, "OK", null, danger: false);

    private static bool Show(Window? owner, string title, string text, string yes, string? no, bool danger)
    {
        var app = Application.Current;
        T Res<T>(string key) => (T)app.FindResource(key);
        bool result = false;

        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Title = title, UseLayoutRounding = true,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI, Yu Gothic UI, Malgun Gothic"), FontSize = 13,
        };
        System.Windows.Media.TextOptions.SetTextFormattingMode(window, System.Windows.Media.TextFormattingMode.Display);
        if (owner is { IsLoaded: true }) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var body = new System.Windows.Controls.StackPanel();
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = title, FontFamily = Res<System.Windows.Media.FontFamily>("Display"), FontSize = 20, FontWeight = FontWeights.SemiBold,
            Foreground = Res<System.Windows.Media.Brush>("Fg"), TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = text, Foreground = Res<System.Windows.Media.Brush>("Muted"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 22), MaxHeight = 220, TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var buttons = new System.Windows.Controls.StackPanel
        { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var primary = new System.Windows.Controls.Button
        {
            Content = yes, IsDefault = no == null, Style = Res<Style>(danger ? "DangerButton" : "PrimaryButton"), MinWidth = 120,
        };
        System.Windows.Automation.AutomationProperties.SetName(primary, yes);
        primary.Click += (_, _) => { result = true; window.Close(); };
        if (no != null)
        {
            var secondary = new System.Windows.Controls.Button
            { Content = no, IsCancel = true, IsDefault = true, Style = Res<Style>("OutlineButton"), Margin = new Thickness(0, 0, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(secondary, no);
            secondary.Click += (_, _) => window.Close();
            buttons.Children.Add(secondary);
        }
        else primary.IsCancel = true;
        buttons.Children.Add(primary);
        body.Children.Add(buttons);

        var root = new System.Windows.Controls.Grid { Margin = new Thickness(28) };
        root.Children.Add(new System.Windows.Controls.Border
        {
            Margin = new Thickness(-22), CornerRadius = new CornerRadius(48), Opacity = 0.4, IsHitTestVisible = false,
            Background = Res<System.Windows.Media.Brush>("VioletGlow"),
        });
        root.Children.Add(new System.Windows.Controls.Border
        {
            CornerRadius = new CornerRadius(22), Width = 420,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF)),
        });
        root.Children.Add(new System.Windows.Controls.Border
        {
            CornerRadius = new CornerRadius(22), Width = 420, BorderThickness = new Thickness(1), Padding = new Thickness(26, 24, 26, 22),
            Background = Res<System.Windows.Media.Brush>("GlassRaised"), BorderBrush = Res<System.Windows.Media.Brush>("GlassRaisedEdge"),
            Child = body,
        });
        window.Content = root;
        window.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) window.DragMove(); };
        window.Loaded += (_, _) => Entrance.Play(root, 10, 200);
        window.ShowDialog();
        return result;
    }
}
