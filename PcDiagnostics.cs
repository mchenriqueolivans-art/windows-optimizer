using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>Gravidade de um achado do diagnóstico, na ordem em que a tela os mostra (pior primeiro).</summary>
public enum DiagnosticSeverity { Good = 0, Warning = 1, Critical = 2 }

/// <summary>Quem resolve o achado: o app (ao Otimizar/na Inicialização), um passo a passo (hardware/BIOS) ou nada.</summary>
public enum DiagnosticFix { None, AutoFix, Guide }

/// <summary>Um "assassino de FPS" ou problema encontrado no PC, com gravidade e como resolver.</summary>
public sealed record DiagnosticFinding(string Id, string Title, string Detail, DiagnosticSeverity Severity, DiagnosticFix Fix, string? HowTo = null);

/// <summary>Leitura de um pente de memória, já com o que o diagnóstico precisa (puro, sem WMI).</summary>
public sealed record MemoryModuleReading(long CapacityBytes, int RunningSpeed, int RatedSpeed, int PartNumberSpeed, string? Channel);

/// <summary>
/// Diagnóstico do PC (parte PURA): decide os achados a partir de leituras já feitas. Mesma entrada, mesmos achados;
/// nada de WMI, registro ou I/O aqui (isso fica em <see cref="PcDiagnosticsCollector"/>). Detecta "assassinos de FPS
/// escondidos" (RAM em canal único, XMP/EXPO desligado) e inicialização pesada.
/// </summary>
public static class PcDiagnostics
{
    // Velocidades que aparecem no part number do kit (ex.: CMK32GX5M2B6000C30 → 6000). Mesmas do "Meu PC".
    private static readonly Regex SpeedInPart = new(
        @"(?<!\d)(2133|2400|2666|2933|3000|3200|3466|3600|3733|3800|4000|4133|4266|4400|4800|5200|5600|5800|6000|6200|6400|6600|6800|7000|7200|7400|7600|7800|8000|8200|8400|8800)(?!\d)",
        RegexOptions.Compiled);

    private static readonly Regex ChannelInLocator = new(
        @"(?i)(?:channel|chan|ch)[\s_-]*([A-H0-9])|dimm[\s_-]*([A-H])\d|(?:^|[^A-Za-z])([A-H])[12](?:$|[^0-9])",
        RegexOptions.Compiled);

    /// <summary>A velocidade (MT/s) escrita no part number do módulo, ou 0 se não houver. Puro.</summary>
    public static int SpeedFromPartNumber(string? partNumber)
    {
        if (string.IsNullOrWhiteSpace(partNumber)) return 0;
        var m = SpeedInPart.Match(partNumber);
        return m.Success ? int.Parse(m.Value) : 0;
    }

    /// <summary>A letra do canal deduzida do nome do slot (DIMM_A2 → "A"), ou null. Puro.</summary>
    public static string? ChannelFromLocator(string? locator)
    {
        if (string.IsNullOrWhiteSpace(locator)) return null;
        var m = ChannelInLocator.Match(locator);
        if (!m.Success) return null;
        for (int g = 1; g <= 3; g++) if (m.Groups[g].Success) return m.Groups[g].Value.ToUpperInvariant();
        return null;
    }

    /// <summary>Achados de memória (single-channel e XMP/EXPO desligado). Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeMemory(IReadOnlyList<MemoryModuleReading>? modules)
    {
        if (modules is null || modules.Count == 0) yield break;

        // Single-channel: 1 pente, ou 2+ comprovadamente no mesmo canal (só avisa quando dá pra ter certeza).
        bool oneStick = modules.Count == 1;
        bool sameChannel = modules.Count >= 2 && modules.All(m => !string.IsNullOrEmpty(m.Channel))
                           && modules.Select(m => m.Channel).Distinct().Count() < 2;
        if (oneStick || sameChannel)
            yield return new DiagnosticFinding("ram-single-channel", "RAM em canal único (single-channel)",
                oneStick
                    ? "Só um pente de memória está instalado. Em jogos isso costuma custar 10–20% de FPS — a banda da memória vira gargalo (ainda mais com gráficos integrados)."
                    : "Os pentes estão no mesmo canal, então a RAM não roda em dual-channel. Em jogos isso custa FPS.",
                DiagnosticSeverity.Critical, DiagnosticFix.Guide,
                oneStick
                    ? "Instale um segundo pente IGUAL (mesma capacidade e velocidade) no slot do outro canal — veja o manual da placa, normalmente os slots 2 e 4 — para ativar o dual-channel."
                    : "Mova os pentes para os slots de canais diferentes recomendados no manual da placa (normalmente A2 e B2).");

        // XMP/EXPO desligado: roda abaixo da velocidade escrita no part number (mesma margem do "Meu PC": 5%).
        int running = modules.Where(m => m.RunningSpeed > 0).Select(m => m.RunningSpeed).DefaultIfEmpty(0).Min();
        int part = modules.Select(m => m.PartNumberSpeed).DefaultIfEmpty(0).Max();
        int rated = modules.Select(m => m.RatedSpeed).DefaultIfEmpty(0).Max();
        if (running > 0 && part > 0 && running < part * 0.95)
            yield return new DiagnosticFinding("ram-xmp-off", "Memória abaixo da velocidade (XMP/EXPO desligado)",
                $"A RAM roda a {running} MT/s, mas o kit é de {part} MT/s. Sem o perfil XMP (Intel) ou EXPO (AMD) ligado, você perde velocidade de memória — e FPS — de graça.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Entre no BIOS/UEFI (tecla Del ou F2 ao ligar o PC), ative o perfil XMP (ou EXPO/DOCP), salve e reinicie.");
        else if (running > 0 && part == 0 && rated > 0 && running < rated)
            yield return new DiagnosticFinding("ram-below-rated", "Memória abaixo da velocidade nominal",
                $"A RAM roda a {running} de {rated} MT/s. Pode ser o perfil XMP/EXPO desligado na BIOS.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Confira no BIOS/UEFI se o perfil XMP/EXPO está ligado.");
    }

    /// <summary>Achado de inicialização pesada. Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeStartup(int enabledStartupCount)
    {
        if (enabledStartupCount >= 10)
            yield return new DiagnosticFinding("startup-heavy", "Muitos programas na inicialização",
                $"{enabledStartupCount} programas abrem junto com o Windows, deixando o boot mais lento e gastando recursos em segundo plano enquanto você joga.",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                "Desligue os que você não precisa na aba Inicialização (é reversível).");
    }

    /// <summary>Junta os achados de todas as leituras já feitas, pior primeiro. Puro.</summary>
    public static IReadOnlyList<DiagnosticFinding> Analyze(IReadOnlyList<MemoryModuleReading>? modules, int enabledStartupCount) =>
        AnalyzeMemory(modules).Concat(AnalyzeStartup(enabledStartupCount))
            .OrderByDescending(f => f.Severity).ToList();

    /// <summary>Faixa da nota do PC, do pior ao melhor.</summary>
    public enum HealthBand { Weak, Fair, Good, Great }

    /// <summary>A nota do PC: como está agora, até onde o app leva, a faixa e quantas ações o app ainda entrega.</summary>
    public sealed record HealthScore(int Now, int Potential, HealthBand Band, int AppActions);

    // Quanto cada achado desconta da nota (crítico pesa mais que atenção).
    private static int Penalty(DiagnosticFinding f) => f.Severity == DiagnosticSeverity.Critical ? 18 : 8;

    /// <summary>
    /// Nota HONESTA do PC (pura): começa em 100 e só desconta problema real já medido. "Potential" soma de volta
    /// apenas o que o APP entrega sozinho — as 2 otimizações e os achados que ele mesmo corrige (AutoFix) — nunca
    /// hardware ou BIOS, que ficam de fora dos dois e aparecem como dica. Sem número inflado nem "antes" piorado.
    /// </summary>
    public static HealthScore ScoreHealth(bool optimizationApplied, IReadOnlyList<DiagnosticFinding>? findings)
    {
        findings ??= System.Array.Empty<DiagnosticFinding>();

        int optimizationPenalty = optimizationApplied ? 0 : 25;
        int now = Math.Clamp(100 - optimizationPenalty - findings.Sum(Penalty), 5, 100);

        // Só o que o app faz por conta própria: aplicar as 2 otimizações + corrigir os achados AutoFix (ex.: inicialização).
        int appRecoverable = optimizationPenalty + findings.Where(f => f.Fix == DiagnosticFix.AutoFix).Sum(Penalty);
        int appActions = (optimizationApplied ? 0 : 1) + findings.Count(f => f.Fix == DiagnosticFix.AutoFix);
        int potential = Math.Clamp(now + appRecoverable, now, 100);

        var band = now < 50 ? HealthBand.Weak : now < 70 ? HealthBand.Fair : now < 85 ? HealthBand.Good : HealthBand.Great;
        return new HealthScore(now, potential, band, appActions);
    }
}
