using System.Reflection;

namespace ResetExplode;

/// <summary>
/// SHA-256 das DLLs nativas que acompanham o exe de arquivo único (<see cref="InstallPayload.Companions"/>),
/// embutido no próprio exe na publicação (alvo BlackHoleCompanionHashes do ResetExplode.csproj, que lê os arquivos
/// do runtime pack). Antes de copiar a pasta do app (que pode ser Downloads) para o restaurador, cada DLL é conferida:
/// uma DLL trocada nunca chega à pasta que a tarefa de logon roda como administrador.
/// </summary>
public static class CompanionManifest
{
    public const string MetadataPrefix = "BlackHole.Companion.Sha256:";

    public static IReadOnlyDictionary<string, string> FromAssembly(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Key.StartsWith(MetadataPrefix, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attribute.Value))
            .GroupBy(attribute => attribute.Key[MetadataPrefix.Length..], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Value!.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Os hashes embutidos neste exe (vazio num build de desenvolvimento).</summary>
    public static IReadOnlyDictionary<string, string> Embedded => FromAssembly(typeof(CompanionManifest).Assembly);

    /// <summary>Nulo quando o arquivo confere; senão, o motivo (sem hash conhecido ou hash diferente).</summary>
    public static string? Problem(IReadOnlyDictionary<string, string> expected, string fileName, string actualSha256)
    {
        if (!expected.TryGetValue(fileName, out var hash))
            return $"{fileName} não tem hash conhecido nesta versão; não foi copiado.";
        return string.Equals(hash, actualSha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"{fileName} não confere com a versão publicada (SHA-256 diferente); não foi copiado.";
    }
}
