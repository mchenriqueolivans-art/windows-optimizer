using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>Lado Windows da abertura automática: tarefa no Agendador (schtasks) e limpeza da chave Run antiga.</summary>
public static partial class AutoStart
{
    /// <summary>O lançador ao lado deste exe (instalação de verdade); nulo numa cópia solta.</summary>
    public static string? InstalledLauncher()
    {
        var path = Environment.ProcessPath;
        if (path is null) return null;
        var launcher = Path.Combine(Path.GetDirectoryName(path)!, SetupPaths.ExecutableName);
        return File.Exists(launcher) ? launcher : null;
    }

    /// <summary>A tarefa existe (o Agendador grava cada tarefa como arquivo em System32\Tasks; o app elevado lê).</summary>
    public static bool IsRegistered()
    {
        try { return File.Exists(Path.Combine(Environment.SystemDirectory, "Tasks", TaskName.TrimStart('\\'))); }
        catch (Exception) { return false; }
    }

    public static bool HasLegacyRunEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(LegacyValueName) is string;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Na abertura do app: deixa a tarefa como a manutenção pede e tira a entrada antiga da chave Run.</summary>
    public static void Sync(bool wanted)
    {
        if (HasLegacyRunEntry() || IsRegistered() != wanted || (wanted && PointsElsewhere())) Set(wanted);
    }

    /// <summary>A tarefa abre outro caminho (ex.: a pasta antiga BLACK HOLE, antes da 1.2): refaz no lançador atual.</summary>
    private static bool PointsElsewhere()
    {
        var launcher = InstalledLauncher();
        if (launcher is null || !IsRegistered()) return false;
        try { return !File.ReadAllText(Path.Combine(Environment.SystemDirectory, "Tasks", TaskName.TrimStart('\\'))).Contains(launcher, StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    /// <summary>Liga ou desliga. Devolve nulo quando deu certo, senão o motivo em português.</summary>
    public static string? Set(bool on)
    {
        RemoveLegacyRunEntry();
        try
        {
            if (!on)
            {
                if (IsRegistered()) WindowsProcess.Run("schtasks.exe", "/Delete", "/TN", TaskName, "/F");
                return null;
            }
            if (!Elevation.IsElevated) return "Abra o HIDRA como administrador para ele abrir com o Windows.";
            var launcher = InstalledLauncher();
            if (launcher is null || !IsProtectedInstall(launcher)) return "Só a versão instalada do HIDRA abre com o Windows.";
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (sid is null || !UserSid.IsMatch(sid)) return "O Windows não informou a conta para a abertura automática.";

            // O XML fica na pasta instalada (só o administrador grava): um programa da conta não troca o arquivo
            // entre a gravação e a leitura do schtasks.
            var xmlPath = Path.Combine(Path.GetDirectoryName(launcher)!, "abrir-com-windows.xml");
            File.WriteAllText(xmlPath, TaskXml(launcher, sid), Encoding.Unicode);
            try { WindowsProcess.Run("schtasks.exe", "/Create", "/TN", TaskName, "/XML", xmlPath, "/F"); }
            finally { File.Delete(xmlPath); }
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException
                                       or TimeoutException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            return "O Windows não deixou registrar a abertura automática: " + ex.Message;
        }
    }

    /// <summary>O lançador está dentro da pasta de instalação em Arquivos de Programas.</summary>
    private static bool IsProtectedInstall(string launcher)
    {
        try { return SetupPaths.IsSameOrInside(launcher, SetupRuntime.DefaultLayout().InstallDirectory); }
        catch (ArgumentException) { return false; }
    }

    private static void RemoveLegacyRunEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(LegacyValueName, throwOnMissingValue: false);
        }
        catch (Exception) { }
    }
}
