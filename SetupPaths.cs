using System.IO;

namespace ResetExplode;

/// <summary>
/// Nomes fixos do BLACK HOLE instalado e as regras de caminho do instalador.
/// Puro: só trabalha com texto, nunca toca o disco. O instalador roda elevado, então todo caminho
/// que vira programa executado ou pasta apagada passa por aqui antes.
/// </summary>
public static class SetupPaths
{
    public const string ProductName = "HIDRA Optimizer";
    public const string Publisher = "BLACK HOLE";
    /// <summary>O lançador nativo (auditoria R5): limpa o ambiente e abre o núcleo. Atalhos e "Adicionar ou remover programas" apontam para ele.</summary>
    public const string ExecutableName = "HIDRA.exe";
    /// <summary>O app .NET publicado (asInvoker), aberto pelo lançador; o restaurador da tarefa de logon é uma cópia dele.</summary>
    public const string CoreExecutableName = "HIDRA.Core.exe";
    public const string InstallFolderName = "HIDRA";
    /// <summary>Pasta das versões até 1.1.0 (Arquivos de Programas\BLACK HOLE): a instalação nova apaga e assume o lugar dela.</summary>
    public const string LegacyInstallFolderName = "BLACK HOLE";
    public const string UninstallKeyName = "BlackHole";
    public const string ShortcutFileName = "HIDRA Optimizer.lnk";
    /// <summary>Atalho das versões antigas (antes do nome Hermes): instalar por cima e desinstalar apagam se existir.</summary>
    public const string LegacyShortcutFileName = "BLACK HOLE.lnk";
    /// <summary>Atalho da fase Hermes (até 11 Dez 2026): também apagado ao instalar por cima e ao desinstalar.</summary>
    public const string HermesShortcutFileName = "Hermes Optimizer.lnk";
    // 11 Dez 2026 (dono): o nome BlackHole não aparece mais para o usuário. A chave de desinstalação mantém o nome
    // interno, para a atualização cair por cima da entrada existente em "Adicionar ou remover programas".

    /// <summary>Pastas de primeiro nível (abaixo de Arquivos de Programas ou ProgramData) que o desinstalador pode apagar.</summary>
    public static readonly IReadOnlyList<string> OwnedFolderNames = new[] { InstallFolderName, LegacyInstallFolderName, "BlackHole" };

    private static readonly char[] ForbiddenInPath = { '"', '<', '>', '|', '*', '?' };
    // Caracteres que o cmd.exe interpreta mesmo entre aspas (% e !) ou que não queremos numa linha de comando elevada.
    private static readonly char[] ForbiddenForCmd = { '"', '%', '!', '^', '&', '|', '<', '>' };

    /// <summary>
    /// Caminho local completo no formato <c>X:\...</c>. Recusa relativo (que o Windows resolveria pelo PATH
    /// ou pela pasta atual), rede (<c>\\servidor</c>), <c>\\?\</c>, <c>C:pasta</c>, fluxo alternativo (<c>a:b</c>),
    /// segmentos <c>.</c>/<c>..</c> e caracteres inválidos.
    /// </summary>
    public static bool IsLocalAbsolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length < 3) return false;
        if (!char.IsAsciiLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/')) return false;
        if (path.IndexOf(':', 2) >= 0) return false;
        if (path.IndexOfAny(ForbiddenInPath) >= 0 || path.Any(char.IsControl)) return false;
        foreach (var segment in path[3..].Split('\\', '/'))
        {
            if (segment is "." or "..") return false;
            if (segment.Length > 0 && (segment.EndsWith(' ') || segment.EndsWith('.'))) return false;
        }
        return true;
    }

    public static string RequireLocalAbsolute(string? path, string what)
    {
        if (!IsLocalAbsolute(path)) throw new ArgumentException($"{what}: caminho completo e local exigido, recebido '{path}'.");
        return TrimEnd(path!);
    }

    /// <summary>Tira a barra final (menos da raiz). Uma barra antes da aspa final viraria <c>\"</c> e quebraria a linha de comando.</summary>
    public static string TrimEnd(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        return trimmed.Length == 2 && trimmed[1] == ':' ? trimmed + "\\" : trimmed;
    }

    /// <summary>Põe o caminho entre aspas para linha de comando. Caminho com aspas é recusado, não escapado.</summary>
    public static string Quote(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Contains('"')) throw new ArgumentException("Caminho com aspas não é aceito.", nameof(path));
        return "\"" + TrimEnd(path) + "\"";
    }

    /// <summary>Linha de comando "programa" + opções fixas. O programa precisa ser caminho completo; opções são só bandeiras sem espaço.</summary>
    public static string CommandLine(string executable, params string[] flags)
    {
        RequireLocalAbsolute(executable, "Programa");
        foreach (var flag in flags)
            if (string.IsNullOrEmpty(flag) || flag.Any(c => char.IsWhiteSpace(c) || c == '"'))
                throw new ArgumentException($"Opção inválida: '{flag}'.", nameof(flags));
        return flags.Length == 0 ? Quote(executable) : Quote(executable) + " " + string.Join(' ', flags);
    }

    /// <summary>
    /// Programa do Windows por caminho completo dentro de System32 (nunca pelo PATH nem pela pasta atual,
    /// onde alguém sem administrador poderia ter posto um cmd.exe falso).
    /// </summary>
    public static string SystemExecutable(string systemDirectory, string fileName)
    {
        var system = RequireLocalAbsolute(systemDirectory, "Pasta do sistema");
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName) ||
            fileName.IndexOfAny(ForbiddenInPath) >= 0 || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Nome de programa do sistema inválido: '{fileName}'.", nameof(fileName));
        return Path.Combine(system, fileName);
    }

    /// <summary>Normaliza só o texto (barras, maiúsculas não mudam); <see cref="IsLocalAbsolute"/> já recusou <c>..</c>.</summary>
    private static string Normalize(string path) => TrimEnd(path.Replace('/', '\\'));

    /// <summary>Verdadeiro quando <paramref name="candidate"/> é <paramref name="root"/> ou está dentro dela (sem diferenciar maiúsculas).</summary>
    public static bool IsSameOrInside(string candidate, string root)
    {
        if (!IsLocalAbsolute(candidate) || !IsLocalAbsolute(root)) return false;
        var c = Normalize(candidate);
        var r = Normalize(root);
        if (string.Equals(c, r, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = r.EndsWith('\\') ? r : r + "\\";
        return c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsStrictlyInside(string candidate, string root) =>
        IsSameOrInside(candidate, root) && !string.Equals(Normalize(candidate), Normalize(root), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Uma pasta só pode ser apagada pelo desinstalador se estiver dentro de uma das raízes permitidas
    /// (Arquivos de Programas, ProgramData) e o primeiro nível abaixo da raiz for uma pasta nossa
    /// ("BLACK HOLE" ou "BlackHole"). Assim um dado errado nunca apaga <c>C:\Program Files</c> nem <c>C:\Windows</c>.
    /// </summary>
    public static bool IsSafeRemovalTarget(string? directory, IEnumerable<string> allowedRoots)
    {
        if (!IsLocalAbsolute(directory)) return false;
        var target = Normalize(directory!);
        foreach (var rootValue in allowedRoots)
        {
            if (!IsLocalAbsolute(rootValue)) continue;
            var root = Normalize(rootValue);
            if (!IsStrictlyInside(target, root)) continue;
            var relative = target[(root.EndsWith('\\') ? root.Length : root.Length + 1)..];
            var first = relative.Split('\\')[0];
            if (OwnedFolderNames.Any(name => string.Equals(name, first, StringComparison.OrdinalIgnoreCase))) return true;
            // Raiz alternativa da pasta protegida (auditoria R10): BlackHole-<32 hex>, nada mais.
            if (ProtectedFolders.IsAppFolderName(first)) return true;
        }
        return false;
    }

    /// <summary>Pode ir entre aspas numa linha do cmd.exe sem ser reinterpretado (sem %, !, ^, aspas, &amp;, |, &lt;, &gt;).</summary>
    public static bool IsCmdSafe(string? path) => IsLocalAbsolute(path) && path!.IndexOfAny(ForbiddenForCmd) < 0;
}
