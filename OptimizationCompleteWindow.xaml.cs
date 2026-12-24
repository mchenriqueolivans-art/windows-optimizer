using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ResetExplode;

public partial class OptimizationCompleteWindow : Window
{
    private readonly DispatcherTimer _pulse = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Stopwatch _clock = new();
    private readonly bool _simulation;
    private int _seconds;
    public RestartChoice Choice { get; private set; } = RestartChoice.Postpone;

    public OptimizationCompleteWindow(bool simulation, string? notice = null)
    {
        InitializeComponent();
        _simulation = simulation || App.StartInOptimizationTestMode;
        if (_simulation)
        {
            Brand.Text = "H I D R A    /    SIMULAÇÃO";
            Postpone.Content = "Fechar simulação";
        }
        if (!string.IsNullOrWhiteSpace(notice))
        {
            Notice.Text = notice;
            Notice.Visibility = Visibility.Visible;
        }
        bool reducedMotion = !SystemParameters.ClientAreaAnimation;
        Check.StrokeDashOffset = 12;
        if (!reducedMotion)
        {
            Pop.ScaleX = Pop.ScaleY = .6;
            SuccessTitle.Opacity = 0;
        }
        PaintSeconds((int)RestartPrompt.AutoRestartDelay.TotalSeconds);
        _pulse.Tick += (_, _) =>
        {
            var left = RestartPrompt.AutoRestartDelay - _clock.Elapsed;
            if (left > TimeSpan.Zero) { PaintSeconds((int)Math.Ceiling(left.TotalSeconds)); return; }
            _pulse.Stop();
            if (!_simulation && IsActive && IsVisible) Choice = RestartChoice.RestartNow;
            Close();
        };
        ContentRendered += (_, _) =>
        {
            if (_clock.IsRunning) return;
            _clock.Start();
            _pulse.Start();
            Animate(reducedMotion);
        };
        Closed += (_, _) => _pulse.Stop();
    }

    private void PaintSeconds(int seconds)
    {
        if (_seconds == seconds) return;
        _seconds = seconds;
        string time = seconds == 1 ? "1 segundo" : $"{seconds} segundos";
        Countdown.Text = _simulation ? $"Reinício simulado em {time}" : $"Seu computador vai reiniciar em {time}";
    }

    private void Animate(bool reducedMotion)
    {
        var duration = RestartPrompt.AutoRestartDelay;
        Ring.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(0, 135, duration));
        Check.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(440))
        {
            BeginTime = TimeSpan.FromMilliseconds(180)
        });
        // No modo de movimento reduzido, evita saltos, giros e deslocamentos amplos.
        if (!reducedMotion)
        {
            Orbit.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-35, 325, duration));
            var pop = new DoubleAnimation(.6, 1, TimeSpan.FromMilliseconds(520))
            {
                EasingFunction = new BackEase { Amplitude = .5, EasingMode = EasingMode.EaseOut }
            };
            Pop.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            Pop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            TitleRise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(620))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            SuccessTitle.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)));
            var expand = new DoubleAnimation(.85, 1.38, TimeSpan.FromMilliseconds(850))
            {
                BeginTime = TimeSpan.FromMilliseconds(380),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            RippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, expand);
            RippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, expand);
            Ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(.9, 0, expand.Duration) { BeginTime = expand.BeginTime });
        }
        WaveScale.BeginAnimation(ScaleTransform.ScaleYProperty, Breathe(reducedMotion ? .89 : .68, 1.06, 1.8));
        Aura.BeginAnimation(OpacityProperty, Breathe(.45, 1, 1.8));
        Gleam.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 4.5, TimeSpan.FromSeconds(3.2))
        {
            BeginTime = TimeSpan.FromMilliseconds(650), RepeatBehavior = new RepeatBehavior(duration)
        });
        AddSparks(reducedMotion);
    }

    private static DoubleAnimation Breathe(double from, double to, double seconds) =>
        new(from, to, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true, RepeatBehavior = new RepeatBehavior(RestartPrompt.AutoRestartDelay),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };

    private void AddSparks(bool reducedMotion)
    {
        var star = Geometry.Parse("M5,0 L6.2,3.8 10,5 6.2,6.2 5,10 3.8,6.2 0,5 3.8,3.8 Z");
        star.Freeze();
        var random = new Random(71);
        for (int i = 0; i < 32; i++)
        {
            var move = new TranslateTransform();
            Shape spark = i % 4 == 0 ? new Path { Data = star, Stretch = Stretch.Fill } : new Ellipse();
            spark.Width = spark.Height = i % 4 == 0 ? 8 : 2 + random.NextDouble() * 2;
            spark.Fill = i % 3 == 0 ? Brushes.White : Brushes.Aquamarine;
            spark.Opacity = 0;
            spark.RenderTransform = move;
            System.Windows.Controls.Canvas.SetLeft(spark, (Sparks.Width - spark.Width) / 2);
            System.Windows.Controls.Canvas.SetTop(spark, (Sparks.Height - spark.Height) / 2);
            Sparks.Children.Add(spark);

            double side = i % 8 < 4 ? -1 : 1;
            double y = random.NextDouble() * 154 - 77;
            double x = side * (116 + random.NextDouble() * 115);
            var life = TimeSpan.FromSeconds(1.6 + random.NextDouble() * 1.5);
            var delay = TimeSpan.FromSeconds(.32 + random.NextDouble() * (i < 16 ? .38 : 2.4));
            var repeat = new RepeatBehavior(RestartPrompt.AutoRestartDelay);
            DoubleAnimation Drift(double from, double to) => new(from, to, life)
            {
                BeginTime = delay, RepeatBehavior = repeat,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            move.BeginAnimation(TranslateTransform.XProperty, Drift(reducedMotion ? x * .92 : side * 57, x));
            move.BeginAnimation(TranslateTransform.YProperty, Drift(y * (reducedMotion ? .88 : .26), y));
            spark.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
            {
                BeginTime = delay, Duration = life, RepeatBehavior = repeat,
                KeyFrames =
                {
                    new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)),
                    new LinearDoubleKeyFrame(.95, KeyTime.FromPercent(.18)),
                    new LinearDoubleKeyFrame(0, KeyTime.FromPercent(.90))
                }
            });
        }
    }

    private void Postpone_Click(object sender, RoutedEventArgs e) => Close();
    private void KeyPressed(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
