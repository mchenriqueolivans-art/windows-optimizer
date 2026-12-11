namespace ResetExplode;

/// <summary>Papel de uma cor na tela: decide como ela vira no tema escuro.</summary>
public enum ColorRole { Background, Foreground, Border, Glow }

/// <summary>
/// Paletas escuras do app. As cores de base continuam escritas no Themes/Hermes.xaml (o desenho original, branco e
/// azul); esta parte é pura (sem WPF) e converte cada cor clara no par escuro, pelo papel dela.
/// HIDRA (padrão, 11 Dez 2026): preto absoluto, vidro escuro e verde esmeralda. Singularity: preto, roxo e neon.
/// Fundos claros viram superfícies quase pretas; texto escuro vira claro; azul vira a cor de destaque do tema;
/// cores de aviso (verde, âmbar, vermelho) ficam com a mesma cor, só mais acesas.
/// O tema branco do Hermes não aparece mais (pedido do dono, 11 Dez 2026: "o que era branco vira o verde").
/// </summary>
public static class ThemeColors
{
    public const string HidraId = "hidra";
    public const string SingularityId = "singularity";
    /// <summary>Valor antigo salvo nas configurações (tema branco); hoje abre o HIDRA.</summary>
    public const string HermesId = "hermes";

    /// <summary>Normaliza o valor salvo nas configurações (qualquer coisa estranha, inclusive o antigo "hermes", abre o HIDRA).</summary>
    public static string Normalize(string? id) =>
        string.Equals(id, SingularityId, StringComparison.OrdinalIgnoreCase) ? SingularityId : HidraId;

    public static string Toggle(string? id) => Normalize(id) == SingularityId ? HidraId : SingularityId;

    /// <summary>Roxo base do Singularity (matiz em graus).</summary>
    public const double VioletHue = 266;

    /// <summary>Verde esmeralda do HIDRA (#00D68F ≈ 160°).</summary>
    public const double EmeraldHue = 160;

    /// <summary>Uma paleta escura: matiz de destaque, matiz e saturação dos cinzas e como cada matiz do Hermes muda.</summary>
    public sealed record DarkPalette(double AccentHue, double NeutralHue, double NeutralMinSat, double LightSurfaceSat, Func<double, double> MapHue);

    public static readonly DarkPalette Singularity = new(VioletHue, VioletHue, 0.16, 0.30, MapHueSingularity);

    /// <summary>
    /// HIDRA: cinzas frios quase neutros (#090B0D, #171C20, #30383D), azul vira esmeralda e o roxo vira turquesa
    /// (a segunda série do gráfico). Saturação baixa nos fundos para não virar "neon em tudo".
    /// </summary>
    public static readonly DarkPalette Hidra = new(EmeraldHue, 205, 0.10, 0.16, MapHueHidra);

    public static DarkPalette For(string? id) => Normalize(id) == SingularityId ? Singularity : Hidra;

    /// <summary>Converte ARGB do Hermes para o Singularity (mantido para os desenhos e testes antigos).</summary>
    public static (byte A, byte R, byte G, byte B) ToSingularity(byte a, byte r, byte g, byte b, ColorRole role) =>
        ToDark(a, r, g, b, role, Singularity);

    /// <summary>Converte ARGB do Hermes para o HIDRA (preto, vidro escuro e esmeralda).</summary>
    public static (byte A, byte R, byte G, byte B) ToHidra(byte a, byte r, byte g, byte b, ColorRole role) =>
        ToDark(a, r, g, b, role, Hidra);

    /// <summary>Converte ARGB do Hermes para a paleta escura pedida.</summary>
    public static (byte A, byte R, byte G, byte B) ToDark(byte a, byte r, byte g, byte b, ColorRole role, DarkPalette p)
    {
        var (h, s, l) = ToHsl(r, g, b);
        // Croma (máx - mín): mede cor de verdade. A saturação do HSL engana nos tons escuros (#172033 dá 38%).
        var chroma = (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255.0;

        // Preto translúcido (sombras, véus escuros): continua igual.
        if (l < 0.10 && chroma < 0.15) return (a, r, g, b);

        // Branco translúcido fraco é brilho de vidro: no escuro continua branco, bem mais discreto.
        if (a < 0xFF && l > 0.90 && chroma < 0.20 && a <= 0x80 && role != ColorRole.Foreground)
            return ((byte)Math.Round(a * 0.30), 0xFF, 0xFF, 0xFF);

        switch (role)
        {
            case ColorRole.Foreground:
                if (chroma < 0.16)
                {
                    if (l > 0.85) return (a, r, g, b); // texto branco em cima de botão colorido
                    var nl = Math.Max(0.97 - l * 0.78, 0.56);
                    return Rgb(a, p.NeutralHue, Math.Min(s, p == Hidra ? 0.06 : 0.22), nl);
                }
                return Rgb(a, p.MapHue(h), Math.Max(s, 0.72), Math.Clamp(Math.Max(l, 0.70), 0, 0.86));

            case ColorRole.Border:
                if (l > 0.70 && chroma < 0.16)               // borda clara neutra: fio de luz branco
                    return ((byte)Math.Round(a * 0.13), 0xFF, 0xFF, 0xFF);
                if (l > 0.70)                           // borda colorida clara: fio da mesma cor (azul vira o destaque)
                    return Rgb((byte)Math.Round(a * 0.55), p.MapHue(h), Math.Max(s, 0.75), 0.68);
                if (chroma < 0.16)                      // borda cinza média
                    return ((byte)Math.Round(a * 0.24), 0xFF, 0xFF, 0xFF);
                return Rgb(a, p.MapHue(h), Math.Max(s, 0.70), Math.Clamp(Math.Max(l, 0.62), 0, 0.80));

            case ColorRole.Glow:
                return Rgb(a, p.MapHue(h), Math.Max(s, 0.70), Math.Clamp(l, 0.45, 0.65));

            default: // fundo
                if (l > 0.85)                           // superfícies claras e "washes"
                {
                    var tinted = chroma >= 0.05 && !IsBlueFamily(h) ? p.MapHue(h) : p.NeutralHue;
                    var ns = chroma >= 0.05 && !IsBlueFamily(h) ? Math.Min(0.55, s * 0.55) : p.LightSurfaceSat;
                    return Rgb(a, tinted, ns, 0.035 + (1 - l) * 0.85);
                }
                if (chroma < 0.16)                      // cinzas
                {
                    var nl = l < 0.35 ? l * 0.60 + 0.02 : 0.10 + (1 - l) * 0.45;
                    return Rgb(a, p.NeutralHue, Math.Max(s, p.NeutralMinSat), nl);
                }
                return Rgb(a, p.MapHue(h), s, Math.Clamp(l, 0.40, 0.62)); // preenchimentos coloridos
        }
    }

    public static bool IsBlueFamily(double hue) => hue >= 195 && hue <= 250;

    /// <summary>Azul vira roxo; ciano fica ciano (neon); o resto não muda de cor.</summary>
    public static double MapHue(double hue) => MapHueSingularity(hue);

    private static double MapHueSingularity(double hue)
    {
        if (hue >= 205 && hue <= 250) return VioletHue + (hue - 225) * 0.35;
        if (hue >= 195 && hue < 205) return 195 + (hue - 195) * 6.5;  // transição suave até o roxo
        return hue;
    }

    /// <summary>HIDRA: azul vira esmeralda, ciano vira turquesa, roxo/violeta vira turquesa; o resto não muda.</summary>
    private static double MapHueHidra(double hue)
    {
        if (hue >= 205 && hue <= 250) return EmeraldHue + (hue - 225) * 0.20;
        if (hue >= 180 && hue < 205) return 174;                      // ciano → turquesa
        if (hue > 250 && hue <= 300) return 172;                      // roxo do Hermes → turquesa
        return hue;
    }

    public static (double H, double S, double L) ToHsl(byte r, byte g, byte b)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
        double l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == rf ? (gf - bf) / d + (gf < bf ? 6 : 0) : max == gf ? (bf - rf) / d + 2 : (rf - gf) / d + 4;
        return (h * 60, s, l);
    }

    public static (byte A, byte R, byte G, byte B) Rgb(byte a, double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360 / 360;
        s = Math.Clamp(s, 0, 1); l = Math.Clamp(l, 0, 1);
        if (s < 1e-9) { var v = (byte)Math.Round(l * 255); return (a, v, v, v); }
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        return (a, Channel(p, q, h + 1.0 / 3), Channel(p, q, h), Channel(p, q, h - 1.0 / 3));
    }

    private static byte Channel(double p, double q, double t)
    {
        if (t < 0) t += 1; if (t > 1) t -= 1;
        double v = t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        return (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
    }

    /// <summary>Papel de uma chave da paleta pelo nome (C.fg.FF… ou nomes como Fg, Line, VioletEdge).</summary>
    public static ColorRole RoleForKey(string key)
    {
        if (key.Length > 5 && (key.StartsWith("C.") || key.StartsWith("B.")))
        {
            var part = key.Split('.')[1];
            return part switch { "fg" => ColorRole.Foreground, "bd" => ColorRole.Border, "glow" => ColorRole.Glow, _ => ColorRole.Background };
        }
        if (key is "Fg" or "Muted" or "Faint" or "OnPrimary") return ColorRole.Foreground;
        if (key.EndsWith("Edge") || key.StartsWith("Line")) return ColorRole.Border;
        if (key.EndsWith("Glow") || key.EndsWith("Shadow")) return ColorRole.Glow;
        return ColorRole.Background;
    }
}
