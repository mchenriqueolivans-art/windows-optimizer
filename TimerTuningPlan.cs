namespace ResetExplode;

/// <summary>
/// Decisões puras do ajuste de timer (sem Win32, para teste). Segurar o timer do sistema em 0,5 ms derruba o
/// "engasgo"/latência de verdade — é um ganho real e reversível, não um truque de medição.
/// </summary>
public static class TimerTuningPlan
{
    /// <summary>Alvo em unidades de 100 ns: 0,5 ms = 5000 × 100 ns.</summary>
    public const uint TargetHundredNs = 5000;

    /// <summary>Alvo em milissegundos.</summary>
    public const double TargetMs = 0.5;

    /// <summary>A resolução medida chegou perto do alvo? (o Windows arredonda, então damos uma folga).</summary>
    public static bool Achieved(double measuredMs) => measuredMs <= TargetMs + 0.3;
}
