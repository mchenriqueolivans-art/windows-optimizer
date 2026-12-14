using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>
/// Pedido do dono (14 Dez 2026): para AMD, levar direto à página do MODELO, onde fica o instalador completo
/// (AMD Software: Adrenalin Edition). O botão grande "Baixe os drivers do Windows" da página geral baixa o instalador
/// pequeno de detecção automática, que travou e deu "acesso negado" no PC de um amigo do dono (Ryzen 5 5600GT).
/// Só monta endereço de famílias conferidas no site da AMD (14 Dez): Ryzen 3000–9000 e Radeon RX 6000–9000.
/// Fora disso, a página geral (com o passo a passo pedindo o instalador completo). Puro.
/// </summary>
public static class AmdDriverPage
{
    public const string Generic = "https://www.amd.com/pt/support/download/drivers.html";
    const string Base = "https://www.amd.com/pt/support/downloads/drivers.html/";

    static readonly Regex Rx = new(@"\bRX\s+([6-9])(\d{3})(?:\s+(XTX|XT|GRE))?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Ryzen = new(@"\bRyzen\s+([3579])\s+([3-9])(\d{3})([A-Z0-9]{0,4})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Página do modelo: placa Radeon RX pelo nome da placa; vídeo integrado pelo processador Ryzen. Null se não der.</summary>
    public static string? ProductUrl(string gpuText, string? cpuName)
    {
        var rx = Rx.Match(gpuText ?? "");
        if (rx.Success)
        {
            var suffix = rx.Groups[3].Success ? "-" + rx.Groups[3].Value.ToLowerInvariant() : "";
            return $"{Base}graphics/radeon-rx/radeon-rx-{rx.Groups[1].Value}000-series/amd-radeon-rx-{rx.Groups[1].Value}{rx.Groups[2].Value}{suffix}.html";
        }
        // Placa AMD dedicada que não reconheci: não chuta pelo processador.
        if (Regex.IsMatch(gpuText ?? "", @"\b(RX|Vega\s*\d{2}|R[579]|HD)\b", RegexOptions.IgnoreCase)) return null;
        if (string.IsNullOrWhiteSpace(cpuName) || Regex.IsMatch(cpuName, @"\bPRO\b", RegexOptions.IgnoreCase)) return null;
        var r = Ryzen.Match(cpuName);
        if (!r.Success) return null;
        var model = (r.Groups[2].Value + r.Groups[3].Value + r.Groups[4].Value).ToLowerInvariant();
        return $"{Base}processors/ryzen/ryzen-{r.Groups[2].Value}000-series/amd-ryzen-{r.Groups[1].Value}-{model}.html";
    }
}
