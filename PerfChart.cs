using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Gráfico "Desempenho do Sistema" do Dashboard (HIDRA, 11 Dez 2026): duas curvas (CPU e RAM, 0–100%) com área
/// translúcida, grade discreta e dica ao passar o mouse. Só desenha amostras medidas NESTE PC desde que o app abriu
/// (nada inventado); com menos de 2 amostras mostra o aviso de "coletando".
/// </summary>
public sealed class PerfChart : FrameworkElement
{
    public static readonly DependencyProperty CpuProperty = Reg<IReadOnlyList<double>?>(nameof(Cpu), null);
    public static readonly DependencyProperty RamProperty = Reg<IReadOnlyList<double>?>(nameof(Ram), null);
    public static readonly DependencyProperty CpuColorProperty = Reg(nameof(CpuColor), Color.FromRgb(0x00, 0xD6, 0x8F));
    public static readonly DependencyProperty RamColorProperty = Reg(nameof(RamColor), Color.FromRgb(0x2D, 0xD4, 0xBF));
    public static readonly DependencyProperty TextBrushProperty = Reg<Brush>(nameof(TextBrush), Brushes.Gray);
    public static readonly DependencyProperty GridBrushProperty = Reg<Brush>(nameof(GridBrush), Brushes.DimGray);
    public static readonly DependencyProperty SecondsPerSampleProperty = Reg(nameof(SecondsPerSample), 2.0);
    public static readonly DependencyProperty EmptyTextProperty = Reg(nameof(EmptyText), "Coletando dados deste PC…");

    private static DependencyProperty Reg<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(PerfChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Cpu { get => (IReadOnlyList<double>?)GetValue(CpuProperty); set => SetValue(CpuProperty, value); }
    public IReadOnlyList<double>? Ram { get => (IReadOnlyList<double>?)GetValue(RamProperty); set => SetValue(RamProperty, value); }
    public Color CpuColor { get => (Color)GetValue(CpuColorProperty); set => SetValue(CpuColorProperty, value); }
    public Color RamColor { get => (Color)GetValue(RamColorProperty); set => SetValue(RamColorProperty, value); }
    public Brush TextBrush { get => (Brush)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public double SecondsPerSample { get => (double)GetValue(SecondsPerSampleProperty); set => SetValue(SecondsPerSampleProperty, value); }
    public string EmptyText { get => (string)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }

    private Point? _hover;
    private const double Left = 38, Bottom = 22, Top = 8, Right = 8;

    public PerfChart()
    {
        // Fundo transparente para receber o mouse em toda a área.
        MouseMove += (_, e) => { _hover = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _hover = null; InvalidateVisual(); };
    }

    private FormattedText Text(string s, double size, Brush brush) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Math.Max(w, 0), Math.Max(h, 0)));
        if (w < 80 || h < 60) return;
        double pw = w - Left - Right, ph = h - Top - Bottom;
        var gridPen = new Pen(GridBrush, 1) { DashStyle = new DashStyle(new double[] { 2, 4 }, 0) };
        gridPen.Freeze();

        foreach (var v in new[] { 0, 25, 50, 75, 100 })
        {
            double y = Top + ph * (1 - v / 100.0);
            dc.DrawLine(gridPen, new Point(Left, y), new Point(w - Right, y));
            var t = Text($"{v}%", 10.5, TextBrush);
            dc.DrawText(t, new Point(Left - 8 - t.Width, y - t.Height / 2));
        }

        var cpu = Cpu; var ram = Ram;
        int n = Math.Max(cpu?.Count ?? 0, ram?.Count ?? 0);
        if (n < 2)
        {
            var t = Text(EmptyText, 12.5, TextBrush);
            dc.DrawText(t, new Point(Left + (pw - t.Width) / 2, Top + (ph - t.Height) / 2));
            return;
        }

        // Rótulos de tempo: começo e fim reais da janela mostrada.
        double span = (n - 1) * SecondsPerSample;
        var start = Text(span >= 60 ? $"-{span / 60:0.#} min" : $"-{span:0} s", 10.5, TextBrush);
        dc.DrawText(start, new Point(Left, h - Bottom + 6));
        var now = Text("agora", 10.5, TextBrush);
        dc.DrawText(now, new Point(w - Right - now.Width, h - Bottom + 6));

        Point At(IReadOnlyList<double> s, int i) =>
            new(Left + pw * (i + (n - s.Count)) / (n - 1), Top + ph * (1 - Math.Clamp(s[i], 0, 100) / 100));

        void Series(IReadOnlyList<double>? s, Color c)
        {
            if (s is null || s.Count < 2) return;
            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(At(s, 0), false, false);
                for (int i = 1; i < s.Count; i++) ctx.LineTo(At(s, i), true, true);
            }
            line.Freeze();
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(At(s, 0).X, Top + ph), true, true);
                for (int i = 0; i < s.Count; i++) ctx.LineTo(At(s, i), true, true);
                ctx.LineTo(new Point(At(s, s.Count - 1).X, Top + ph), true, true);
            }
            area.Freeze();
            var fill = new LinearGradientBrush(Color.FromArgb(0x40, c.R, c.G, c.B), Color.FromArgb(0x00, c.R, c.G, c.B), 90);
            fill.Freeze();
            dc.DrawGeometry(fill, null, area);
            var pen = new Pen(new SolidColorBrush(c), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, line);
        }
        Series(ram, RamColor);
        Series(cpu, CpuColor);

        if (_hover is not { } mouse || mouse.X < Left || mouse.X > w - Right) return;
        int idx = (int)Math.Round((mouse.X - Left) / pw * (n - 1));
        idx = Math.Clamp(idx, 0, n - 1);
        double x = Left + pw * idx / (n - 1);
        var cursor = new Pen(GridBrush, 1); cursor.Freeze();
        dc.DrawLine(cursor, new Point(x, Top), new Point(x, Top + ph));

        double? Val(IReadOnlyList<double>? s) { if (s is null) return null; int k = idx - (n - s.Count); return k >= 0 && k < s.Count ? s[k] : null; }
        var cv = Val(cpu); var rv = Val(ram);
        void Dot(IReadOnlyList<double>? s, double? v, Color c)
        {
            if (v is not { } val) return;
            var b = new SolidColorBrush(c); b.Freeze();
            dc.DrawEllipse(b, null, new Point(x, Top + ph * (1 - Math.Clamp(val, 0, 100) / 100)), 3.5, 3.5);
        }
        Dot(ram, rv, RamColor); Dot(cpu, cv, CpuColor);

        double ago = (n - 1 - idx) * SecondsPerSample;
        var head = Text(ago < 1 ? "agora" : ago >= 60 ? $"há {ago / 60:0.#} min" : $"há {ago:0} s", 11, TextBrush);
        var l1 = Text(cv is { } c1 ? $"CPU  {c1:0}%" : "CPU  –", 12, new SolidColorBrush(CpuColor));
        var l2 = Text(rv is { } r1 ? $"RAM  {r1:0}%" : "RAM  –", 12, new SolidColorBrush(RamColor));
        double bw = Math.Max(head.Width, Math.Max(l1.Width, l2.Width)) + 20, bh = head.Height + l1.Height + l2.Height + 16;
        double bx = x + 12 + bw > w ? x - 12 - bw : x + 12, by = Top + 4;
        var box = new SolidColorBrush(Color.FromArgb(0xF0, 0x11, 0x16, 0x19)); box.Freeze();
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(0xFF, 0x30, 0x38, 0x3D)), 1); edge.Freeze();
        dc.DrawRoundedRectangle(box, edge, new Rect(bx, by, bw, bh), 8, 8);
        dc.DrawText(head, new Point(bx + 10, by + 6));
        dc.DrawText(l1, new Point(bx + 10, by + 8 + head.Height));
        dc.DrawText(l2, new Point(bx + 10, by + 8 + head.Height + l1.Height));
    }
}
