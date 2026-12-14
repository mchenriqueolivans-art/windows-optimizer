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
    static readonly Regex Integrated = new(
        @"^(AMD\s+)?Radeon(\(TM\))?\s+(Graphics|Vega\s*\d*\s*Graphics|\d{3,4}M(\s+Graphics)?)$" +
        @"|\bIntel(\(R\))?\s+(UHD|Iris|HD)\b",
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
