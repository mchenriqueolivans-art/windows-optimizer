using System.Collections;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ResetExplode;

/// <summary>
/// Troca a paleta do app em tempo real: HIDRA (padrão: preto, vidro escuro e verde esmeralda) ou Singularity
/// (preto, roxo e neon). As duas são escuras: Themes/Hermes.xaml guarda o desenho original (branco e azul) e cada
/// tema = o arquivo dele (cores escolhidas à mão) + o resto da paleta do Hermes convertido por <see cref="ThemeColors"/>.
/// Tudo que usa DynamicResource muda na hora; partes montadas em código escutam <see cref="Changed"/>.
/// </summary>
public static class ThemeManager
{
    private static ResourceDictionary? _hermes;
    private static readonly Dictionary<string, ResourceDictionary> _built = new();
    private static ResourceDictionary? _active;
    private static string _currentId = ThemeColors.HidraId;

    public static bool IsSingularity => _currentId == ThemeColors.SingularityId;
    /// <summary>Sempre verdadeiro hoje: os dois temas são escuros (o branco do Hermes não aparece mais).</summary>
    public static bool IsDark => true;
    public static string CurrentId => _currentId;

    /// <summary>Depois que a paleta trocou (no thread da interface).</summary>
    public static event EventHandler? Changed;

    public static void Apply(string? id)
    {
        var normalized = ThemeColors.Normalize(id);
        var app = Application.Current;
        if (app is null) return;
        var merged = app.Resources.MergedDictionaries;
        _hermes ??= merged.FirstOrDefault(d => d.Source?.OriginalString.EndsWith("Themes/Hermes.xaml", StringComparison.OrdinalIgnoreCase) == true)
                    ?? throw new InvalidOperationException("Paleta Themes/Hermes.xaml não está no App.xaml.");
        _active ??= _hermes;
        if (!_built.TryGetValue(normalized, out var next))
        {
            next = Build(_hermes, normalized);
            _built[normalized] = next;
        }
        if (!ReferenceEquals(next, _active))
        {
            var index = merged.IndexOf(_active);
            if (index < 0) index = 0;
            merged[index] = next;
            _active = next;
        }
        var changed = _currentId != normalized;
        _currentId = normalized;
        if (changed) Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Cor fixa escrita em código (desenhada para o branco do Hermes): vira o par escuro do tema atual.</summary>
    public static Color Tint(Color c, ColorRole role) => Map(c, role);

    public static Color Tint(string hex, ColorRole role) => Tint((Color)ColorConverter.ConvertFromString(hex), role);

    public static SolidColorBrush Brush(string hex, ColorRole role)
    {
        var brush = new SolidColorBrush(Tint(hex, role));
        brush.Freeze();
        return brush;
    }

    private static ResourceDictionary Build(ResourceDictionary hermes, string id)
    {
        var file = id == ThemeColors.SingularityId ? "Singularity" : "Hidra";
        var curated = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{file}.xaml", UriKind.Absolute) };
        var palette = ThemeColors.For(id);
        var result = new ResourceDictionary();
        foreach (DictionaryEntry entry in hermes)
        {
            result[entry.Key] = curated.Contains(entry.Key)
                ? curated[entry.Key]
                : Convert(entry.Value, ThemeColors.RoleForKey(entry.Key as string ?? ""), palette);
        }
        foreach (DictionaryEntry entry in curated)
            if (!result.Contains(entry.Key)) result[entry.Key] = entry.Value;
        return result;
    }

    /// <summary>Cópia de um pincel do Hermes com as cores do Singularity (para desenhos feitos em código).</summary>
    public static Brush Recolor(Brush brush, ColorRole role) => (Brush)Convert(brush, role, ThemeColors.For(_currentId))!;

    private static Color Map(Color c, ColorRole role) => Map(c, role, ThemeColors.For(_currentId));

    private static Color Map(Color c, ColorRole role, ThemeColors.DarkPalette palette)
    {
        var (a, r, g, b) = ThemeColors.ToDark(c.A, c.R, c.G, c.B, role, palette);
        return Color.FromArgb(a, r, g, b);
    }

    /// <summary>Copia um recurso da paleta do Hermes trocando cada cor pelo par escuro.</summary>
    private static object? Convert(object? value, ColorRole role, ThemeColors.DarkPalette palette)
    {
        switch (value)
        {
            case Color c:
                return Map(c, role, palette);
            case SolidColorBrush solid:
            {
                var copy = new SolidColorBrush(Map(solid.Color, role, palette)) { Opacity = solid.Opacity };
                copy.Freeze();
                return copy;
            }
            case GradientBrush gradient:
            {
                var copy = gradient.Clone();
                foreach (var stop in copy.GradientStops) stop.Color = Map(stop.Color, role, palette);
                copy.Freeze();
                return copy;
            }
            case DropShadowEffect shadow:
            {
                var copy = shadow.Clone();
                copy.Color = Map(shadow.Color, ColorRole.Glow, palette);
                copy.Freeze();
                return copy;
            }
            case DrawingImage image:
            {
                var copy = image.Clone();
                if (copy.Drawing is Drawing drawing) ConvertDrawing(drawing, palette);
                copy.Freeze();
                return copy;
            }
            default:
                return value;
        }
    }

    private static void ConvertDrawing(Drawing drawing, ThemeColors.DarkPalette palette)
    {
        switch (drawing)
        {
            case DrawingGroup group:
                foreach (var child in group.Children) ConvertDrawing(child, palette);
                break;
            case GeometryDrawing geometry:
                if (geometry.Brush is Brush fill && !IsTransparent(fill)) geometry.Brush = (Brush?)Convert(fill, ColorRole.Background, palette);
                if (geometry.Pen?.Brush is Brush stroke) geometry.Pen.Brush = (Brush?)Convert(stroke, ColorRole.Border, palette);
                break;
        }
    }

    private static bool IsTransparent(Brush brush) => brush is SolidColorBrush { Color.A: 0 };
}
