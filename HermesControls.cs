using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Ícone de traço no estilo do Hermes (desenho 24×24, como os ícones lucide do app original). A cor vem do texto em
/// volta (TextElement.Foreground herdado), então o ícone do menu fica branco no item ativo sem código.
/// </summary>
public sealed class LineIcon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(LineIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(LineIcon), new FrameworkPropertyMetadata(Brushes.Black,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(LineIcon),
        new FrameworkPropertyMetadata(1.8, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Preenche o desenho em vez de traçar (logo do Windows, por exemplo).</summary>
    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(
        nameof(Filled), typeof(bool), typeof(LineIcon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public bool Filled { get => (bool)GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    public LineIcon()
    {
        SnapsToDevicePixels = false;
        Width = 20;
        Height = 20;
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsNaN(Width) ? 20 : Width, double.IsNaN(Height) ? 20 : Height);

    protected override void OnRender(DrawingContext dc)
    {
        if (Data is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        double scale = Math.Min(ActualWidth, ActualHeight) / 24.0;
        dc.PushTransform(new TranslateTransform((ActualWidth - 24 * scale) / 2, (ActualHeight - 24 * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        if (Filled) dc.DrawGeometry(Foreground, null, Data);
        else
        {
            var pen = new Pen(Foreground, StrokeThickness)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
            };
            dc.DrawGeometry(null, pen, Data);
        }
        dc.Pop();
        dc.Pop();
    }
}

/// <summary>Anel de progresso (Saúde geral): trilha clara e arco em degradê, começando no topo.</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(7.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(
        nameof(RingBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.Gainsboro, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0 a 100.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush RingBrush { get => (Brush)GetValue(RingBrushProperty); set => SetValue(RingBrushProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = (size - Thickness) / 2;
        dc.DrawEllipse(null, new Pen(TrackBrush, Thickness), center, r, r);
        double v = Math.Clamp(Value, 0, 100);
        if (v <= 0) return;
        var pen = new Pen(RingBrush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (v >= 99.99)
        {
            dc.DrawEllipse(null, pen, center, r, r);
            return;
        }
        double angle = v / 100 * 2 * Math.PI;
        var start = new Point(center.X, center.Y - r);
        var end = new Point(center.X + r * Math.Sin(angle), center.Y - r * Math.Cos(angle));
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(r, r), 0, v > 50, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }
}

/// <summary>
/// Linha do histórico da Saúde geral: traço com área em degradê embaixo. Só desenha com 2 pontos ou mais; a escala
/// vertical segue as notas guardadas (folga de 5 pontos, faixa mínima de 10) para variações pequenas não parecerem quedas.
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<int>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Color), typeof(Sparkline),
        new FrameworkPropertyMetadata(Color.FromRgb(0x25, 0x63, 0xEB), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<int>? Values { get => (IReadOnlyList<int>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }

    /// <summary>Desenho fixo e decorativo (não usa as leituras): a linha não se mexe; só os números do painel andam.</summary>
    public bool Decorative { get; set; }
    private static readonly int[] DecorativeCurve = { 30, 38, 33, 52, 44, 60, 48, 66, 58, 72 };
    public Color Stroke { get => (Color)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var values = Decorative ? DecorativeCurve : Values;
        double w = ActualWidth, h = ActualHeight;
        if (values is null || values.Count < 2 || w <= 0 || h <= 4) return;

        double lo = Math.Max(0, values.Min() - 5), hi = Math.Min(100, values.Max() + 5);
        if (hi - lo < 10) { double mid = (hi + lo) / 2; lo = Math.Max(0, mid - 5); hi = Math.Min(100, lo + 10); lo = hi - 10; }
        double top = 2, bottom = h - 1;
        // Série parada (CPU em 100%, disco fixo): linha no meio, sem preenchimento sólido, que parecia travado.
        bool flat = values.Max() - values.Min() < 1.0;
        Point At(int i) => flat
            ? new(w * i / (values.Count - 1), h / 2)
            : new(w * i / (values.Count - 1), bottom - (values[i] - lo) / (hi - lo) * (bottom - top));

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(At(0), false, false);
            for (int i = 1; i < values.Count; i++) ctx.LineTo(At(i), true, true);
        }
        line.Freeze();
        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(0, h), true, true);
            for (int i = 0; i < values.Count; i++) ctx.LineTo(At(i), true, true);
            ctx.LineTo(new Point(w, h), true, true);
        }
        area.Freeze();

        var fill = new LinearGradientBrush(Color.FromArgb(0x55, Stroke.R, Stroke.G, Stroke.B),
            Color.FromArgb(0x00, Stroke.R, Stroke.G, Stroke.B), 90);
        fill.Freeze();
        if (!flat) dc.DrawGeometry(fill, null, area);
        var pen = new Pen(new SolidColorBrush(Stroke), 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
        // Ponto na leitura atual: mostra que o gráfico está andando.
        var dot = new SolidColorBrush(Stroke); dot.Freeze();
        if (!Decorative) dc.DrawEllipse(dot, null, At(values.Count - 1), 2.6, 2.6);
    }
}

/// <summary>Barra fina de uso (CPU, RAM, disco): trilha cinza e preenchimento em degradê, cantos redondos.</summary>
public sealed class MeterBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(MeterBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(Brushes.Gainsboro, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0 a 100.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    public MeterBar() => Height = 6;

    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight, w = ActualWidth;
        if (w <= 0 || h <= 0) return;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), h / 2, h / 2);
        double fill = w * Math.Clamp(Value, 0, 100) / 100;
        if (fill <= 0) return;
        fill = Math.Max(fill, h); // nunca menor que a ponta redonda
        dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, fill, h), h / 2, h / 2);
    }
}
