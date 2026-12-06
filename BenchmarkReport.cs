using System.Globalization;

namespace ResetExplode;

/// <summary>Como uma medida mudou do "antes" para o "depois".</summary>
public enum MetricTrend
{
    /// <summary>Melhorou além do ruído de medição.</summary>
    Better,
    /// <summary>Mudou dentro do ruído — na prática, igual (não prometemos ganho que é só variação).</summary>
    Same,
    /// <summary>Piorou — mostrado com honestidade, nunca escondido.</summary>
    Worse,
}

/// <summary>O tom do veredito geral, para a cor e o texto do resumo.</summary>
public enum BenchmarkVerdict { Better, Neutral, Worse }

/// <summary>Uma linha da comparação antes/depois.</summary>
public sealed record MetricDiff(string Label, string BeforeText, string AfterText, string DeltaText, MetricTrend Trend, bool Key);

/// <summary>
/// Matemática pura do teste honesto: percentis do jitter, o índice de responsividade a partir das medidas, e a
/// comparação antes/depois com um piso de ruído para não vender melhora que é só variação de medição.
/// </summary>
public static class BenchmarkReport
{
    /// <summary>Percentil (0–100) por interpolação linear; lista vazia vira 0.</summary>
    public static double Percentile(IReadOnlyList<double> samples, double p)
    {
        if (samples.Count == 0) return 0;
        var sorted = samples.ToList();
        sorted.Sort();
        if (sorted.Count == 1) return sorted[0];
        double rank = Math.Clamp(p, 0, 100) / 100.0 * (sorted.Count - 1);
        int lo = (int)Math.Floor(rank);
        int hi = (int)Math.Ceiling(rank);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    private static double Map(double value, double best, double worst)
    {
        // best -> 100, worst -> 0, linear e preso a [0,100]. Funciona com best < worst ou best > worst.
        if (best == worst) return 100;
        double t = (value - worst) / (best - worst);
        return Math.Clamp(t * 100.0, 0, 100);
    }

    /// <summary>Índice 0–100 calculado SÓ a partir das medidas (timer, jitter e CPU em repouso). Sempre mostrado junto dos números crus.</summary>
    public static int Responsiveness(PerfSnapshot s)
    {
        double timer = Map(s.TimerResolutionMs, best: 0.5, worst: 15.6);
        double jitter = Map(s.JitterP99Us, best: 300, worst: 3000);
        double cpu = Map(s.CpuBusyPercent, best: 3, worst: 40);
        // O engasgo (jitter) pesa mais, porque é o que a pessoa sente no jogo.
        return (int)Math.Round(jitter * 0.45 + timer * 0.30 + cpu * 0.25);
    }

    /// <summary>Acima disso o PC não está "em repouso" (recém-ligado, programa pesado aberto): medir aí não é comparação justa.</summary>
    public const double RestCpuCeilingPercent = 40;

    /// <summary>Verdadeiro quando a CPU em repouso estava baixa o bastante para a medição valer como baseline.</summary>
    public static bool AtRest(PerfSnapshot s) => s.CpuBusyPercent < RestCpuCeilingPercent;

    /// <summary>
    /// Quando uma das medições foi feita com o PC ocupado (CPU alta, típico de recém-ligado), a comparação não é justa:
    /// devolve o aviso honesto pedindo pra medir de novo com o PC assentado. Nulo quando as duas estão em repouso.
    /// </summary>
    public static string? MeasurementCaveat(PerfSnapshot before, PerfSnapshot after)
    {
        bool b = AtRest(before), a = AtRest(after);
        if (b && a) return null;
        string which = !b && !a ? "As duas medições foram feitas"
            : !a ? "A medição “depois” foi feita"
            : "A medição “antes” foi feita";
        double cpu = !a ? after.CpuBusyPercent : before.CpuBusyPercent;
        return which + " com o PC ocupado (CPU " + Pct(cpu) + "), provavelmente recém-ligado. "
             + "Isso não é uma comparação justa: espere o PC assentar (uns minutos depois de ligar, sem programas pesados abertos) e meça de novo.";
    }

    /// <summary>Melhor/igual/pior, com um piso de ruído: diferença menor que ele conta como igual.</summary>
    public static MetricTrend Trend(double before, double after, bool higherIsBetter, double noise)
    {
        double diff = after - before;
        if (Math.Abs(diff) <= noise) return MetricTrend.Same;
        bool up = diff > 0;
        return up == higherIsBetter ? MetricTrend.Better : MetricTrend.Worse;
    }

    private static string Signed(double delta, string unit)
    {
        string s = delta.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');
        return (delta > 0 ? "+" : "") + s + unit;
    }

    /// <summary>A tabela antes/depois, da medida mais "sentida" para a menos.</summary>
    public static IReadOnlyList<MetricDiff> Compare(PerfSnapshot before, PerfSnapshot after)
    {
        int rb = Responsiveness(before), ra = Responsiveness(after);
        double noiseJ50 = Math.Max(50, before.JitterP50Us * 0.10);
        double noiseJ99 = Math.Max(80, before.JitterP99Us * 0.10);

        return new[]
        {
            new MetricDiff("Índice de responsividade", rb.ToString(), ra.ToString(),
                Signed(ra - rb, ""), Trend(rb, ra, higherIsBetter: true, noise: 2), Key: true),
            new MetricDiff("Pior caso (engasgo, p99)", Us(before.JitterP99Us), Us(after.JitterP99Us),
                Signed(after.JitterP99Us - before.JitterP99Us, " µs"), Trend(before.JitterP99Us, after.JitterP99Us, false, noiseJ99), Key: true),
            new MetricDiff("Atraso típico (p50)", Us(before.JitterP50Us), Us(after.JitterP50Us),
                Signed(after.JitterP50Us - before.JitterP50Us, " µs"), Trend(before.JitterP50Us, after.JitterP50Us, false, noiseJ50), Key: false),
            new MetricDiff("Timer do sistema", Ms(before.TimerResolutionMs), Ms(after.TimerResolutionMs),
                Signed(after.TimerResolutionMs - before.TimerResolutionMs, " ms"), Trend(before.TimerResolutionMs, after.TimerResolutionMs, false, 0.05), Key: true),
            new MetricDiff("CPU em repouso", Pct(before.CpuBusyPercent), Pct(after.CpuBusyPercent),
                Signed(after.CpuBusyPercent - before.CpuBusyPercent, " pts"), Trend(before.CpuBusyPercent, after.CpuBusyPercent, false, 1.5), Key: true),
            new MetricDiff("RAM livre", before.RamFreeMb + " MB", after.RamFreeMb + " MB",
                Signed(after.RamFreeMb - before.RamFreeMb, " MB"), Trend(before.RamFreeMb, after.RamFreeMb, true, 150), Key: false),
            new MetricDiff("Processos rodando", before.Processes.ToString(), after.Processes.ToString(),
                Signed(after.Processes - before.Processes, ""), Trend(before.Processes, after.Processes, false, 2), Key: false),
        };
    }

    private static string Us(double v) => Math.Round(v).ToString("0", CultureInfo.InvariantCulture) + " µs";
    private static string Ms(double v) => v.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',') + " ms";
    private static string Pct(double v) => v.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " %";

    /// <summary>Veredito geral honesto: conta quantas medidas "sentidas" melhoraram vs. pioraram.</summary>
    public static (BenchmarkVerdict Verdict, string Text) Headline(PerfSnapshot before, PerfSnapshot after)
    {
        var key = Compare(before, after).Where(m => m.Key).ToList();
        int better = key.Count(m => m.Trend == MetricTrend.Better);
        int worse = key.Count(m => m.Trend == MetricTrend.Worse);

        if (worse > better)
            return (BenchmarkVerdict.Worse, "Atenção: algumas medidas pioraram depois da mudança. Veja a tabela — nada é escondido.");
        if (better == 0)
            return (BenchmarkVerdict.Neutral, "Pouca diferença — seu PC já estava bem ajustado. A medição é honesta: quando não há ganho, a gente diz.");
        if (better >= 3 && worse == 0)
            return (BenchmarkVerdict.Better, "Seu PC ficou mais responsivo — a diferença está medida, não estimada.");
        return (BenchmarkVerdict.Better, "Melhorou: " + better + (better == 1 ? " medida importante subiu" : " medidas importantes subiram") + " sem nenhuma piorar.");
    }
}
