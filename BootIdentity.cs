using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>Chave volátil que guarda a identidade da inicialização (some no reinício). Os testes usam uma em memória.</summary>
public interface IBootKeyStore
{
    /// <summary>O valor guardado neste boot, ou nulo.</summary>
    string? Read();
    /// <summary>Cria a chave com o valor (se já existir, fica o que estava). Falso quando a chave não pode ser criada.</summary>
    bool TryCreate(string value);
}

/// <summary>
/// <c>HKCU\Software\BlackHole-Boot</c>, criada com <c>REG_OPTION_VOLATILE</c>: existe só na memória e some quando o
/// Windows reinicia (e quando a pessoa sai da conta — ver <see cref="BootIdentity.Current(OptimizationLifecycle?, DateTimeOffset, long, IBootKeyStore?)"/>).
/// </summary>
public sealed class VolatileBootKey : IBootKeyStore
{
    public const string KeyPath = @"Software\BlackHole-Boot";
    private const string ValueName = "Id";

    public static VolatileBootKey Instance { get; } = new();

    public string? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return key?.GetValue(ValueName) as string;
    }

    public bool TryCreate(string value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile);
            if (key is null) return false;
            if (key.GetValue(ValueName) is not string) key.SetValue(ValueName, value, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }
}

/// <summary>
/// Identidade da inicialização do Windows (auditoria R9): um GUID numa chave VOLÁTIL do HKCU, criado na primeira
/// leitura depois do boot — mudar o relógio não muda nada. A identidade também leva o instante do boot em UTC (agora
/// menos o tempo ligado), que só serve para duas coisas: reconhecer o MESMO boot quando a chave sumiu sem reinício
/// (sair da conta, Inicialização Rápida: o kernel e o tempo ligado continuam) e, quando a chave não pode ser criada,
/// ser a própria identidade (comportamento antigo). A Inicialização Rápida não conta como reinício.
/// </summary>
public static class BootIdentity
{
    public const string UtcPrefix = "bootutc:";
    public const string KeyPrefix = "bootkey:";

    /// <summary>Diferença aceita para o mesmo boot (acerto do relógio pela internet logo depois de ligar).</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(90);

    public static string FromUtc(DateTimeOffset bootUtc) =>
        UtcPrefix + bootUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>Identidade nova para a chave volátil: GUID + instante do boot.</summary>
    public static string NewKeyId(DateTimeOffset bootUtc) =>
        KeyPrefix + Guid.NewGuid().ToString("N") + "@" + bootUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// O instante de uma identidade: a da chave ("bootkey:guid@segundos"), a anterior ("bootutc:segundos") ou o texto
    /// antigo do WMI (<c>yyyyMMddHHmmss.ffffff±MMM</c>).
    /// </summary>
    public static DateTimeOffset? ToUtc(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (id.StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            var at = id.LastIndexOf('@');
            return at > KeyPrefix.Length && Guid.TryParseExact(id[KeyPrefix.Length..at], "N", out _) &&
                   long.TryParse(id[(at + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var keySeconds)
                ? DateTimeOffset.FromUnixTimeSeconds(keySeconds)
                : null;
        }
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
    /// A inicialização atual só pelo instante do boot (sem chave volátil). Quando o ciclo já guardou este mesmo boot
    /// (dentro da tolerância, em qualquer formato), devolve exatamente o texto guardado.
    /// </summary>
    public static string Current(OptimizationLifecycle? lifecycle, DateTimeOffset utcNow, long uptimeMilliseconds)
    {
        var boot = utcNow - TimeSpan.FromMilliseconds(uptimeMilliseconds);
        return StoredFor(lifecycle, boot) ?? FromUtc(boot);
    }

    /// <summary>
    /// A inicialização atual pela chave volátil (R9). Chave presente: o GUID dela, seja qual for o relógio. Chave
    /// ausente: se o ciclo guardou uma identidade do MESMO boot (pelo tempo ligado), ela volta para a chave (saída da
    /// conta não é reinício); senão nasce um GUID novo. Sem como criar a chave: o instante do boot em UTC.
    /// </summary>
    public static string Current(OptimizationLifecycle? lifecycle, DateTimeOffset utcNow, long uptimeMilliseconds, IBootKeyStore? store)
    {
        if (store is null) return Current(lifecycle, utcNow, uptimeMilliseconds);
        var boot = utcNow - TimeSpan.FromMilliseconds(uptimeMilliseconds);
        try
        {
            if (store.Read() is { } existing && ToUtc(existing) is not null) return existing;
            var id = StoredFor(lifecycle, boot) ?? NewKeyId(boot);
            if (store.TryCreate(id)) return store.Read() is { } created && ToUtc(created) is not null ? created : id;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
        return Current(lifecycle, utcNow, uptimeMilliseconds);
    }

    private static string? StoredFor(OptimizationLifecycle? lifecycle, DateTimeOffset boot)
    {
        if (lifecycle is null) return null;
        foreach (var stored in new[] { lifecycle.PreparationBootId, lifecycle.CompletionBootId, lifecycle.GameModeUsedBootId })
            if (ToUtc(stored) is { } instant && (instant - boot).Duration() <= Tolerance)
                return stored!;
        return null;
    }
}
