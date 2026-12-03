using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ResetExplode;

/// <summary>
/// Tema Singularity (pedido do dono, 3 Dez 2026): clicar na logo do Hermes no topo do menu troca o app entre
/// o Hermes (branco e azul) e o Singularity (preto, roxo e neon). A troca tem animação: a tela antiga vira uma foto
/// por cima, a paleta troca por baixo e um círculo com borda neon se abre a partir da logo revelando o tema novo;
/// a logo dá um pulso com brilho. Nada fica animando depois: a foto e o anel saem no fim.
/// </summary>
public partial class MainWindow
{
    private bool _themeSwitching;

    private void InitThemeToggle()
    {
        TitleLogo.Cursor = Cursors.Hand;
        TitleLogo.MouseLeftButtonUp += TitleLogo_Click;
        ThemeManager.Changed += (_, _) => RepaintForTheme();
        PaintThemeHint();
    }

    private void PaintThemeHint() =>
        TitleLogo.ToolTip = Loc.T(ThemeManager.IsSingularity ? "Voltar ao tema Hermes" : "Ativar o tema Singularity");

    private void TitleLogo_Click(object sender, MouseButtonEventArgs e)
    {
        if (_themeSwitching) return;
        var next = ThemeColors.Toggle(ThemeManager.CurrentId);
        _settings.Theme = next;
        try { _settings.Save(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("Tema não salvo: " + ex.Message);
        }
        SwitchTheme(next);
    }

    private void SwitchTheme(string next)
    {
        bool toSingularity = next == ThemeColors.SingularityId;
        // A animação roda mesmo com as animações do Windows desligadas (o próprio otimizador costuma desligar):
        // é curta (menos de 1 s) e só acontece quando a pessoa clica na logo.
        bool animate = Root.ActualWidth > 0 && IsVisible && WindowState != WindowState.Minimized;
        if (!animate)
        {
            ThemeManager.Apply(next);
            PaintThemeHint();
            return;
        }

        _themeSwitching = true;
        var snapshot = Snapshot(Root);
        var center = TitleLogo.TranslatePoint(new Point(TitleLogo.ActualWidth / 2, TitleLogo.ActualHeight / 2), Root);

        ThemeManager.Apply(next);
        PaintThemeHint();

        var layer = AdornerLayer.GetAdornerLayer(Root);
        if (layer is null || snapshot is null) { _themeSwitching = false; return; }
        var reveal = new ThemeRevealAdorner(Root, snapshot, center, toSingularity);
        layer.Add(reveal);
        PulseLogo(toSingularity);
        reveal.Run(() =>
        {
            layer.Remove(reveal);
            _themeSwitching = false;
        });
    }

    /// <summary>Foto da janela como está agora (na resolução real do monitor).</summary>
    private static BitmapSource? Snapshot(FrameworkElement element)
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            int w = (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY);
            if (w <= 0 || h <= 0) return null;
            var bitmap = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is OutOfMemoryException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A logo encolhe, cresce e volta, com um brilho na cor do tema novo.</summary>
    private void PulseLogo(bool toSingularity)
    {
        var scale = new ScaleTransform(1, 1);
        TitleLogo.RenderTransformOrigin = new Point(0.5, 0.5);
        TitleLogo.RenderTransform = scale;
        var pulse = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(760) };
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.86, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(760)), new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

        var glow = new DropShadowEffect
        {
            ShadowDepth = 0, BlurRadius = 34, Opacity = 0,
            Color = toSingularity ? Color.FromRgb(0xA8, 0x55, 0xF7) : Color.FromRgb(0x3B, 0x82, 0xF6),
            RenderingBias = RenderingBias.Performance,
        };
        TitleLogo.Effect = glow;
        var flash = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1100) };
        flash.KeyFrames.Add(new EasingDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
        flash.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1100)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        flash.Completed += (_, _) =>
        {
            // Sem efeito parado na logo depois da animação (o efeito custa a cada redesenho).
            if (ReferenceEquals(TitleLogo.Effect, glow)) TitleLogo.Effect = null;
            TitleLogo.RenderTransform = Transform.Identity;
        };
        glow.BeginAnimation(DropShadowEffect.OpacityProperty, flash);
    }

    /// <summary>Partes montadas em código guardam pincéis prontos: pinta de novo com as cores do tema novo.</summary>
    private void RepaintForTheme()
    {
        void Safe(Action paint)
        {
            try { paint(); }
            catch (Exception ex) { App.ReportUnexpected(ex, "Trocar tema"); }
        }
        Safe(RefreshAccount);
        if (_lastFindings is { } findings) Safe(() => ShowFindings(findings));
        Safe(RefreshHealthScore);
        if (_lastParts is { } parts) Safe(() => ShowParts(parts));
        if (_acReport is { } report) Safe(() => ShowAntiCheat(report));
        Safe(RefreshOptimizationPageState);
        if (PlanPerks.Children.Count > 0) Safe(() => { PlanPerks.Children.Clear(); PaintPlans(); });
        if (_benchShown is { } bench) Safe(() => ShowComparison(bench.Before, bench.After));
        Safe(PaintMaintenance);
    }
}

/// <summary>
/// Por cima da janela durante a troca de tema: a foto do tema antigo com um furo redondo que cresce a partir da logo,
/// e um anel neon na borda do furo.
/// </summary>
internal sealed class ThemeRevealAdorner : Adorner
{
    private readonly Canvas _canvas = new() { IsHitTestVisible = false };
    private readonly EllipseGeometry _hole, _ring, _trail;
    private readonly Path _ringPath, _trailPath;
    private readonly double _radius;

    public ThemeRevealAdorner(FrameworkElement adorned, BitmapSource snapshot, Point center, bool toSingularity) : base(adorned)
    {
        IsHitTestVisible = false;
        double w = adorned.ActualWidth, h = adorned.ActualHeight;
        _radius = new[] { new Point(0, 0), new Point(w, 0), new Point(0, h), new Point(w, h) }
            .Max(p => (p - center).Length) + 40;

        _hole = new EllipseGeometry(center, 0, 0);
        _ring = new EllipseGeometry(center, 0, 0);
        _trail = new EllipseGeometry(center, 0, 0);

        var photo = new Image
        {
            Source = snapshot, Width = w, Height = h, Stretch = Stretch.Fill,
            Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)), _hole),
        };
        RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.LowQuality);
        _canvas.Children.Add(photo);

        // Singularity: roxo e magenta (disco de acreção). Hermes: azul e ciano.
        var (a, b, glow) = toSingularity
            ? (Color.FromRgb(0xC4, 0xA6, 0xFF), Color.FromRgb(0xE8, 0x79, 0xF9), Color.FromRgb(0xA8, 0x55, 0xF7))
            : (Color.FromRgb(0x93, 0xC5, 0xFD), Color.FromRgb(0x22, 0xD3, 0xEE), Color.FromRgb(0x3B, 0x82, 0xF6));
        _ringPath = new Path
        {
            Data = _ring, StrokeThickness = 3.5,
            Stroke = new LinearGradientBrush(a, b, 45),
            Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 22, Color = glow, Opacity = 1, RenderingBias = RenderingBias.Performance },
        };
        _trailPath = new Path { Data = _trail, StrokeThickness = 1.5, Stroke = new SolidColorBrush(Color.FromArgb(0x99, b.R, b.G, b.B)) };
        _canvas.Children.Add(_trailPath);
        _canvas.Children.Add(_ringPath);
        AddVisualChild(_canvas);
    }

    public void Run(Action done)
    {
        var duration = TimeSpan.FromMilliseconds(820);
        var ease = new PowerEase { Power = 3, EasingMode = EasingMode.EaseInOut };
        DoubleAnimation Grow(double to, TimeSpan? begin = null) =>
            new(0, to, duration) { EasingFunction = ease, BeginTime = begin ?? TimeSpan.Zero };

        foreach (var g in new[] { _hole, _ring })
        {
            g.BeginAnimation(EllipseGeometry.RadiusXProperty, Grow(_radius));
            g.BeginAnimation(EllipseGeometry.RadiusYProperty, Grow(_radius));
        }
        var lag = TimeSpan.FromMilliseconds(90);
        _trail.BeginAnimation(EllipseGeometry.RadiusXProperty, Grow(_radius, lag));
        _trail.BeginAnimation(EllipseGeometry.RadiusYProperty, Grow(_radius, lag));

        var fade = new DoubleAnimationUsingKeyFrames { Duration = duration + lag };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.70)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
        fade.Completed += (_, _) => done();
        _ringPath.BeginAnimation(OpacityProperty, fade);
        _trailPath.BeginAnimation(OpacityProperty, fade.Clone());
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _canvas;

    protected override Size MeasureOverride(Size constraint)
    {
        _canvas.Measure(AdornedElement.RenderSize);
        return AdornedElement.RenderSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _canvas.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
