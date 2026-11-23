using System.IO;

namespace ResetExplode;

/// <summary>
/// Operações de baixo nível sobre as pastas protegidas. Nenhuma delas segue um redirecionamento (junção, link
/// simbólico): <see cref="IsReparsePoint"/> olha o próprio item, e <see cref="DeleteLink"/> apaga só o link.
/// A versão real fica em WindowsRestoreSecurity.cs; os testes usam uma versão em memória.
/// </summary>
public interface IProtectedFolderSystem
{
    bool Exists(string path);
    bool IsDirectory(string path);
    bool IsReparsePoint(string path);
    /// <summary>SID do dono, ou nulo quando não dá para ler.</summary>
    string? OwnerSid(string path);
    /// <summary>Itens diretamente dentro da pasta (caminhos completos), sem entrar em redirecionamentos.</summary>
    IEnumerable<string> Children(string directory);
    /// <summary>Cria a pasta já com a ACL na criação (nunca existe um instante com a ACL herdada).</summary>
    void CreateProtectedDirectory(string path, FolderAclDefinition definition);
    /// <summary>Aplica a ACL só nesta pasta (a herança cuida do conteúdo, que já foi conferido).</summary>
    void SetProtectedAcl(string path, FolderAclDefinition definition);
    void Rename(string path, string newPath);
    /// <summary>Apaga um redirecionamento sem tocar no destino dele.</summary>
    void DeleteLink(string path);
}

public sealed record ProtectedFolderResult(string Path, bool Created, IReadOnlyList<string> MovedAside, IReadOnlyList<string> LinksRemoved,
    string? AlternateTop = null);

/// <summary>Onde fica o nome da raiz alternativa (auditoria R10): no app, um valor em HKLM (só administrador grava).</summary>
public interface IAlternateRootStore
{
    string? Read();
    void Write(string folderName);
}

/// <summary>
/// <c>%ProgramData%\BlackHole</c> e as pastas de dentro (Restauracao, Logs) — só Administradores e SYSTEM.
/// Regras: cada nível é criado já protegido; um nível que já existe com dono que não seja Administradores/SYSTEM,
/// que seja um redirecionamento ou que não seja pasta é renomeado para <c>*.suspeita-&lt;id&gt;</c> e criado de novo
/// (nada de dentro é aproveitado). A pasta final (folha) também é recusada se QUALQUER item dentro dela tiver dono
/// estranho ou for redirecionamento. Nos níveis intermediários os redirecionamentos de dentro são apagados (só o
/// link) antes de a ACL ser aplicada, para a propagação nunca alcançar outra pasta do sistema.
/// </summary>
public static partial class ProtectedFolders
{
    public const string AppFolderName = "BlackHole";
    public const string RestoreFolderName = "Restauracao";
    public const string LogsFolderName = "Logs";
    public const string StartupBackupFolderName = "Inicializacao";
    public const string SuspectSuffix = ".suspeita-";

    public static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    /// <summary>Raiz alternativa guardada (HKLM no app; nula nos testes): ver <see cref="AppFolderFor"/>.</summary>
    public static IAlternateRootStore? RootStore { get; set; }

    /// <summary><c>%ProgramData%\BlackHole</c>, ou a raiz alternativa <c>BlackHole-&lt;id&gt;</c> gravada em HKLM (R10).</summary>
    public static string AppRoot => Path.Combine(ProgramData, AppFolderFor(RootStore));

    private static readonly System.Text.RegularExpressions.Regex AppFolderPattern =
        new("^BlackHole(-[0-9a-f]{32})?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>"BlackHole" ou "BlackHole-" + 32 hexadecimais (a raiz alternativa); nada mais.</summary>
    public static bool IsAppFolderName(string? name) => name is not null && AppFolderPattern.IsMatch(name);

    /// <summary>O nome da pasta do app: o alternativo guardado, se for válido; senão "BlackHole".</summary>
    public static string AppFolderFor(IAlternateRootStore? store)
    {
        try { return store?.Read() is { } name && IsAppFolderName(name) ? name : AppFolderName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return AppFolderName; }
    }

    public static bool IsTrustedOwner(string? sid) =>
        sid is RestoreFolderSecurity.AdministratorsSid or RestoreFolderSecurity.SystemSid;

    /// <summary>
    /// Garante a cadeia <paramref name="segments"/> abaixo de <paramref name="baseDirectory"/> (que já é do sistema,
    /// como C:\ProgramData). Devolve o caminho da última pasta.
    /// </summary>
    /// <param name="allowAlternateTop">R10: o primeiro nível plantado que não se renomeia vira uma raiz alternativa nova (<see cref="ProtectedFolderResult.AlternateTop"/>).</param>
    public static ProtectedFolderResult Ensure(IProtectedFolderSystem fs, string baseDirectory, IReadOnlyList<string> segments, Func<string>? newId = null,
        bool allowAlternateTop = false)
    {
        ArgumentNullException.ThrowIfNull(fs);
        if (segments is null || segments.Count == 0) throw new ArgumentException("Nenhuma pasta pedida.", nameof(segments));
        newId ??= () => Guid.NewGuid().ToString("N");
        var definition = RestoreFolderSecurity.Definition;
        var movedAside = new List<string>();
        var linksRemoved = new List<string>();
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));
        var created = false;
        string? alternateTop = null;

        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            if (string.IsNullOrWhiteSpace(segment) || segment is "." or ".." || segment.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
                throw new ArgumentException("Nome de pasta inválido: " + segment, nameof(segments));
            var isLeaf = index == segments.Count - 1;
            var path = Path.Combine(current, segment);

            if (fs.Exists(path) && !Acceptable(fs, path, deep: isLeaf))
            {
                var aside = path + SuspectSuffix + newId();
                try
                {
                    fs.Rename(path, aside);
                    movedAside.Add(aside);
                }
                catch (Exception ex) when (index == 0 && allowAlternateTop && ex is IOException or UnauthorizedAccessException)
                {
                    // Auditoria R10: pasta plantada e presa (arquivo aberto dentro) não se renomeia. Em vez de travar o
                    // diário enquanto a pessoa estiver conectada, usa uma raiz NOVA de nome imprevisível; quem chamou
                    // grava o nome em HKLM para as próximas aberturas e para o restaurador.
                    segment = AppFolderName + "-" + newId();
                    path = Path.Combine(current, segment);
                    if (fs.Exists(path)) throw new IOException($"A pasta alternativa {path} já existe; nada foi gravado.", ex);
                    alternateTop = segment;
                }
            }

            if (!fs.Exists(path))
            {
                fs.CreateProtectedDirectory(path, definition);
                // Criada por outro no meio do caminho (corrida): não é usada.
                if (!Acceptable(fs, path, deep: false))
                    throw new IOException($"A pasta {path} apareceu com dono estranho ou como redirecionamento durante a criação; nada foi gravado.");
                created = true;
            }
            else
            {
                if (!isLeaf) RemoveLinksBelow(fs, path, linksRemoved);
                fs.SetProtectedAcl(path, definition);
            }
            current = path;
        }
        return new ProtectedFolderResult(current, created, movedAside, linksRemoved, alternateTop);
    }

    /// <summary>Pasta de verdade, sem redirecionamento, com dono confiável (e, na folha, todo o conteúdo também).</summary>
    public static bool Acceptable(IProtectedFolderSystem fs, string path, bool deep)
    {
        if (!fs.IsDirectory(path) || fs.IsReparsePoint(path) || !IsTrustedOwner(fs.OwnerSid(path))) return false;
        if (!deep) return true;
        var pending = new Stack<string>();
        pending.Push(path);
        var visited = 0;
        while (pending.Count > 0)
        {
            foreach (var child in fs.Children(pending.Pop()))
            {
                if (++visited > 100_000) return false;
                if (fs.IsReparsePoint(child) || !IsTrustedOwner(fs.OwnerSid(child))) return false;
                if (fs.IsDirectory(child)) pending.Push(child);
            }
        }
        return true;
    }

    /// <summary>Apaga (só o link) todo redirecionamento abaixo da pasta, sem nunca entrar em um.</summary>
    public static void RemoveLinksBelow(IProtectedFolderSystem fs, string path, List<string>? removed = null)
    {
        var pending = new Stack<string>();
        pending.Push(path);
        while (pending.Count > 0)
        {
            foreach (var child in fs.Children(pending.Pop()).ToArray())
            {
                if (fs.IsReparsePoint(child))
                {
                    fs.DeleteLink(child);
                    removed?.Add(child);
                }
                else if (fs.IsDirectory(child)) pending.Push(child);
            }
        }
    }

    /// <summary>
    /// Verdadeiro quando algum componente de <paramref name="path"/> abaixo de <paramref name="root"/> (inclusive a
    /// própria raiz e o item final) é um redirecionamento ou quando o caminho sai da raiz.
    /// </summary>
    public static bool HasReparseComponent(IProtectedFolderSystem fs, string root, string path)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!SetupPaths.IsSameOrInside(current, fullRoot)) return true;
        while (true)
        {
            if (fs.Exists(current) && fs.IsReparsePoint(current)) return true;
            if (string.Equals(current, fullRoot, StringComparison.OrdinalIgnoreCase)) return false;
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent)) return true;
            current = parent;
        }
    }
}
