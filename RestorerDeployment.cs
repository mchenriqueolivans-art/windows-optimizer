using System.IO;
using System.Text.Json;

namespace ResetExplode;

/// <summary>Operações de arquivo usadas para copiar o restaurador; os testes usam a versão local em pasta temporária.</summary>
public interface IRestorerFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    IEnumerable<string> ListFiles(string directory);
    /// <summary>Copia para um arquivo temporário NOVO dentro de <paramref name="destinationDirectory"/> e devolve o caminho dele.</summary>
    string CopyToTemporary(string source, string destinationDirectory);
    /// <summary>Troca atômica: o temporário (já conferido) vira <paramref name="destination"/>.</summary>
    void Commit(string temporary, string destination);
    void Delete(string path);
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

    public string CopyToTemporary(string source, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);
        var temporary = Path.Combine(destinationDirectory, "." + Guid.NewGuid().ToString("N") + ".novo");
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            input.CopyTo(output);
            output.Flush(flushToDisk: true);
        }
        File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(source));
        return temporary;
    }

    public void Commit(string temporary, string destination) => File.Move(temporary, destination, overwrite: true);
    public void Delete(string path) { if (File.Exists(path)) File.Delete(path); }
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

/// <summary>
/// Hashes de referência dos arquivos do app (auditoria R4), tirados na ABERTURA por um handle com
/// <see cref="FileShare.Read"/> (sem escrita nem exclusão de outros) que fica aberto até o processo sair: enquanto o
/// app roda, ninguém troca, renomeia nem apaga esses arquivos na pasta de origem (que pode ser Downloads). A cópia
/// para a pasta protegida é conferida contra estes hashes.
/// </summary>
public sealed class RestorerReferences : IDisposable
{
    private readonly Dictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileStream> _held = new();

    public IReadOnlyDictionary<string, string> Hashes => _hashes;

    /// <summary>Referências do processo atual (nulo até <see cref="CaptureForCurrentProcess"/>).</summary>
    public static RestorerReferences? Current { get; private set; }

    /// <summary>Abre e trava cada arquivo existente de <paramref name="names"/> em <paramref name="directory"/> e guarda o SHA-256 lido desse handle.</summary>
    public static RestorerReferences Capture(string directory, IEnumerable<string> names)
    {
        var references = new RestorerReferences();
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name)) continue;
            var path = Path.Combine(directory, name);
            if (!File.Exists(path)) continue;
            try
            {
                var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                references._held.Add(stream);
                references._hashes[name] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Sem referência: esse arquivo nunca vai para o restaurador.
            }
        }
        return references;
    }

    /// <summary>Na abertura do app: o exe em execução, as DLLs que o acompanham e <paramref name="extraNames"/>.</summary>
    public static void CaptureForCurrentProcess(IEnumerable<string> extraNames)
    {
        if (Current is not null) return;
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        Current = Capture(Path.GetDirectoryName(exe)!, new[] { Path.GetFileName(exe) }.Concat(InstallPayload.Companions).Concat(extraNames));
    }

    public void Dispose()
    {
        foreach (var stream in _held) stream.Dispose();
        _held.Clear();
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

    /// <param name="references">
    /// SHA-256 de referência por nome de arquivo (<see cref="RestorerReferences"/>: tirados na abertura do app, por um
    /// handle que impede a troca). Cada arquivo é copiado para um temporário DENTRO da pasta protegida, o hash é
    /// calculado na CÓPIA e comparado com a referência (exe incluído); só com tudo conferido os temporários viram os
    /// arquivos do restaurador (troca atômica). Nulo só num build de desenvolvimento de várias DLLs.
    /// </param>
    /// <param name="companionHashes">
    /// SHA-256 publicados das DLLs que acompanham o exe (<see cref="CompanionManifest.Embedded"/>). Com eles, só o exe
    /// e as DLLs conferidas são copiados, e a referência de cada DLL também precisa ser igual ao hash publicado.
    /// </param>
    public static RestorerDeploymentResult Deploy(IRestorerFileSystem files, string appDirectory, string appExecutableName,
        string restoreRoot, DateTimeOffset now, IReadOnlyDictionary<string, string>? companionHashes = null,
        IReadOnlyDictionary<string, string>? references = null)
    {
        var app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDirectory));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(restoreRoot));
        var target = Path.Combine(root, RestoreStorage.RestorerFolderName);
        if (Inside(app, root) || Inside(root, app))
            throw new InvalidOperationException("O restaurador precisa ficar fora da pasta do aplicativo.");
        if (string.IsNullOrWhiteSpace(appExecutableName) || appExecutableName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !files.FileExists(Path.Combine(app, appExecutableName)))
            throw new InvalidOperationException("Executável do aplicativo não encontrado.");

        var published = companionHashes is { Count: > 0 };
        var sources = FilesToCopy(files, app, appExecutableName, singleFileOnly: published || references is not null);
        string Expected(string source)
        {
            var name = Path.GetFileName(source);
            if (published && !string.Equals(name, appExecutableName, StringComparison.OrdinalIgnoreCase) &&
                CompanionManifest.Problem(companionHashes!, name, references?.GetValueOrDefault(name) ?? files.Sha256(source)) is { } problem)
                throw new InvalidOperationException("O restaurador não foi atualizado: " + problem);
            if (references is null) return files.Sha256(source); // build de desenvolvimento (várias DLLs, sem travas)
            return references.TryGetValue(name, out var hash)
                ? hash
                : throw new InvalidOperationException($"O restaurador não foi atualizado: {name} não foi conferido na abertura do app.");
        }

        // 1) Referências de tudo antes de copiar qualquer coisa.
        var plan = new List<(string Source, string Destination, string Hash)>();
        foreach (var source in sources)
        {
            var relative = Path.GetRelativePath(app, source);
            if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) continue;
            plan.Add((source, Path.Combine(target, relative), Expected(source)));
        }

        // 2) Cópia para temporários na pasta protegida e hash DA CÓPIA; 3) só então as trocas atômicas.
        var staged = new List<(string Temporary, string Destination)>();
        int unchanged = 0;
        try
        {
            foreach (var item in plan)
            {
                if (files.FileExists(item.Destination) && string.Equals(files.Sha256(item.Destination), item.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    unchanged++;
                    continue;
                }
                var temporary = files.CopyToTemporary(item.Source, Path.GetDirectoryName(item.Destination)!);
                staged.Add((temporary, item.Destination));
                if (!string.Equals(files.Sha256(temporary), item.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"O restaurador não foi atualizado: a cópia de {Path.GetFileName(item.Source)} não confere com o arquivo aberto pelo app (trocado durante a cópia?).");
            }
            foreach (var (temporary, destination) in staged) files.Commit(temporary, destination);
        }
        finally
        {
            foreach (var (temporary, _) in staged)
                try { if (files.FileExists(temporary)) files.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        files.WriteText(Path.Combine(root, MarkerFileName),
            JsonSerializer.Serialize(new InstallationMarker(Path.Combine(app, appExecutableName), now)));
        return new RestorerDeploymentResult(Path.Combine(target, appExecutableName), staged.Count, unchanged);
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
