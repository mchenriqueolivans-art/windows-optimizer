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

    /// <summary>
    /// Notebook na bateria solta o timer fino (3 Dez 2026): 0,5 ms acorda o processador 2000 vezes por segundo e drena a
    /// bateria, e jogo na bateria já roda limitado. Ao voltar para a tomada, o app segura de novo sozinho.
    /// </summary>
    public static bool ShouldHold(bool wanted, bool onBattery) => wanted && !onBattery;
}
