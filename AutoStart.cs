using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ResetExplode;

/// <summary>
/// Abrir com o Windows, escondido na bandeja (para a Manutenção Programada rodar no horário). O Hermes exige
/// administrador para abrir, e o Windows NÃO abre um programa que pede administrador pela chave Run (ele some sem
/// aviso). Por isso a abertura é uma tarefa agendada de logon da PRÓPRIA conta com "privilégios mais altos": abre o
/// lançador instalado com <c>--tray</c>, já elevado, sem UAC no logon. Só registra a cópia instalada em Arquivos de
/// Programas (pasta que só o administrador grava): um exe que a conta pudesse trocar nunca vira tarefa elevada.
/// Desligar a manutenção apaga a tarefa. A entrada antiga da chave Run (versões 1.0.1 a 1.0.3) é apagada sempre.
/// </summary>
public static partial class AutoStart
{
    public const string TrayArgument = "--tray";
    public const string TaskName = @"\BlackHole\AbrirComWindows";
    /// <summary>Valor antigo em HKCU\...\Run (quando o app abria sem administrador). Só é apagado.</summary>
    public const string LegacyValueName = "HermesOptimizer";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private static readonly Regex UserSid = new(@"^S-1-5-21-\d+-\d+-\d+-\d+$", RegexOptions.CultureInvariant);

    /// <summary>Verdadeiro quando o app foi aberto pelo logon do Windows para ficar só na bandeja.</summary>
    public static bool IsTrayStart(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg?.Trim(), TrayArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// XML da tarefa (esquema 1.2), exatamente o que é registrado: logon desta conta, token interativo dela com
    /// privilégio mais alto, sem limite de tempo (o app fica na bandeja) e prioridade normal (o 7 padrão do
    /// Agendador deixaria o Hermes, e o que ele abrir, abaixo do normal).
    /// </summary>
    public static string TaskXml(string launcherPath, string userSid)
    {
        if (string.IsNullOrWhiteSpace(launcherPath) || !Path.IsPathFullyQualified(launcherPath) || launcherPath.Contains('"') ||
            !string.Equals(Path.GetFileName(launcherPath), SetupPaths.ExecutableName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Caminho do lançador inválido.", nameof(launcherPath));
        if (!UserSid.IsMatch(userSid ?? ""))
            throw new ArgumentException("SID de usuário inválido.", nameof(userSid));

        XElement E(string name, params object[] content) => new(Ns + name, content);
        var document = new XDocument(
            E("Task", new XAttribute("version", "1.2"),
                E("RegistrationInfo",
                    E("Author", "Hermes Optimizer"),
                    E("Description", "Abre o Hermes Optimizer escondido perto do relógio quando você entra no Windows, para a Manutenção Programada rodar no horário. Desligue a manutenção no app para remover."),
                    E("URI", TaskName)),
                E("Triggers",
                    E("LogonTrigger",
                        E("Enabled", "true"),
                        E("UserId", userSid!),
                        E("Delay", "PT20S"))),
                E("Principals",
                    E("Principal", new XAttribute("id", "Author"),
                        E("UserId", userSid!),
                        E("LogonType", "InteractiveToken"),
                        E("RunLevel", "HighestAvailable"))),
                E("Settings",
                    E("MultipleInstancesPolicy", "IgnoreNew"),
                    E("DisallowStartIfOnBatteries", "false"),
                    E("StopIfGoingOnBatteries", "false"),
                    E("AllowHardTerminate", "true"),
                    E("StartWhenAvailable", "false"),
                    E("RunOnlyIfNetworkAvailable", "false"),
                    E("IdleSettings", E("StopOnIdleEnd", "false"), E("RestartOnIdle", "false")),
                    E("AllowStartOnDemand", "true"),
                    E("Enabled", "true"),
                    E("Hidden", "false"),
                    E("RunOnlyIfIdle", "false"),
                    E("WakeToRun", "false"),
                    E("ExecutionTimeLimit", "PT0S"),
                    E("Priority", "5")),
                E("Actions", new XAttribute("Context", "Author"),
                    E("Exec",
                        E("Command", Path.GetFullPath(launcherPath)),
                        E("Arguments", TrayArgument),
                        E("WorkingDirectory", Path.GetDirectoryName(Path.GetFullPath(launcherPath))!)))));
        return document.Declaration + document.ToString();
    }
}
