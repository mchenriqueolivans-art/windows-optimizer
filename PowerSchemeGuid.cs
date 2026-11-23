namespace ResetExplode;

/// <summary>
/// Auditoria M2: o plano de energia "anterior" vem de settings.json (editável pela conta) e vai para um
/// <c>powercfg /setactive</c> elevado. Só um GUID puro passa; qualquer outra coisa (argumentos extras) é recusada.
/// </summary>
public static class PowerSchemeGuid
{
    /// <summary>O GUID em minúsculas, ou nulo quando o texto não é exatamente um GUID.</summary>
    public static string? Normalize(string? value)
    {
        var text = value?.Trim() ?? "";
        return text.Length == 36 && Guid.TryParseExact(text, "D", out var guid) ? guid.ToString("D") : null;
    }
}
