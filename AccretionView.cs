using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ResetExplode;

/// <summary>What the black hole is doing.</summary>
public enum AccretionMode
{
    /// <summary>Still picture. Nothing animates.</summary>
    Idle,
    /// <summary>Buttons 1 and 2: rotating light rings, particles pulled to the centre, progress arc and percentage.</summary>
    Full,
    /// <summary>Game Mode: one plain spinning arc.</summary>
    Basic,
}

/// <summary>
/// The black hole of the Optimize page, drawn with vectors only (no bitmap, no blur effect).
/// It animates only in <see cref="AccretionMode.Full"/> or <see cref="AccretionMode.Basic"/> and only while it is
/// on screen: when its page is hidden or the window is minimised every clock is removed, so an idle app costs no GPU.
/// </summary>
public sealed class AccretionView : Viewbox
{
    private const double Size = 280, Centre = Size / 2;
    private const int ParticleCount = 18;

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(AccretionView),
        new PropertyMetadata(0d, (d, _) => ((AccretionView)d).DrawProgress()));

    /// <summary>0 to 1. Drives the arc around the hole and the percentage in its centre.</summary>
    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    private readonly Canvas _canvas = new() { Width = Size, Height = Size };
    private readonly Ellipse _halo, _outerRing, _dashRing, _innerRing;
    private readonly Rectangle _flare, _flareGlow;
    private readonly Path _progressArc, _spinner, _bolt;
    private readonly Ellipse _progressTrack;
    private readonly TextBlock _percent, _doneMark;
    private readonly List<Ellipse> _particles = new();
    private readonly List<AnimationClock> _clocks = new();
    private readonly RotateTransform _outerSpin = new(-28), _dashSpin = new(), _innerSpin = new(140), _spinnerSpin = new();
    private readonly ScaleTransform _flareScale = new(1, 1);
    private AccretionMode _mode = AccretionMode.Idle;
    private bool _animating;
    private Window? _window;
    private int _shownPercent = -1;

    public AccretionView()
    {
        Stretch = Stretch.Uniform;
        Child = _canvas;
        IsHitTestVisible = false;

        var violet = Color.FromRgb(0x25, 0x63, 0xEB); // azul Hermes
        var bright = Color.FromRgb(0x60, 0xA5, 0xFA);
        var soft = Color.FromRgb(0x93, 0xC5, 0xFD);

        // Luz azul em volta do núcleo.
        _halo = Add(new Ellipse
        {
            Width = Size, Height = Size, Opacity = 0.55,
            Fill = Frozen(new RadialGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x00, 0, 0, 0), 0.30),
                new(Color.FromArgb(0x5C, violet.R, violet.G, violet.B), 0.47),
                new(Color.FromArgb(0x1F, violet.R, violet.G, violet.B), 0.72),
                new(Color.FromArgb(0x00, violet.R, violet.G, violet.B), 1),
            })),
        }, 0);

        // Trilho e arco do progresso (por fora dos anéis).
        _progressTrack = Add(Ring(264, 2, new SolidColorBrush(Color.FromArgb(0x33, violet.R, violet.G, violet.B))), 8);
        _progressArc = new Path
        {
            Stroke = Frozen(new LinearGradientBrush(bright, violet, 45)), StrokeThickness = 3.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        _canvas.Children.Add(_progressArc);

        // Anel pontilhado, lento, no sentido contrário.
        _dashRing = Add(Ring(232, 1.5, new SolidColorBrush(Color.FromArgb(0x80, bright.R, bright.G, bright.B))), 24);
        _dashRing.StrokeDashArray = new DoubleCollection { 1.5, 7 };
        _dashRing.RenderTransform = _dashSpin;

        // Disco de acreção: a luz corre em volta porque o degradê do traço gira com o anel.
        _outerRing = Add(Ring(200, 11, Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(violet, 0), new(bright, 0.22),
            new(Color.FromArgb(0x55, violet.R, violet.G, violet.B), 0.55),
            new(Color.FromArgb(0x00, violet.R, violet.G, violet.B), 0.85),
        }, new Point(0, 0), new Point(1, 1)))), 40);
        _outerRing.RenderTransform = _outerSpin;

        _innerRing = Add(Ring(152, 3, Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0x00, bright.R, bright.G, bright.B), 0.1),
            new(bright, 0.6), new(violet, 1),
        }, new Point(0, 0), new Point(1, 1)))), 64);
        _innerRing.RenderTransform = _innerSpin;

        // Partículas puxadas para o centro (só aparecem no modo completo).
        var random = new Random(7);
        for (int i = 0; i < ParticleCount; i++)
        {
            double size = 2 + random.NextDouble() * 2.6;
            var particle = new Ellipse
            {
                Width = size, Height = size, Opacity = 0,
                Fill = Frozen(new SolidColorBrush(i % 3 == 0 ? violet : i % 3 == 1 ? soft : bright)),
            };
            Canvas.SetLeft(particle, Centre - size / 2);
            Canvas.SetTop(particle, Centre - size / 2);
            _particles.Add(particle);
            _canvas.Children.Add(particle);
        }

        // Risco de luz horizontal, atrás do núcleo.
        var flareBrush = Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0, violet.R, violet.G, violet.B), 0), new(violet, 0.5), new(Color.FromArgb(0, violet.R, violet.G, violet.B), 1),
        }, new Point(0, 0.5), new Point(1, 0.5)));
        _flareGlow = Add(new Rectangle
        {
            Width = 264, Height = 16, Opacity = 0.28, RadiusX = 8, RadiusY = 8,
            Fill = Frozen(new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, bright.R, bright.G, bright.B), 0), new(bright, 0.5), new(Color.FromArgb(0, bright.R, bright.G, bright.B), 1),
            }, new Point(0, 0.5), new Point(1, 0.5))),
        }, 8, Centre - 8);
        _flare = Add(new Rectangle { Width = 264, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = flareBrush }, 8, Centre - 1.5);
        _flare.RenderTransformOrigin = _flareGlow.RenderTransformOrigin = new Point(0.5, 0.5);
        _flare.RenderTransform = _flareGlow.RenderTransform = _flareScale;

        // Núcleo do Hermes: disco branco com borda azul e o raio no meio (o raio sai quando aparece a porcentagem).
        Add(new Ellipse
        {
            Width = 124, Height = 124, StrokeThickness = 2.5,
            Fill = Frozen(new RadialGradientBrush(Colors.White, Color.FromRgb(0xE6, 0xEF, 0xFF)) { GradientOrigin = new Point(0.35, 0.3) }),
            Stroke = Frozen(new LinearGradientBrush(bright, violet, 60)),
        }, 78);
        _bolt = new Path
        {
            Data = Geometry.Parse("M13,2 L3,14 L12,14 L11,22 L21,10 L12,10 Z"),
            Fill = Frozen(new LinearGradientBrush(bright, violet, 90)),
            Stretch = Stretch.Uniform, Width = 46, Height = 58,
        };
        Add(_bolt, Centre - 23, Centre - 29);

        // Carregamento simples do Modo de Jogo.
        _spinner = new Path
        {
            Data = Arc(Centre, Centre, 82, 0.27), Stroke = Frozen(new SolidColorBrush(violet)), StrokeThickness = 4,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Visibility = Visibility.Collapsed,
            RenderTransform = _spinnerSpin,
        };
        _spinnerSpin.CenterX = _spinnerSpin.CenterY = Centre;
        _canvas.Children.Add(_spinner);

        _percent = CentreText(new TextBlock
        {
            FontSize = 34, FontWeight = FontWeights.SemiBold, Foreground = Frozen(new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A))),
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI, Nirmala UI, Yu Gothic UI, Malgun Gothic"), Visibility = Visibility.Collapsed,
        });
        _doneMark = CentreText(new TextBlock
        {
            Text = "", FontSize = 40, Foreground = Frozen(new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A))),
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Visibility = Visibility.Collapsed,
        });

        foreach (var ring in new[] { _outerRing, _dashRing, _innerRing })
            ring.RenderTransformOrigin = new Point(0.5, 0.5);

        // Tema: guarda as cores originais (Hermes) e pinta de novo quando o tema troca.
        ApplyTheme();
        ThemeManager.Changed += (_, _) => ApplyTheme();

        ShowMode();
        IsVisibleChanged += (_, _) => Sync();
        Loaded += (_, _) =>
        {
            if (_window != null) return;
            _window = Window.GetWindow(this);
            if (_window != null) _window.StateChanged += (_, _) => Sync();
            Sync();
        };
    }

    /// <summary>Switches what the hole shows. Animation starts or stops as needed.</summary>
    public AccretionMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            ShowMode();
            Sync();
        }
    }

    /// <summary>Shows the check mark in the centre (end of a phase); the next mode change clears it.</summary>
    public void ShowDone()
    {
        _percent.Visibility = Visibility.Collapsed;
        _bolt.Visibility = Visibility.Collapsed;
        _doneMark.Visibility = Visibility.Visible;
    }

    /// <summary>True while clocks are running (used to confirm nothing animates in the background).</summary>
    public bool IsAnimating => _animating;

    private void ShowMode()
    {
        bool full = _mode == AccretionMode.Full, basic = _mode == AccretionMode.Basic;
        _progressTrack.Visibility = _progressArc.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        _percent.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        _bolt.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        _doneMark.Visibility = Visibility.Collapsed;
        _spinner.Visibility = basic ? Visibility.Visible : Visibility.Collapsed;
        _halo.Opacity = full ? 1 : basic ? 0.75 : 0.55;
        _outerRing.Opacity = full ? 1 : 0.6;
        _innerRing.Opacity = full ? 1 : 0.5;
        _dashRing.Opacity = full ? 1 : 0.45;
        _shownPercent = -1;
        DrawProgress();
    }

    /// <summary>Animates only while a mode asks for it, the element is on screen and the window is not minimised.</summary>
    private void Sync()
    {
        bool shouldAnimate = _mode != AccretionMode.Idle && IsVisible &&
                             _window is { WindowState: not WindowState.Minimized };
        if (shouldAnimate == _animating && !shouldAnimate) return;
        StopClocks();
        _animating = shouldAnimate;
        if (!shouldAnimate) return;
        if (_mode == AccretionMode.Full) StartFull(); else StartBasic();
    }

    private void StartFull()
    {
        Spin(_outerSpin, _outerSpin.Angle, 3.4, clockwise: true);
        Spin(_innerSpin, _innerSpin.Angle, 1.9, clockwise: true);
        Spin(_dashSpin, 0, 16, clockwise: false);
        Run(_flareScale, ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, 1.04, TimeSpan.FromSeconds(1.6))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });

        var random = new Random(11);
        for (int i = 0; i < _particles.Count; i++)
        {
            var particle = _particles[i];
            double startAngle = 360.0 * i / _particles.Count + random.NextDouble() * 30;
            double seconds = 1.7 + random.NextDouble() * 1.7;
            var duration = TimeSpan.FromSeconds(seconds);
            var begin = TimeSpan.FromSeconds(-random.NextDouble() * seconds); // já em movimento no primeiro quadro
            // A translação vem antes da rotação: a partícula gira em torno do centro enquanto o raio encolhe (espiral).
            var travel = new TranslateTransform();
            var turn = new RotateTransform(startAngle);
            particle.RenderTransformOrigin = new Point(0.5, 0.5);
            particle.RenderTransform = new TransformGroup { Children = { travel, turn } };

            Run(travel, TranslateTransform.XProperty, new DoubleAnimation(136, 56, duration)
            {
                BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
            });
            Run(turn, RotateTransform.AngleProperty, new DoubleAnimation(startAngle, startAngle + 250, duration)
            {
                BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
            });
            var fade = new DoubleAnimationUsingKeyFrames { Duration = duration, BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromPercent(0.25)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromPercent(0.8)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
            Run(particle, OpacityProperty, fade);
        }
    }

    private void StartBasic() => Spin(_spinnerSpin, 0, 1.1, clockwise: true);

    /// <summary>
    /// Stops every clock through its controller. Only detaching an animation (BeginAnimation with null) leaves its
    /// clock "active" in WPF's time manager until the next garbage collection, and an active clock keeps the whole
    /// window redrawing at full frame rate, even on another page or minimised.
    /// </summary>
    private void StopClocks()
    {
        var angles = new[] { _outerSpin, _dashSpin, _innerSpin, _spinnerSpin }.Select(spin => spin.Angle % 360).ToArray();
        foreach (var clock in _clocks) StopClock(clock);
        _clocks.Clear();
        int i = 0;
        foreach (var spin in new[] { _outerSpin, _dashSpin, _innerSpin, _spinnerSpin })
            spin.Angle = angles[i++]; // mantém a posição atual para a imagem parada
        foreach (var particle in _particles)
        {
            particle.Opacity = 0;
            particle.RenderTransform = Transform.Identity;
        }
    }

    /// <summary>Starts an endless animation with its own clock, kept so <see cref="StopClocks"/> can really stop it.</summary>
    private void Run(IAnimatable target, DependencyProperty property, AnimationTimeline animation)
    {
        var clock = animation.CreateClock();
        target.ApplyAnimationClock(property, clock);
        _clocks.Add(clock);
    }

    internal static void StopClock(AnimationClock clock)
    {
        clock.Controller?.Stop();
        clock.Controller?.Remove();
    }

    private void Spin(RotateTransform transform, double from, double seconds, bool clockwise) =>
        Run(transform, RotateTransform.AngleProperty,
            new DoubleAnimation(from, from + (clockwise ? 360 : -360), TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever });
    private void DrawProgress()
    {
        double value = Math.Clamp(Progress, 0, 1);
        _progressArc.Data = Arc(Centre, Centre, 132, value);
        int percent = (int)Math.Round(value * 100);
        if (percent == _shownPercent) return;
        _shownPercent = percent;
        _percent.Text = percent + "%";
        PlaceCentre(_percent);
    }

    // ---------------- desenho ----------------

    private T Add<T>(T element, double left, double? top = null) where T : UIElement
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top ?? left);
        _canvas.Children.Add(element);
        return element;
    }

    private static Ellipse Ring(double diameter, double thickness, Brush stroke) =>
        new() { Width = diameter, Height = diameter, Stroke = stroke, StrokeThickness = thickness };

    private TextBlock CentreText(TextBlock text)
    {
        _canvas.Children.Add(text);
        PlaceCentre(text);
        return text;
    }

    private static void PlaceCentre(TextBlock text)
    {
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(text, Centre - text.DesiredSize.Width / 2);
        Canvas.SetTop(text, Centre - text.DesiredSize.Height / 2);
    }

    private static T Frozen<T>(T brush) where T : Freezable
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>Arc that starts at the top and runs clockwise for <paramref name="fraction"/> of the circle.</summary>
    private static Geometry Arc(double cx, double cy, double radius, double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 0.9999);
        if (fraction <= 0.001) return Geometry.Empty;
        double angle = fraction * 2 * Math.PI;
        var figure = new PathFigure { StartPoint = new Point(cx, cy - radius) };
        figure.Segments.Add(new ArcSegment(
            new Point(cx + radius * Math.Sin(angle), cy - radius * Math.Cos(angle)),
            new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry(new[] { figure });
        geometry.Freeze();
        return geometry;
    }

    private readonly Dictionary<(DependencyObject Owner, DependencyProperty Property), Brush> _themeOriginals = new();

    /// <summary>Hermes: cores originais. Singularity: núcleo escuro, anéis e luz em roxo neon.</summary>
    private void ApplyTheme()
    {
        foreach (UIElement child in _canvas.Children)
        {
            switch (child)
            {
                case Shape shape:
                    Swap(shape, Shape.FillProperty, ColorRole.Background);
                    Swap(shape, Shape.StrokeProperty, ColorRole.Border);
                    break;
                case TextBlock text:
                    Swap(text, TextBlock.ForegroundProperty, ColorRole.Foreground);
                    break;
            }
        }
    }

    private void Swap(DependencyObject owner, DependencyProperty property, ColorRole role)
    {
        if (!_themeOriginals.TryGetValue((owner, property), out var original))
        {
            if (owner.GetValue(property) is not Brush current) return;
            _themeOriginals[(owner, property)] = original = current;
        }
        owner.SetValue(property, ThemeManager.IsSingularity ? ThemeManager.Recolor(original, role) : original);
    }
}

/// <summary>
/// Slow "breathing" light for glass elements (the available stage button). The clock runs only while the element
/// is on screen and its window is not minimised; otherwise it is removed, so a hidden page costs nothing.
/// </summary>
public static class Pulse
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(Pulse), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    /// <summary>Lowest and highest opacity of the breath (defaults: 0.15 and 0.6, the glow of the available button).</summary>
    public static readonly DependencyProperty FromProperty = DependencyProperty.RegisterAttached(
        "From", typeof(double), typeof(Pulse), new PropertyMetadata(0.15));
    public static readonly DependencyProperty ToProperty = DependencyProperty.RegisterAttached(
        "To", typeof(double), typeof(Pulse), new PropertyMetadata(0.6));
    public static double GetFrom(DependencyObject element) => (double)element.GetValue(FromProperty);
    public static void SetFrom(DependencyObject element, double value) => element.SetValue(FromProperty, value);
    public static double GetTo(DependencyObject element) => (double)element.GetValue(ToProperty);
    public static void SetTo(DependencyObject element, double value) => element.SetValue(ToProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;
        Window? window = null;
        AnimationClock? clock = null;
        void Sync()
        {
            bool run = element.IsVisible && window is { WindowState: not WindowState.Minimized };
            if (!run)
            {
                // Parar pelo controlador: só soltar a animação deixaria o relógio ativo até a próxima coleta de lixo.
                if (clock != null) { AccretionView.StopClock(clock); clock = null; }
                return;
            }
            if (clock != null) return;
            var breathe = new DoubleAnimation(GetFrom(element), GetTo(element), TimeSpan.FromSeconds(2.6))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            // Uma respiração lenta não precisa de 60 quadros: 12 por segundo custa uma fração da CPU.
            Timeline.SetDesiredFrameRate(breathe, 12);
            clock = breathe.CreateClock();
            element.ApplyAnimationClock(UIElement.OpacityProperty, clock);
        }
        element.IsVisibleChanged += (_, _) => Sync();
        element.Loaded += (_, _) =>
        {
            if (window != null) return;
            window = Window.GetWindow(element);
            if (window != null) window.StateChanged += (_, _) => Sync();
            Sync();
        };
    }
}

/// <summary>
/// Soft fade at the top and bottom edge of a scrolling page, only where there is more content to scroll to.
/// The mask changes only when the page crosses an edge or is resized: at rest nothing is redrawn.
/// </summary>
public static class EdgeFade
{
    private const double FadeHeight = 18;

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(EdgeFade), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer || e.NewValue is not true) return;
        (bool top, bool bottom, double height) shown = (false, false, 0);
        void Update()
        {
            bool top = viewer.VerticalOffset > 0.5;
            bool bottom = viewer.VerticalOffset < viewer.ScrollableHeight - 0.5;
            double height = viewer.ActualHeight;
            if ((top, bottom, height) == shown) return;
            shown = (top, bottom, height);
            if ((!top && !bottom) || height < FadeHeight * 3) { viewer.OpacityMask = null; return; }
            double edge = FadeHeight / height;
            var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            mask.GradientStops.Add(new GradientStop(top ? Colors.Transparent : Colors.Black, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Black, edge));
            mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - edge));
            mask.GradientStops.Add(new GradientStop(bottom ? Colors.Transparent : Colors.Black, 1));
            mask.Freeze();
            viewer.OpacityMask = mask;
        }
        viewer.ScrollChanged += (_, _) => Update();
        viewer.SizeChanged += (_, _) => Update();
    }
}

/// <summary>
/// Short entrance for a page or dialog: fades in and settles 8 px upward (180 ms). It runs once per call and leaves
/// no clock behind; with Windows animations turned off it does nothing.
/// </summary>
public static class Entrance
{
    public static void Play(FrameworkElement element, double rise = 8, double milliseconds = 180)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (element.RenderTransform is not TranslateTransform move || move.IsFrozen)
            element.RenderTransform = move = new TranslateTransform();
        // FillBehavior.Stop: ao terminar, volta ao valor de base (opacidade 1, sem deslocamento) e o relógio é solto.
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

}
