using ResetExplode;

/// <summary>Teste honesto de desempenho: percentis, índice, comparação com piso de ruído e veredito sem forjar ganho.</summary>
static class BenchmarkChecks
{
    public static void Run(Action<bool, string> check)
    {
        // Percentil por interpolação; lista vazia vira 0.
        var s = new double[] { 10, 20, 30, 40, 50 };
        check(BenchmarkReport.Percentile(s, 0) == 10 && BenchmarkReport.Percentile(s, 100) == 50
              && BenchmarkReport.Percentile(s, 50) == 30 && BenchmarkReport.Percentile(Array.Empty<double>(), 99) == 0,
            "Benchmark: percentil interpola e a lista vazia dá 0");

        // Piso de ruído: diferença pequena conta como igual; não vendemos variação como ganho.
        check(BenchmarkReport.Trend(before: 100, after: 99, higherIsBetter: false, noise: 5) == MetricTrend.Same,
            "Benchmark: diferença dentro do ruído é 'igual' (não inventa melhora)");
        check(BenchmarkReport.Trend(100, 80, higherIsBetter: false, noise: 5) == MetricTrend.Better
              && BenchmarkReport.Trend(100, 130, higherIsBetter: false, noise: 5) == MetricTrend.Worse,
            "Benchmark: acima do ruído, melhora e piora são reconhecidas (menor é melhor)");
        check(BenchmarkReport.Trend(50, 70, higherIsBetter: true, noise: 5) == MetricTrend.Better
              && BenchmarkReport.Trend(70, 50, higherIsBetter: true, noise: 5) == MetricTrend.Worse,
            "Benchmark: para 'maior é melhor', o sentido inverte certo");

        // Índice 0–100 a partir das medidas, preso aos limites.
        var great = new PerfSnapshot(0, 2, 4000, 16000, 120, 0.5, 200, 250);
        var awful = new PerfSnapshot(0, 45, 14000, 16000, 320, 15.6, 3500, 4000);
        int ig = BenchmarkReport.Responsiveness(great), ia = BenchmarkReport.Responsiveness(awful);
        check(ig is >= 0 and <= 100 && ia is >= 0 and <= 100 && ig > ia && ig >= 90 && ia <= 10,
            "Benchmark: índice fica em 0–100 e o PC afiado pontua bem acima do travado");

        // Veredito honesto: PC que melhora de verdade -> 'melhor'; medição idêntica -> 'pouca diferença'; pior -> avisa.
        var better = BenchmarkReport.Headline(awful, great);
        var same = BenchmarkReport.Headline(great, great);
        var worse = BenchmarkReport.Headline(great, awful);
        check(better.Verdict == BenchmarkVerdict.Better, "Benchmark: ganho real vira veredito 'melhorou'");
        check(same.Verdict == BenchmarkVerdict.Neutral, "Benchmark: sem mudança, diz 'pouca diferença' (nunca forja)");
        check(worse.Verdict == BenchmarkVerdict.Worse, "Benchmark: se piorou, o veredito avisa — nada escondido");

        // A tabela marca o que é 'sentido' (Key) e devolve as 7 linhas.
        var rows = BenchmarkReport.Compare(awful, great);
        check(rows.Count == 7 && rows.Any(r => r.Key && r.Label.Contains("responsividade")),
            "Benchmark: a comparação traz as 7 medidas, com o índice entre as principais");

        // PC em repouso: CPU abaixo do teto vale; recém-ligado (CPU alta) não vale como baseline.
        check(BenchmarkReport.AtRest(great) && !BenchmarkReport.AtRest(awful) && BenchmarkReport.RestCpuCeilingPercent == 40,
            "Benchmark: medição com CPU baixa está 'em repouso'; com CPU alta (recém-ligado) não");

        // Aviso honesto: as duas em repouso -> sem aviso; uma ocupada -> aponta QUAL e manda medir de novo assentado.
        check(BenchmarkReport.MeasurementCaveat(great, great) is null,
            "Benchmark: duas medições em repouso não geram aviso");
        var caveatAfter = BenchmarkReport.MeasurementCaveat(great, awful);
        var caveatBefore = BenchmarkReport.MeasurementCaveat(awful, great);
        check(caveatAfter is not null && caveatAfter.Contains("depois") && caveatAfter.Contains("meça de novo"),
            "Benchmark: 'depois' medido com o PC ocupado vira aviso de comparação injusta (não um veredito)");
        check(caveatBefore is not null && caveatBefore.Contains("antes"),
            "Benchmark: 'antes' medido com o PC ocupado também avisa");

        // Grava e lê de volta sem perder nada (sobrevive ao reinício); lixo vira nulo.
        var round = PerfSnapshot.Parse(great.Serialize());
        check(round == great, "Benchmark: serializa e lê de volta idêntico (durável entre reinícios)");
        check(PerfSnapshot.Parse(null) == null && PerfSnapshot.Parse("lixo\nsem=versao") == null,
            "Benchmark: texto ausente ou corrompido vira nulo (não finge um 'antes')");

        // Ajuste de timer (puro): alvo 0,5 ms e tolerância honesta.
        check(TimerTuningPlan.TargetHundredNs == 5000 && TimerTuningPlan.TargetMs == 0.5
              && TimerTuningPlan.Achieved(0.5) && TimerTuningPlan.Achieved(0.6) && !TimerTuningPlan.Achieved(15.6),
            "Timer: alvo 0,5 ms (5000×100 ns); chegar perto conta, 15,6 ms não");
    }
}
