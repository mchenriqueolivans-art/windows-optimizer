using System.Globalization;

namespace ResetExplode;

/// <summary>
/// Uma medição de desempenho do PC num instante — tudo medido de verdade, nada estimado. É o "antes" e o "depois"
/// do teste honesto: a pessoa mede, otimiza (pode reiniciar) e mede de novo. Por isso ele é serializável e durável.
/// </summary>
public sealed record PerfSnapshot(
    long TakenAtUnixSeconds,
    double CpuBusyPercent,     // CPU em uso com o PC parado — quanto MENOR, melhor (menos coisa roubando o jogo)
    int RamUsedMb,
    int RamTotalMb,
    int Processes,             // quantos processos rodando — menos costuma ser melhor
    double TimerResolutionMs,  // resolução do timer do sistema: ~0,5 ms é ótimo, 15,6 ms é ruim (menor = mais suave)
    double JitterP50Us,        // atraso típico do agendador em microssegundos — menor = mais responsivo
    double JitterP99Us)        // o 1% pior caso — menor = mais consistente (menos engasgo)
{
    public int RamFreeMb => Math.Max(0, RamTotalMb - RamUsedMb);

    /// <summary>Linhas "chave=valor" — simples e estável para gravar entre reinícios.</summary>
    public string Serialize()
    {
        string n(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        return string.Join("\n", new[]
        {
            "v=1",
            "t=" + TakenAtUnixSeconds.ToString(CultureInfo.InvariantCulture),
            "cpu=" + n(CpuBusyPercent),
            "ramUsed=" + RamUsedMb.ToString(CultureInfo.InvariantCulture),
            "ramTotal=" + RamTotalMb.ToString(CultureInfo.InvariantCulture),
            "proc=" + Processes.ToString(CultureInfo.InvariantCulture),
            "timer=" + n(TimerResolutionMs),
            "jitter50=" + n(JitterP50Us),
            "jitter99=" + n(JitterP99Us),
        });
    }

    /// <summary>Lê o que <see cref="Serialize"/> gravou; devolve nulo se o texto estiver ausente ou corrompido.</summary>
    public static PerfSnapshot? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            var i = line.IndexOf('=');
            if (i > 0) map[line[..i]] = line[(i + 1)..];
        }
        if (!map.TryGetValue("v", out var v) || v != "1") return null;

        double? d(string k) => map.TryGetValue(k, out var s)
            && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : null;
        long? l(string k) => map.TryGetValue(k, out var s)
            && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : null;
        int? n(string k) => l(k) is { } v2 && v2 is >= int.MinValue and <= int.MaxValue ? (int)v2 : null;

        if (l("t") is not { } t || d("cpu") is not { } cpu || n("ramUsed") is not { } ru || n("ramTotal") is not { } rt
            || n("proc") is not { } p || d("timer") is not { } tr || d("jitter50") is not { } j50 || d("jitter99") is not { } j99)
            return null;

        return new PerfSnapshot(t, cpu, ru, rt, p, tr, j50, j99);
    }
}
