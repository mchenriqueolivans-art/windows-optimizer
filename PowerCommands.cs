namespace ResetExplode;

/// <summary>
/// Argumentos fixos do <c>powercfg</c> (caminho absoluto pelo <see cref="SystemTools"/>). Puro: só monta as listas, para
/// os testes conferirem a ordem; quem executa é o <see cref="WindowsPowerSettingAccessor"/>.
/// </summary>
public static class PowerCommands
{
    /// <summary>
    /// Muda um índice AC/DC e reaplica o plano atual: sem o <c>/setactive SCHEME_CURRENT</c>, o valor gravado no plano
    /// ativo só vale depois da próxima troca de plano ou reinício.
    /// </summary>
    public static IReadOnlyList<string[]> SetIndex(string scheme, string subgroup, string setting, bool dc, uint value) => new[]
    {
        new[] { dc ? "/setdcvalueindex" : "/setacvalueindex", scheme, subgroup, setting, value.ToString() },
        new[] { "/setactive", "SCHEME_CURRENT" },
    };

    private static readonly System.Text.RegularExpressions.Regex SchemeGuid =
        new(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Estado da hibernação lido do Registro (<c>HibernateEnabled</c>, ou o padrão <c>HibernateEnabledDefault</c>).
    /// Sem nenhum dos dois, lança: nunca devolve "on" por suposição (auditoria BUGS 3).
    /// </summary>
    public static string HibernateState(int? enabled, int? enabledDefault) =>
        (enabled ?? enabledDefault) switch
        {
            0 => "off",
            { } => "on",
            null => throw new InvalidOperationException("O Windows não informou o estado da hibernação."),
        };

    /// <summary>Plano ativo lido do Registro, em minúsculas; ausente ou fora do formato lança.</summary>
    public static string ActiveScheme(string? registryValue)
    {
        var scheme = registryValue?.Trim().ToLowerInvariant() ?? "";
        return SchemeGuid.IsMatch(scheme) ? scheme : throw new InvalidOperationException("O Windows não informou o plano de energia ativo.");
    }

    /// <summary>
    /// Ativa um plano. O GUID pode vir do <c>settings.json</c> (editável pelo usuário): fora do formato, lança antes
    /// de qualquer programa rodar, e vai como argumento separado, nunca concatenado (auditoria SEGURANCA M2).
    /// </summary>
    public static string[] SetActive(string? scheme) => new[] { "/setactive", ActiveScheme(scheme) };

    /// <summary>
    /// Liga ou desliga a hibernação. Ao religar, devolve o tipo do arquivo (<c>HiberFileType</c> do Registro:
    /// 1 = reduzido, 2 = completo), que o <c>/hibernate off</c> não guarda no arquivo apagado.
    /// </summary>
    public static IReadOnlyList<string[]> Hibernate(string value, int? hiberFileType)
    {
        if (value is not ("on" or "off")) throw new InvalidOperationException("Estado de hibernação inválido.");
        if (value == "off") return new[] { new[] { "/hibernate", "off" } };
        var type = hiberFileType switch { 1 => "reduced", 2 => "full", _ => null };
        return type is null
            ? new[] { new[] { "/hibernate", "on" } }
            : new[] { new[] { "/hibernate", "on" }, new[] { "/hibernate", "/type", type } };
    }
}
