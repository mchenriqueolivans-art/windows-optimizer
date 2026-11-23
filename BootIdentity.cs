using System.Globalization;

namespace ResetExplode;

/// <summary>
/// Identidade da inicialização do Windows. Preferida: o contador de boots do kernel ("bootid:N"), que não depende de
/// relógio nem de fuso e não muda quando a Inicialização Rápida "desliga e liga" (o kernel é retomado, não reiniciado).
/// Reserva: o horário do boot do WMI convertido para UTC ("bootutc:segundos"), igual em qualquer fuso.
/// </summary>
public static class BootIdentity
{
    public const string CounterPrefix = "bootid:";
    public const string UtcPrefix = "bootutc:";

    public static string FromBootCounter(long counter) => CounterPrefix + counter.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formato CIM do WMI: <c>yyyyMMddHHmmss.ffffff±MMM</c> (minutos de diferença para UTC).</summary>
    public static string? FromWmi(string? cim)
    {
        if (cim is null || cim.Length < 25 || cim[14] != '.') return null;
        if (!DateTime.TryParseExact(cim[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return null;
        var sign = cim[21];
        if (sign is not ('+' or '-') || !int.TryParse(cim[22..25], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)) return null;
        var offset = TimeSpan.FromMinutes(sign == '-' ? -minutes : minutes);
        var utc = new DateTimeOffset(local, TimeSpan.Zero) - offset;
        return UtcPrefix + utc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    }

    private static bool IsLegacy(string? id) =>
        !string.IsNullOrWhiteSpace(id) && !id.StartsWith(CounterPrefix, StringComparison.Ordinal) && !id.StartsWith(UtcPrefix, StringComparison.Ordinal);

    public static bool NeedsMigration(OptimizationLifecycle lifecycle) =>
        IsLegacy(lifecycle.PreparationBootId) || IsLegacy(lifecycle.CompletionBootId) || IsLegacy(lifecycle.GameModeUsedBootId);

    /// <summary>
    /// Ciclos gravados com o texto antigo do WMI: o que foi gravado nesta mesma inicialização passa para a identidade nova
    /// (continua "esta inicialização"); o que é de outra inicialização fica como está (continua "já reiniciou").
    /// </summary>
    public static OptimizationLifecycle Migrate(OptimizationLifecycle lifecycle, string? legacyCurrent, string current)
    {
        string? Map(string? id) => IsLegacy(id) && id == legacyCurrent ? current : id;
        return lifecycle with
        {
            PreparationBootId = Map(lifecycle.PreparationBootId),
            CompletionBootId = Map(lifecycle.CompletionBootId),
            GameModeUsedBootId = Map(lifecycle.GameModeUsedBootId),
        };
    }
}
