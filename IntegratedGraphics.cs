using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>
/// PC só com vídeo integrado (dono, 14 Dez 2026): Ryzen com Radeon integrado (ex.: 5600GT) ou Intel UHD/Iris, sem placa
/// dedicada. Aí o processador divide energia e calor com o vídeo, e o pacote agressivo (timer 0,5 ms segurado, tick
/// dinâmico desligado, MMCSS sem soneca, jogo em prioridade Alta, Desempenho máximo) pode virar CPU alta e engasgo
/// do mouse — relato de um jogador com 5600GT. Nesse PC o HIDRA aplica a versão leve. Puro (o nome vem do DXGI).
/// </summary>
public static class IntegratedGraphics
{
    // 14 Dez 2026: entram também os nomes de APU que ficavam de fora — Ryzen 2200G/2400G/3400G ("Radeon RX Vega 11
    // Graphics"), A8/A10/A12 ("Radeon R7 Graphics"), Ryzen AI Max ("Radeon 8060S") e Intel Core Ultra ("Intel(R)
    // Graphics", "Intel(R) Arc(TM) Graphics", "Arc(TM) 140V GPU"). Placa separada continua fora: o número do Vega vai
    // só até 11 (Vega 56/64 são placas), R7 só sem modelo ("R7 250" é placa) e Arc só sem a letra A/B (A750, B580...).
    static readonly Regex Integrated = new(
        @"^(AMD\s+)?Radeon\s*(\(TM\))?\s+(Graphics|Vega\s*\d*\s*Graphics|RX\s+Vega\s+([2-9]|1[01])\s+Graphics|R[2-8]\s+Graphics|HD\s+\d{4}[DG]|\d{3,4}[MS](\s+Graphics)?)$" +
        @"|\bIntel(\(R\))?\s+(UHD|Iris(?!.*\bMAX\b)|HD)\b" +
        @"|^Intel(\(R\))?\s+(Graphics|Arc(\(TM\))?\s+(Graphics|1[0-9]0[VT](\s+GPU\b.*)?|B3[0-9]0\s+GPU\b.*))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static readonly Regex Software = new(@"Microsoft Basic|Basic Render|Remote Display|Virtual", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Verdadeiro quando há placa e TODAS as placas de verdade são integradas.</summary>
    public static bool Only(IEnumerable<string?>? gpuNames)
    {
        var real = (gpuNames ?? Array.Empty<string?>()).Select(n => (n ?? "").Trim())
            .Where(n => n.Length > 0 && !Software.IsMatch(n)).ToArray();
        return real.Length > 0 && real.All(n => Integrated.IsMatch(n));
    }

    public const string SkipReason = "Vídeo integrado: ajuste fora para não pesar o processador (versão leve do HIDRA).";
}
