using System.Collections;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ResetExplode;

/// <summary>
/// Troca a paleta do app em tempo real: Hermes (branco e azul) ou Singularity (preto, roxo e neon).
/// Tudo que usa DynamicResource muda na hora; partes montadas em código escutam <see cref="Changed"/>.
/// O Singularity = Themes/Singularity.xaml (cores escolhidas à mão) + o resto da paleta do Hermes
/// convertido por <see cref="ThemeColors"/>.
/// </summary>
public static class ThemeManager
{
    private static ResourceDictionary? _hermes;
    private static ResourceDictionary? _singularity;
    private static ResourceDictionary? _active;

    public static bool IsSingularity { get; private set; }
    public static string CurrentId => IsSingularity ? ThemeColors.SingularityId : ThemeColors.HermesId;

    /// <summary>Depois que a paleta trocou (no thread da interface).</summary>
    public static event EventHandler? Changed;

    public static void Apply(string? id)
    {
        var singularity = ThemeColors.Normalize(id) == ThemeColors.SingularityId;
        var app = Application.Current;
        if (app is null) return;
        var merged = app.Resources.MergedDictionaries;
        _hermes ??= merged.FirstOrDefault(d => d.Source?.OriginalString.EndsWith("Themes/Hermes.xaml", StringComparison.OrdinalIgnoreCase) == true)
                    ?? throw new InvalidOperationException("Paleta Themes/Hermes.xaml não está no App.xaml.");
        _active ??= _hermes;
        var next = singularity ? (_singularity ??= BuildSingularity(_hermes)) : _hermes;
        if (!ReferenceEquals(next, _active))
        {
            var index = merged.IndexOf(_active);
            if (index < 0) index = 0;
            merged[index] = next;
            _active = next;
        }
        var changed = IsSingularity != singularity;
        IsSingularity = singularity;
        if (changed) Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Cor fixa escrita em código: no Singularity vira o par escuro.</summary>
    public static Color Tint(Color c, ColorRole role)
    {
        if (!IsSingularity) return c;
        var (a, r, g, b) = ThemeColors.ToSingularity(c.A, c.R, c.G, c.B, role);
        return Color.FromArgb(a, r, g, b);
    }

    public static Color Tint(string hex, ColorRole role) => Tint((Color)ColorConverter.ConvertFromString(hex), role);

    public static SolidColorBrush Brush(string hex, ColorRole role)
    {
        var brush = new SolidColorBrush(Tint(hex, role));
        brush.Freeze();
        return brush;
    }

    private static ResourceDictionary BuildSingularity(ResourceDictionary hermes)
    {
        var curated = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Singularity.xaml", UriKind.Absolute) };
        var result = new ResourceDictionary();
        foreach (DictionaryEntry entry in hermes)
        {
            result[entry.Key] = curated.Contains(entry.Key)
                ? curated[entry.Key]
                : Convert(entry.Value, ThemeColors.RoleForKey(entry.Key as string ?? ""));
        }
        foreach (DictionaryEntry entry in curated)
            if (!result.Contains(entry.Key)) result[entry.Key] = entry.Value;
        return result;
    }

    /// <summary>Cópia de um pincel do Hermes com as cores do Singularity (para desenhos feitos em código).</summary>
    public static Brush Recolor(Brush brush, ColorRole role) => (Brush)Convert(brush, role)!;

    private static Color Map(Color c, ColorRole role)
    {
        var (a, r, g, b) = ThemeColors.ToSingularity(c.A, c.R, c.G, c.B, role);
        return Color.FromArgb(a, r, g, b);
    }

    /// <summary>Copia um recurso da paleta do Hermes trocando cada cor pelo par escuro.</summary>
    private static object? Convert(object? value, ColorRole role)
    {
        switch (value)
        {
            case Color c:
                return Map(c, role);
            case SolidColorBrush solid:
            {
                var copy = new SolidColorBrush(Map(solid.Color, role)) { Opacity = solid.Opacity };
                copy.Freeze();
                return copy;
            }
            case GradientBrush gradient:
            {
                var copy = gradient.Clone();
                foreach (var stop in copy.GradientStops) stop.Color = Map(stop.Color, role);
                copy.Freeze();
                return copy;
            }
            case DropShadowEffect shadow:
            {
                var copy = shadow.Clone();
                copy.Color = Map(shadow.Color, ColorRole.Glow);
                copy.Freeze();
                return copy;
            }
            case DrawingImage image:
            {
                var copy = image.Clone();
                if (copy.Drawing is Drawing drawing) ConvertDrawing(drawing);
                copy.Freeze();
                return copy;
            }
            default:
                return value;
        }
    }

    private static void ConvertDrawing(Drawing drawing)
    {
        switch (drawing)
        {
            case DrawingGroup group:
                foreach (var child in group.Children) ConvertDrawing(child);
                break;
            case GeometryDrawing geometry:
                if (geometry.Brush is Brush fill && !IsTransparent(fill)) geometry.Brush = (Brush?)Convert(fill, ColorRole.Background);
                if (geometry.Pen?.Brush is Brush stroke) geometry.Pen.Brush = (Brush?)Convert(stroke, ColorRole.Border);
                break;
        }
    }

    private static bool IsTransparent(Brush brush) => brush is SolidColorBrush { Color.A: 0 };
}
