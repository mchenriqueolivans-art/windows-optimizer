using System.IO;
using System.Text.Json;

namespace ResetExplode;

/// <summary>Operações de arquivo usadas para copiar o restaurador; os testes usam a versão local em pasta temporária.</summary>
public interface IRestorerFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    IEnumerable<string> ListFiles(string directory);
    void CopyFile(string source, string destination);
    long Length(string path);
    DateTime LastWriteTimeUtc(string path);
    string? ReadText(string path);
    void WriteText(string path, string contents);
    /// <summary>SHA-256 do conteúdo, em hexadecimal maiúsculo.</summary>
    string Sha256(string path);
}

/// <summary>Sistema de arquivos local (System.IO). Usado pelo app e, com pastas temporárias, pelos testes.</summary>
public sealed class LocalRestorerFileSystem : IRestorerFileSystem
{
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public IEnumerable<string> ListFiles(string directory) => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories);

    public void CopyFile(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".novo";
        File.Copy(source, temporary, overwrite: true);
        File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(source));
        File.Move(temporary, destination, overwrite: true);
    }

    public long Length(string path) => new FileInfo(path).Length;
    public DateTime LastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);
    public string? ReadText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
    public void WriteText(string path, string contents) => DurableFile.WriteAllText(path, contents);

    public string Sha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }
}

/// <summary>Onde o app está instalado, gravado na pasta protegida para o restaurador saber se ele foi removido.</summary>
public sealed record InstallationMarker(string AppExecutablePath, DateTimeOffset RecordedAtUtc);

public sealed record RestorerDeploymentResult(string RestorerExecutable, int CopiedFiles, int UnchangedFiles);

/// <summary>
/// Copia os arquivos do app para <c>&lt;pasta protegida&gt;\restaurador</c>. A tarefa de logon aponta para essa cópia,
/// não para a pasta do app: apagar a pasta do app não apaga o restaurador nem o diário, e no logon seguinte o
/// restaurador vê que o executável marcado sumiu e desfaz tudo. A cópia herda a ACL só de administradores, então
/// um usuário comum não consegue trocar o executável que a tarefa roda como administrador.
/// </summary>
public static class RestorerDeployment
{
    public const string MarkerFileName = "instalacao.json";

    /// <param name="companionHashes">
    /// SHA-256 publicados das DLLs que acompanham o exe (<see cref="CompanionManifest.Embedded"/>). Com eles, só o exe
    /// e as DLLs conferidas são copiados, e uma DLL diferente interrompe a cópia antes de qualquer arquivo. Nulo (build
    /// de desenvolvimento, testes) mantém a cópia sem conferência.
    /// </param>
    public static RestorerDeploymentResult Deploy(IRestorerFileSystem files, string appDirectory, string appExecutableName,
        string restoreRoot, DateTimeOffset now, IReadOnlyDictionary<string, string>? companionHashes = null)
    {
        var app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDirectory));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(restoreRoot));
        var target = Path.Combine(root, RestoreStorage.RestorerFolderName);
        if (Inside(app, root) || Inside(root, app))
            throw new InvalidOperationException("O restaurador precisa ficar fora da pasta do aplicativo.");
        if (string.IsNullOrWhiteSpace(appExecutableName) || appExecutableName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !files.FileExists(Path.Combine(app, appExecutableName)))
            throw new InvalidOperationException("Executável do aplicativo não encontrado.");

        var verify = companionHashes is { Count: > 0 };
        var sources = FilesToCopy(files, app, appExecutableName, singleFileOnly: verify);
        if (verify)
        {
            // Tudo conferido antes de copiar qualquer coisa: uma DLL trocada não deixa o restaurador pela metade.
            foreach (var source in sources.Where(source => !string.Equals(Path.GetFileName(source), appExecutableName, StringComparison.OrdinalIgnoreCase)))
                if (CompanionManifest.Problem(companionHashes!, Path.GetFileName(source), files.Sha256(source)) is { } problem)
                    throw new InvalidOperationException("O restaurador não foi atualizado: " + problem);
        }

        int copied = 0, unchanged = 0;
        foreach (var source in sources)
        {
            var relative = Path.GetRelativePath(app, source);
            if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) continue;
            var destination = Path.Combine(target, relative);
            // Conteúdo, não tamanho e data (ambos são fáceis de imitar): SHA-256 dos dois lados.
            if (files.FileExists(destination) && files.Length(destination) == files.Length(source) &&
                string.Equals(files.Sha256(destination), files.Sha256(source), StringComparison.Ordinal))
            {
                unchanged++;
                continue;
            }
            files.CopyFile(source, destination);
            copied++;
        }
        files.WriteText(Path.Combine(root, MarkerFileName),
            JsonSerializer.Serialize(new InstallationMarker(Path.Combine(app, appExecutableName), now)));
        return new RestorerDeploymentResult(Path.Combine(target, appExecutableName), copied, unchanged);
    }

    /// <summary>
    /// O que vai para o restaurador. Publicação de arquivo único (BlackHole.exe): o exe e as DLLs nativas que ficam
    /// ao lado dele (<see cref="InstallPayload.Companions"/>), por nome exato — sem elas o WPF não abre, e nada mais da
    /// pasta (que pode ser Downloads) é copiado. Build com várias DLLs (tem &lt;nome&gt;.dll ao lado do exe): a pasta inteira.
    /// </summary>
    /// <param name="singleFileOnly">
    /// Verdadeiro numa versão publicada (com hashes embutidos): nunca copia a pasta inteira, mesmo que alguém coloque
    /// um &lt;nome&gt;.dll ao lado do exe para fingir um build de desenvolvimento.
    /// </param>
    public static IReadOnlyList<string> FilesToCopy(IRestorerFileSystem files, string appDirectory, string appExecutableName, bool singleFileOnly = false)
    {
        var app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDirectory));
        var managedDll = Path.Combine(app, Path.GetFileNameWithoutExtension(appExecutableName) + ".dll");
        if (!singleFileOnly && files.FileExists(managedDll)) return files.ListFiles(app).ToArray();
        var selected = new List<string> { Path.Combine(app, appExecutableName) };
        selected.AddRange(InstallPayload.Companions.Select(name => Path.Combine(app, name)).Where(files.FileExists));
        return selected;
    }

    /// <summary>
    /// Removido = o executável marcado sumiu e a unidade dele existe. Sem marcador, ou com a unidade ausente
    /// (disco externo desconectado), é desconhecido e nada é restaurado por esse motivo.
    /// </summary>
    public static AppPresence DetectAppPresence(IRestorerFileSystem files, string restoreRoot)
    {
        InstallationMarker? marker;
        try { marker = JsonSerializer.Deserialize<InstallationMarker>(files.ReadText(Path.Combine(restoreRoot, MarkerFileName)) ?? ""); }
        catch (JsonException) { return AppPresence.Unknown; }
        if (marker is null || string.IsNullOrWhiteSpace(marker.AppExecutablePath) || !Path.IsPathFullyQualified(marker.AppExecutablePath))
            return AppPresence.Unknown;
        if (files.FileExists(marker.AppExecutablePath)) return AppPresence.Present;
        var drive = Path.GetPathRoot(marker.AppExecutablePath);
        return string.IsNullOrEmpty(drive) || !files.DirectoryExists(drive) ? AppPresence.Unknown : AppPresence.Removed;
    }

    /// <summary>Verdadeiro quando o processo atual é a cópia do restaurador (não deve se copiar nem se marcar).</summary>
    public static bool IsRunningFromRestorer(string currentDirectory, string restoreRoot) =>
        Inside(Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory)),
            Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(restoreRoot)), RestoreStorage.RestorerFolderName)) ||
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory)),
            Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(restoreRoot)), RestoreStorage.RestorerFolderName), StringComparison.OrdinalIgnoreCase);

    private static bool Inside(string path, string parent) =>
        string.Equals(path, parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
