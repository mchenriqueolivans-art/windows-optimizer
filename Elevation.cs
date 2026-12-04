using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace ResetExplode;

/// <summary>
/// O Hermes Optimizer publicado só abre como administrador (o lançador BlackHole.exe pede; pedido do dono, 4 Dez
/// 2026). Uma cópia sem administrador (build de desenvolvimento) pede elevação na hora da ação: reabre como
/// administrador e esta instância sai. No app publicado a reabertura passa SEMPRE pelo
/// lançador (<see cref="SetupPaths.ExecutableName"/>), que limpa CORECLR_/DOTNET_/COMPlus_ do ambiente (auditoria R5);
/// o build de desenvolvimento reabre o próprio exe.
/// </summary>
public static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>O exe a reabrir elevado: o lançador ao lado do núcleo publicado, ou o próprio exe em desenvolvimento.</summary>
    public static string? RelaunchTarget(string? processPath, Func<string, bool> fileExists)
    {
        if (string.IsNullOrEmpty(processPath)) return null;
        if (!LauncherContract.IsPublishedCore(processPath)) return processPath;
        var launcher = Path.Combine(Path.GetDirectoryName(processPath)!, SetupPaths.ExecutableName);
        return fileExists(launcher) ? launcher : null; // núcleo sem lançador: não eleva direto (R5)
    }

    /// <summary>Abre uma cópia elevada (UAC). Falso quando a pessoa recusou ou não há o que abrir.</summary>
    public static bool TryRelaunchElevated(IEnumerable<string>? arguments = null) =>
        TryStartElevated(arguments, wait: false, out _);

    /// <summary>Roda uma cópia elevada com argumentos e espera o código de saída (ex.: <c>--install</c>).</summary>
    public static bool TryRunElevated(IEnumerable<string> arguments, out int exitCode) =>
        TryStartElevated(arguments, wait: true, out exitCode);

    private static bool TryStartElevated(IEnumerable<string>? arguments, bool wait, out int exitCode)
    {
        exitCode = -1;
        if (DemoBuild.IsOn) return false; // versão de teste: nunca pede administrador
        var target = RelaunchTarget(Environment.ProcessPath, File.Exists);
        if (target is null) return false;
        var start = new ProcessStartInfo(target)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(target)!,
        };
        foreach (var argument in arguments ?? Array.Empty<string>()) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return false;
            if (wait)
            {
                process.WaitForExit();
                exitCode = process.ExitCode;
            }
            return true;
        }
        catch (Win32Exception) { return false; } // a pessoa recusou o pedido do Windows
    }
}
