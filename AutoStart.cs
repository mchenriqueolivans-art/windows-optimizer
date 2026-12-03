using System.IO;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Abrir com o Windows, escondido na bandeja (só para a Manutenção Programada rodar no horário). Usa a chave Run da
/// PRÓPRIA conta (HKCU, sem administrador, sem UAC no logon) apontando para o lançador instalado com <c>--tray</c>.
/// Desligar a manutenção apaga a entrada. Fora da pasta instalada (cópia de teste) não registra nada.
/// </summary>
public static class AutoStart
{
    public const string TrayArgument = "--tray";
    public const string ValueName = "HermesOptimizer";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>O comando gravado na chave Run: lançador entre aspas + --tray.</summary>
    public static string CommandFor(string launcherPath) => $"\"{launcherPath}\" {TrayArgument}";

    /// <summary>Verdadeiro quando o app foi aberto pelo logon do Windows para ficar só na bandeja.</summary>
    public static bool IsTrayStart(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg?.Trim(), TrayArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>O lançador ao lado deste exe (instalação de verdade); nulo numa cópia solta.</summary>
    public static string? InstalledLauncher()
    {
        var path = Environment.ProcessPath;
        if (path is null) return null;
        var launcher = Path.Combine(Path.GetDirectoryName(path)!, SetupPaths.ExecutableName);
        return File.Exists(launcher) ? launcher : null;
    }

    public static bool IsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Liga ou desliga. Devolve nulo quando deu certo, senão o motivo em português.</summary>
    public static string? Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (!on)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return null;
            }
            var launcher = InstalledLauncher();
            if (launcher is null) return "Só a versão instalada do Hermes abre com o Windows.";
            key.SetValue(ValueName, CommandFor(launcher), RegistryValueKind.String);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return "O Windows não deixou registrar a abertura automática: " + ex.Message;
        }
    }
}
