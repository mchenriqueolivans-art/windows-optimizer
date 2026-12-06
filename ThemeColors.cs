namespace ResetExplode;

/// <summary>Papel de uma cor na tela: decide como ela vira no tema escuro.</summary>
public enum ColorRole { Background, Foreground, Border, Glow }

/// <summary>
/// Tema Singularity (preto, roxo e neon, a cara do antigo NEX). O tema Hermes é o original (branco e azul).
/// Esta parte é pura (sem WPF): converte uma cor clara do Hermes no par escuro, pelo papel dela.
/// Fundos claros viram superfícies quase pretas com um toque de roxo; texto escuro vira claro;
/// azul vira roxo; cores de aviso (verde, âmbar, vermelho) ficam com a mesma cor, só mais acesas.
/// </summary>
public static class ThemeColors
{
    public const string HermesId = "hermes";
    public const string SingularityId = "singularity";

    /// <summary>Normaliza o valor salvo nas configurações (qualquer coisa estranha volta ao Hermes).</summary>
    public static string Normalize(string? id) =>
        string.Equals(id, SingularityId, StringComparison.OrdinalIgnoreCase) ? SingularityId : HermesId;

    public static string Toggle(string? id) => Normalize(id) == SingularityId ? HermesId : SingularityId;

    /// <summary>Roxo base do Singularity (matiz em graus).</summary>
    public const double VioletHue = 266;

    /// <summary>Converte ARGB do Hermes para o Singularity.</summary>
    public static (byte A, byte R, byte G, byte B) ToSingularity(byte a, byte r, byte g, byte b, ColorRole role)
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
                    return Rgb(a, VioletHue, Math.Min(s, 0.22), nl);
                }
                return Rgb(a, MapHue(h), Math.Max(s, 0.72), Math.Clamp(Math.Max(l, 0.70), 0, 0.86));

            case ColorRole.Border:
                if (l > 0.70 && chroma < 0.16)               // borda clara neutra: fio de luz branco
                    return ((byte)Math.Round(a * 0.13), 0xFF, 0xFF, 0xFF);
                if (l > 0.70)                           // borda colorida clara: fio da mesma cor (azul vira roxo)
                    return Rgb((byte)Math.Round(a * 0.55), MapHue(h), Math.Max(s, 0.75), 0.68);
                if (chroma < 0.16)                      // borda cinza média
                    return ((byte)Math.Round(a * 0.24), 0xFF, 0xFF, 0xFF);
                return Rgb(a, MapHue(h), Math.Max(s, 0.70), Math.Clamp(Math.Max(l, 0.62), 0, 0.80));

            case ColorRole.Glow:
                return Rgb(a, MapHue(h), Math.Max(s, 0.70), Math.Clamp(l, 0.45, 0.65));

            default: // fundo
                if (l > 0.85)                           // superfícies claras e "washes"
                {
                    var tinted = chroma >= 0.05 && !IsBlueFamily(h) ? h : VioletHue;
                    var ns = chroma >= 0.05 && !IsBlueFamily(h) ? Math.Min(0.55, s * 0.55) : 0.30;
                    return Rgb(a, tinted, ns, 0.035 + (1 - l) * 0.85);
                }
                if (chroma < 0.16)                      // cinzas
                {
                    var nl = l < 0.35 ? l * 0.60 + 0.02 : 0.10 + (1 - l) * 0.45;
                    return Rgb(a, VioletHue, Math.Max(s, 0.16), nl);
                }
                return Rgb(a, MapHue(h), s, Math.Clamp(l, 0.40, 0.62)); // preenchimentos coloridos
        }
    }

    public static bool IsBlueFamily(double hue) => hue >= 195 && hue <= 250;

    /// <summary>Azul vira roxo; ciano fica ciano (neon); o resto não muda de cor.</summary>
    public static double MapHue(double hue)
    {
        if (hue >= 205 && hue <= 250) return VioletHue + (hue - 225) * 0.35;
        if (hue >= 195 && hue < 205) return 195 + (hue - 195) * 6.5;  // transição suave até o roxo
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
