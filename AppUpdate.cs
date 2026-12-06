using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ResetExplode;

/// <summary>Versão nova conferida: assinatura da publicação ok, mais nova que a instalada, tamanho e hash no formato.</summary>
public sealed record AppUpdateOffer(string Version, long Size, string Sha256, string Notes);

/// <summary>
/// Atualização automática (pedido do dono, 3 Dez 2026). Fluxo:
///  1. A renovação da licença (ao abrir e a cada 6 h) traz "atualizacao" quando o site tem versão mais nova
///     (src/hermes-atualizacao.js). <see cref="Accept"/> confere a assinatura da publicação (feita fora do servidor)
///     com <see cref="SubscriptionKeys.UpdatePublicKey"/>, chave separada da dos recibos.
///  2. O botão OTIMIZAR AGORA vira ATUALIZAR AGORA. Clique: baixa o .zip com o login do app, confere tamanho e
///     SHA-256, extrai só os arquivos do pacote na pasta protegida (só Administradores e SYSTEM) e abre o instalador
///     novo com <c>--install --quiet --update</c>. O app fecha.
///  3. O instalador instala por cima (mesma pasta, configurações e diário de restauração mantidos), apaga da pasta
///     de instalação o que não é da versão nova e abre o app. O app novo apaga o pacote baixado e os logs de erro antigos.
/// Puro aqui (testado); o que fala com o site está em <see cref="HermesAuth.DownloadUpdateAsync"/>.
/// </summary>
public static class AppUpdate
{
    public const string UpdateFlag = "--update";
    /// <summary>O instalador abre o app novo com isto: ele apaga o pacote baixado e avisa "atualizado".</summary>
    public const string UpdatedFlag = "--atualizado";
    public const string FolderName = "Atualizacao";
    public const string PackageFileName = "Hermes-Optimizer-atualizacao.zip";
    /// <summary>Teto do pacote (o atual tem ~75 MB): uma oferta maior é recusada.</summary>
    public const long MaxSize = 400L * 1024 * 1024;

    public static string SignedText(string version, long size, string sha256) =>
        string.Join("\n", "BLACKHOLE-ATUALIZACAO-v1", version, size.ToString(System.Globalization.CultureInfo.InvariantCulture), sha256);

    /// <summary>"x.y.z" → versão; inválido → nulo.</summary>
    public static Version? Parse(string? text) =>
        text is { Length: > 0 and <= 20 } && System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{1,3}\.\d{1,4}\.\d{1,4}$") &&
        Version.TryParse(text, out var v) ? v : null;

    public static bool IsNewer(string? offered, string? current) =>
        Parse(offered) is { } a && (Parse(current) is not { } b || a > b);

    /// <summary>
    /// Oferta do site → oferta aceita, ou nulo (sem oferta, não é mais nova, assinatura não confere, fora do formato).
    /// Vale só a assinatura da PUBLICAÇÃO ("assinaturaPublicacao", feita fora do servidor pelo publish.ps1), conferida
    /// com <paramref name="publicKeyBase64"/> (no app: <see cref="SubscriptionKeys.UpdatePublicKey"/>). A "assinatura"
    /// antiga, que o site fazia sozinho com a chave dos recibos, é ignorada (auditoria 11/12).
    /// </summary>
    public static AppUpdateOffer? Accept(HermesUpdateJson? json, string currentVersion, string publicKeyBase64)
    {
        if (json is null || SubscriptionKeys.IsPlaceholder(publicKeyBase64)) return null;
        var sha = (json.Sha256 ?? "").ToLowerInvariant();
        if (!IsNewer(json.Version, currentVersion) || json.Size <= 0 || json.Size > MaxSize ||
            !System.Text.RegularExpressions.Regex.IsMatch(sha, "^[a-f0-9]{64}$")) return null;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            if (key.KeySize != 256) return null;
            var signature = Convert.FromBase64String(json.PublisherSignature ?? "");
            if (signature.Length != 64 || !key.VerifyData(Encoding.UTF8.GetBytes(SignedText(json.Version, json.Size, sha)), signature,
                    HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return null;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return null; }
        var notes = new string((json.Notes ?? "").Where(c => !char.IsControl(c) || c == '\n').ToArray()).Trim();
        return new AppUpdateOffer(json.Version, json.Size, sha, notes.Length > 600 ? notes[..600] : notes);
    }

    /// <summary>Os arquivos que o pacote PRECISA ter (os mesmos do instalador). Nada além disso é extraído.</summary>
    public static IReadOnlyList<string> PackageFiles { get; } =
        new[] { SetupPaths.ExecutableName, SetupPaths.CoreExecutableName }.Concat(InstallPayload.Companions).ToArray();

    /// <summary>
    /// Extrai do .zip só os arquivos do pacote, pelo nome exato e na raiz (nada de subpasta, "..", ou nome
    /// desconhecido). Falta um: lança e não deixa nada pela metade.
    /// </summary>
    public static void Extract(string zipPath, string targetDirectory)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var wanted = new HashSet<string>(PackageFiles, StringComparer.OrdinalIgnoreCase);
        var entries = zip.Entries.Where(entry => entry.FullName == entry.Name && wanted.Contains(entry.Name)).ToList();
        var missing = PackageFiles.Where(name => !entries.Any(entry => entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0) throw new InvalidDataException("Pacote incompleto: faltam " + string.Join(", ", missing) + ".");
        Directory.CreateDirectory(targetDirectory);
        foreach (var entry in entries)
        {
            var destination = Path.Combine(targetDirectory, entry.Name);
            if (!SetupPaths.IsStrictlyInside(destination, targetDirectory)) throw new InvalidDataException("Nome inválido no pacote.");
            entry.ExtractToFile(destination, overwrite: true);
        }
    }

    /// <summary>
    /// Depois de atualizar: apaga os registros de erro da versão antiga (<c>%LocalAppData%\BlackHole\erros</c>). A pasta
    /// é do usuário e o app é administrador: abre a pasta pelo handle, sem seguir redirecionamento (auditoria R2). Se ela
    /// for uma junção ou sair do perfil, nada é apagado. Dentro, só arquivos comuns e links (o link some, o destino fica);
    /// subpastas ficam. Devolve falso só quando algum arquivo não pôde ser apagado (vale tentar de novo).
    /// </summary>
    public static bool ClearCrashLogs(string folder)
    {
        NoFollowDirectory directory;
        try { directory = SafeUserFiles.OpenFolder(folder, create: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; } // não existe, é redirecionamento ou fica fora do perfil: não há o que apagar
        using (directory)
        {
            var clean = true;
            foreach (var entry in directory.List())
            {
                if (entry.IsDirectory && !entry.IsReparsePoint) continue;
                try { directory.DeleteEntry(entry.Name); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { clean = false; }
            }
            return clean;
        }
    }

    /// <summary>
    /// Depois de instalar por cima: arquivos da pasta de instalação que não são da versão nova (sobras de versões
    /// antigas). Só nomes de arquivo, nunca subpastas.
    /// </summary>
    public static IReadOnlyList<string> StaleInstallFiles(IEnumerable<string> fileNamesInInstallFolder) =>
        fileNamesInInstallFolder.Where(name => !PackageFiles.Contains(name, StringComparer.OrdinalIgnoreCase)).ToArray();
}
