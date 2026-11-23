using System.Globalization;

namespace ResetExplode;

/// <summary>
/// Identidade da inicialização do Windows: o instante do boot do kernel em UTC (agora menos o tempo ligado), igual em
/// qualquer fuso e sem consulta ao WMI. A Inicialização Rápida não conta como reinício: "desligar e ligar" retoma o
/// kernel e o tempo ligado continua contando; só "Reiniciar" começa um boot novo.
/// </summary>
public static class BootIdentity
{
    public const string UtcPrefix = "bootutc:";

    /// <summary>Diferença aceita para o mesmo boot (acerto do relógio pela internet logo depois de ligar).</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(90);

    public static string FromUtc(DateTimeOffset bootUtc) =>
        UtcPrefix + bootUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>O instante de uma identidade: a nova ("bootutc:segundos") ou o texto antigo do WMI (<c>yyyyMMddHHmmss.ffffff±MMM</c>).</summary>
    public static DateTimeOffset? ToUtc(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (id.StartsWith(UtcPrefix, StringComparison.Ordinal))
            return long.TryParse(id[UtcPrefix.Length..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;
        if (id.Length < 25 || id[14] != '.') return null;
        if (!DateTime.TryParseExact(id[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return null;
        var sign = id[21];
        if (sign is not ('+' or '-') || !int.TryParse(id[22..25], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)) return null;
        var offset = TimeSpan.FromMinutes(sign == '-' ? -minutes : minutes);
        return new DateTimeOffset(local, TimeSpan.Zero) - offset;
    }

    /// <summary>
    /// A inicialização atual. Quando o ciclo já guardou este mesmo boot (dentro da tolerância, em qualquer formato),
    /// devolve exatamente o texto guardado, para as comparações do ciclo continuarem iguais.
    /// </summary>
    public static string Current(OptimizationLifecycle? lifecycle, DateTimeOffset utcNow, long uptimeMilliseconds)
    {
        var boot = utcNow - TimeSpan.FromMilliseconds(uptimeMilliseconds);
        if (lifecycle is not null)
            foreach (var stored in new[] { lifecycle.PreparationBootId, lifecycle.CompletionBootId, lifecycle.GameModeUsedBootId })
                if (ToUtc(stored) is { } instant && (instant - boot).Duration() <= Tolerance)
                    return stored!;
        return FromUtc(boot);
    }
}
