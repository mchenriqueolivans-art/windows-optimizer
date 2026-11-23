using System.IO;

namespace ResetExplode;

/// <summary>
/// "Restaurar removidos" (auditoria I5/M6): os dados vêm de <c>settings.json</c>, que qualquer programa da conta
/// edita, mas a restauração roda como administrador. Por isso nada é aceito só porque está no arquivo:
/// <list type="bullet">
/// <item>Registro: o comando gravado é o do DIÁRIO (o valor que o próprio app removeu, mesmo nome e mesmo texto),
/// nunca o do arquivo, e só para o alvo Run exato do tipo guardado.</item>
/// <item>Pasta Inicializar: o caminho original é refeito a partir da pasta Inicializar conhecida + nome do arquivo;
/// a cópia precisa estar na pasta de cópias certa (a de todos os usuários fica na pasta protegida); nada sobrescreve.</item>
/// </list>
/// </summary>
public static class StartupRestoreRules
{
    public static readonly IReadOnlyList<string> Kinds = new[] { "Run", "Run32", "Folder" };

    /// <summary>
    /// O comando que o app removeu deste alvo, conferido no diário: mesmo alvo (HKCU = HKEY_USERS\&lt;SID&gt;), mesmo
    /// nome, "antes" igual ao comando guardado e "aplicado" = removido. Nulo quando o diário não confirma.
    /// </summary>
    public static string? JournalCommand(IEnumerable<ChangeEntry> entries, ChangeTarget runTarget, string? userSid, string? storedCommand)
    {
        if (string.IsNullOrEmpty(storedCommand)) return null;
        var key = runTarget.ForUser(userSid).Key;
        var match = entries.LastOrDefault(entry =>
            entry.Target.Kind == ChangeKind.StartupItem && entry.Target.ForUser(userSid).Key == key &&
            entry.Before is { Exists: true } before && string.Equals(before.Data, storedCommand, StringComparison.Ordinal) &&
            entry.Applied is { Exists: false });
        return match?.Before.Data;
    }

    /// <summary>
    /// Nulo quando o atalho pode voltar; <paramref name="original"/> recebe o caminho refeito (pasta Inicializar
    /// conhecida + nome do arquivo), que é o único destino aceito.
    /// </summary>
    public static string? FolderProblem(string kind, bool machine, string? storedOriginal, string? storedBackup,
        string userStartup, string commonStartup, string userBackupFolder, string machineBackupFolder, out string? original)
    {
        original = null;
        if (kind != "Folder") return "Tipo de item da pasta Inicializar inválido.";
        if (string.IsNullOrWhiteSpace(storedOriginal) || string.IsNullOrWhiteSpace(storedBackup)) return "Cópia do atalho sem caminho.";
        var name = Path.GetFileName(storedOriginal);
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or ".." ||
            name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            return "Nome de atalho inválido.";
        var folder = machine ? commonStartup : userStartup;
        var derived = Path.Combine(folder, name);
        if (!string.Equals(Path.GetFullPath(storedOriginal), Path.GetFullPath(derived), StringComparison.OrdinalIgnoreCase))
            return "O caminho original não é a pasta Inicializar; nada foi gravado.";
        var backupFolder = machine ? machineBackupFolder : userBackupFolder;
        var backup = Path.GetFullPath(storedBackup);
        if (!string.Equals(Path.GetDirectoryName(backup), Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupFolder)), StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(backup).EndsWith("-" + name, StringComparison.OrdinalIgnoreCase))
            return machine
                ? "A cópia deste atalho (todos os usuários) não está na pasta protegida do BLACK HOLE; por segurança ele não volta sozinho."
                : "A cópia do atalho não está na pasta de cópias do BLACK HOLE.";
        original = derived;
        return null;
    }
}
