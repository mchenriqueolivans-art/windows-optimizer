using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>Regras puras da leitura do Registro: o que é "não existe" confirmado e o que é falha de leitura.</summary>
public static class RegistryReadRules
{
    private static readonly Regex UserHive = new(@"^HKEY_USERS\\(S-1-5-[0-9-]+)(\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Um valor em <c>HKEY_USERS\&lt;SID&gt;</c> com o hive daquele usuário descarregado (outra conta, usuário deslogado)
    /// não pode ser lido como "não existe": lança, para a restauração tentar de novo depois (auditoria BUGS 3).
    /// Devolve nulo quando a leitura pode seguir.
    /// </summary>
    public static string? RequireLoadedHive(string location, Func<string, bool> hiveLoaded)
    {
        var match = UserHive.Match(location ?? "");
        if (!match.Success) return null;
        var sid = match.Groups[1].Value;
        return hiveLoaded(sid) ? null
            : throw new InvalidOperationException("O perfil do usuário " + sid + " não está carregado; a leitura fica para depois.");
    }
}
