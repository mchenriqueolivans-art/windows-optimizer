using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ResetExplode;

/// <summary>
/// A tarefa de logon que roda o restaurador (cópia do app FORA da pasta do app, na pasta protegida) com
/// <c>--subscription-check</c>: decide em segundos e sai. Nada fica residente durante o jogo.
/// </summary>
public sealed record RestoreTaskDefinition(string Name, string Command, string Arguments, string UserSid)
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>XML do Agendador de Tarefas (esquema 1.2), exatamente o que é registrado.</summary>
    public string ToXml()
    {
        XElement E(string name, params object[] content) => new(Ns + name, content);
        var document = new XDocument(
            E("Task", new XAttribute("version", "1.2"),
                E("RegistrationInfo",
                    E("Author", "Hermes Optimizer"),
                    E("Description", "Desfaz as configurações do Windows alteradas pelo Hermes Optimizer quando o aplicativo é removido ou a assinatura vence. Roda no logon, decide e sai."),
                    E("URI", Name)),
                E("Triggers",
                    E("LogonTrigger",
                        E("Enabled", "true"),
                        E("UserId", UserSid),
                        E("Delay", "PT1M"))),
                // Roda como SYSTEM (auditoria I1): sem o ambiente do usuário (HKCU\Environment, DOTNET_*), que qualquer
                // programa da conta pode mudar. O gatilho continua sendo o logon DA PESSOA: o perfil dela
                // (HKEY_USERS\<SID>) está carregado e os ajustes de usuário voltam por esse caminho exato.
                E("Principals",
                    E("Principal", new XAttribute("id", "Author"),
                        E("UserId", RestoreTaskPlanner.SystemSid),
                        E("LogonType", "ServiceAccount"),
                        E("RunLevel", "HighestAvailable"))),
                E("Settings",
                    E("MultipleInstancesPolicy", "IgnoreNew"),
                    E("DisallowStartIfOnBatteries", "false"),
                    E("StopIfGoingOnBatteries", "false"),
                    E("AllowHardTerminate", "true"),
                    E("StartWhenAvailable", "true"),
                    E("RunOnlyIfNetworkAvailable", "false"),
                    E("IdleSettings", E("StopOnIdleEnd", "false"), E("RestartOnIdle", "false")),
                    E("AllowStartOnDemand", "true"),
                    E("Enabled", "true"),
                    E("Hidden", "false"),
                    E("RunOnlyIfIdle", "false"),
                    E("WakeToRun", "false"),
                    E("ExecutionTimeLimit", "PT30M"),
                    E("Priority", "7")),
                E("Actions", new XAttribute("Context", "Author"),
                    E("Exec",
                        E("Command", Command),
                        E("Arguments", Arguments)))));
        return document.Declaration + document.ToString();
    }

    /// <summary>Impressão digital da definição: muda se qualquer detalhe mudar, para regravar a tarefa.</summary>
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ToXml())))[..16];
}

/// <summary>Registra e remove a tarefa. A implementação real (schtasks) nunca é chamada pelos testes.</summary>
public interface IRestoreTaskScheduler
{
    void Register(RestoreTaskDefinition definition);
    void Remove(string taskName);
}

public enum RestoreTaskAction { None, Register, Remove }

public static class RestoreTaskPlanner
{
    public const string TaskName = @"\BlackHole\Restauracao";
    public const string Arguments = "--subscription-check";
    public const string SystemSid = "S-1-5-18";
    private static readonly Regex UserSid = new(@"^S-1-5-21-\d+-\d+-\d+-\d+$", RegexOptions.CultureInvariant);

    public static RestoreTaskDefinition Define(string restorerExecutablePath, string userSid)
    {
        if (string.IsNullOrWhiteSpace(restorerExecutablePath) || !Path.IsPathFullyQualified(restorerExecutablePath) ||
            !restorerExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || restorerExecutablePath.Contains('"'))
            throw new ArgumentException("Caminho do restaurador inválido.", nameof(restorerExecutablePath));
        if (!UserSid.IsMatch(userSid ?? ""))
            throw new ArgumentException("SID de usuário inválido.", nameof(userSid));
        return new RestoreTaskDefinition(TaskName, Path.GetFullPath(restorerExecutablePath), Arguments, userSid!);
    }

    /// <summary>A tarefa passa a existir a partir da primeira alteração restaurável (e é regravada se a definição mudou).</summary>
    public static RestoreTaskAction AfterChange(int restorableEntries, string? registeredFingerprint, RestoreTaskDefinition desired) =>
        restorableEntries > 0 && !string.Equals(registeredFingerprint, desired.Fingerprint, StringComparison.Ordinal)
            ? RestoreTaskAction.Register
            : RestoreTaskAction.None;

    /// <summary>Só depois de uma restauração completa (nada falhou, nada recusado, diário arquivado ou vazio) a tarefa sai.</summary>
    public static RestoreTaskAction AfterRestore(RestoreResult result, string? registeredFingerprint) =>
        registeredFingerprint is not null && result.Succeeded && (result.ArchivePath is not null || result.Items.Count == 0)
            ? RestoreTaskAction.Remove
            : RestoreTaskAction.None;
}
