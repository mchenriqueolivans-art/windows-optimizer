namespace ResetExplode;

/// <summary>
/// Quanto o app inteiro cresce ou encolhe para caber na janela. O desenho foi feito para 1440×900; a escala segue o
/// lado mais apertado, com limites para o texto nunca ficar ilegível (mín. 0,72) nem exagerado (máx. 1,30).
/// </summary>
public static class UiScale
{
    public const double DesignWidth = 1440, DesignHeight = 900;
    public const double Min = 0.72, Max = 1.30;

    /// <summary>Escala inicial para uma janela de <paramref name="width"/>×<paramref name="height"/> (DIPs).</summary>
    public static double ForWindow(double width, double height)
    {
        if (!(width > 0) || !(height > 0)) return 1;
        return Clamp(Math.Min(width / DesignWidth, height / DesignHeight));
    }

    /// <summary>
    /// Ajusta a escala para o Dashboard ocupar a altura da janela: <paramref name="viewport"/> e
    /// <paramref name="extent"/> são a altura visível e a do conteúdo, na escala atual. Encolhe se passou; cresce se
    /// sobra mais de 3% (até <paramref name="ceiling"/>, a escala da janela). Mudanças menores que 1% são ignoradas.
    /// </summary>
    public static double FitToHeight(double scale, double viewport, double extent, double ceiling = Max)
    {
        if (!(viewport > 0) || !(extent > 0)) return scale;
        double ratio = viewport / extent;
        double next;
        if (ratio < 1) next = scale * ratio;                 // não cabe: encolhe na medida exata
        else if (ratio > 1.03) next = Math.Min(ceiling, scale * ratio * 0.99); // sobra espaço: cresce, com folga
        else return scale;
        next = Clamp(next);
        return Math.Abs(next - scale) < 0.01 ? scale : next;
    }

    /// <summary>Tamanho com que a janela abre: ~88% da área de trabalho do monitor, sem passar das bordas.</summary>
    public static (double Width, double Height) StartSize(double workWidth, double workHeight)
    {
        double w = Math.Round(workWidth * 0.88), h = Math.Round(workHeight * 0.90);
        // Proporção parecida com a do desenho (16:10): em monitor ultrawide não abre esticada demais.
        w = Math.Min(w, Math.Round(h * 1.9));
        return (Math.Min(w, workWidth - 16), Math.Min(h, workHeight - 16));
    }

    public static double Clamp(double scale) => Math.Round(Math.Clamp(scale, Min, Max), 3);
}
