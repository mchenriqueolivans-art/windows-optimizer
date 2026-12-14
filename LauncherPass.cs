using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Regra do dono (14 Dez 2026): o HIDRA só abre pelo launcher BLACK HOLE, como na Riot. Ao clicar em ABRIR, o launcher
/// grava em HKCU\Software\BLACK HOLE\Launcher o "passe" Abrir_otimizador = "ticks UTC|PID do launcher|nonce" e abre o
/// HIDRA. Aqui o passe é conferido (recente e com o launcher registrado vivo naquele PID) e apagado. Sem passe, o HIDRA
/// abre o launcher (sem administrador, pelo Explorer) e fecha. Ficam de fora: a abertura com o Windows (--tray) e a volta da atualização.
/// É uma trava de uso, não de segurança: quem mexe no registro da própria conta consegue passar.
/// </summary>
public static class LauncherPass
{
    public const string RegistryKey = @"Software\BLACK HOLE\Launcher";
    public const string AppId = "otimizador";
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(60);
    public const string LauncherPage = "https://blackholecup.com.br/launcher";

    /// <summary>Aberturas que não passam pelo launcher de propósito: logon do Windows (bandeja) e a volta da atualização.</summary>
    public static bool Exempt(IEnumerable<string?> args) => args.Any(a =>
        string.Equals(a?.Trim(), AutoStart.TrayArgument, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(a?.Trim(), AppUpdate.UpdatedFlag, StringComparison.OrdinalIgnoreCase));

    /// <summary>Confere o passe. Puro: o caminho do processo do PID vem de fora.</summary>
    public static bool Valid(string? ticket, DateTime nowUtc, string? launcherPath, Func<int, string?> processPath)
    {
        if (string.IsNullOrWhiteSpace(ticket) || string.IsNullOrWhiteSpace(launcherPath)) return false;
        var parts = ticket.Split('|');
        if (parts.Length != 3 || !long.TryParse(parts[0], out var ticks) || !int.TryParse(parts[1], out var pid) || parts[2].Length < 16) return false;
        if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return false;
        var age = nowUtc - new DateTime(ticks, DateTimeKind.Utc);
        if (age < TimeSpan.FromSeconds(-5) || age > MaxAge) return false;
        if (!string.Equals(Path.GetFileName(launcherPath), "BlackHole.exe", StringComparison.OrdinalIgnoreCase)) return false;
        var running = processPath(pid);
        return running is not null && string.Equals(Path.GetFullPath(running), Path.GetFullPath(launcherPath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lê, apaga e confere o passe deste app.</summary>
    public static bool Consume()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryKey, writable: true);
            if (key is null) return false;
            var ticket = key.GetValue("Abrir_" + AppId) as string;
            try { key.DeleteValue("Abrir_" + AppId, throwOnMissingValue: false); } catch { }
            return Valid(ticket, DateTime.UtcNow, LauncherExe(), ProcessPath);
        }
        catch { return false; }
    }

    /// <summary>Caminho do launcher instalado (registrado por ele), se o arquivo existir.</summary>
    public static string? LauncherExe()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryKey);
            return key?.GetValue("Path") is string p && File.Exists(p) ? p : null;
        }
        catch { return null; }
    }

    static string? ProcessPath(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.MainModule?.FileName; }
        catch { return null; }
    }

    /// <summary>
    /// Abre o launcher. Segurança: o caminho vem do registro da conta (HKCU), que qualquer programa da conta troca, e o
    /// HIDRA roda como administrador. Por isso NUNCA é aberto direto daqui: vai pelo explorer.exe de C:\Windows, que abre
    /// sem administrador; o launcher pede o próprio UAC. Assim um caminho trocado não ganha administrador escondido.
    /// Só aceita BlackHole.exe. Falso se não houver launcher instalado.
    /// </summary>
    public static bool OpenLauncher()
    {
        var exe = LauncherExe();
        if (exe is null || !string.Equals(Path.GetFileName(exe), "BlackHole.exe", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            { UseShellExecute = false };
            info.ArgumentList.Add(exe);
            Process.Start(info)?.Dispose();
            return true;
        }
        catch { return false; }
    }

    /// <summary>Fecha o launcher (Modo de Jogo): pede para fechar e, se não sair em 3 s, encerra. Só o do caminho registrado.</summary>
    public static void CloseLauncher()
    {
        var exe = LauncherExe();
        if (exe is null) return;
        foreach (var p in Process.GetProcessesByName("BlackHole"))
        {
            using (p)
            {
                try
                {
                    if (!string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    p.CloseMainWindow();
                    if (!p.WaitForExit(3000)) p.Kill();
                }
                catch { /* já fechou ou sem acesso: segue */ }
            }
        }
    }
}
