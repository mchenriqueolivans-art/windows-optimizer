using System.Diagnostics;
using System.IO;

namespace ResetExplode;

/// <summary>
/// O lado que mexe no Windows do "Corrigir tudo" (<see cref="AntiCheatFixPlan"/>). Só chama programas do System32 pelo
/// caminho completo, com o app já como administrador. Desligar o modo de teste não entra no Desfazer de propósito:
/// voltar a ligar só serviria para impedir os jogos de abrir.
/// </summary>
public static class AntiCheatFixer
{
    private static string Sys(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

    /// <summary>Desliga TESTSIGNING e a depuração do kernel na entrada atual do boot. Null = deu certo; senão, o erro.</summary>
    public static string? TurnOffTestMode()
    {
        foreach (var args in new[] { new[] { "/set", "{current}", "testsigning", "off" }, new[] { "/debug", "{current}", "off" } })
        {
            var (code, output) = Run("bcdedit.exe", args);
            if (code != 0) return $"O bcdedit recusou ({string.Join(' ', args)}): {output.Trim()}";
        }
        return null;
    }

    /// <summary>Reinicia em 10 s; com firmware=true, direto na tela da BIOS/UEFI (/fw). Null = pedido aceito.</summary>
    public static string? Restart(bool firmware)
    {
        var args = firmware ? new[] { "/r", "/fw", "/t", "10" } : new[] { "/r", "/t", "10" };
        var (code, output) = Run("shutdown.exe", args);
        if (code == 0) return null;
        return firmware
            ? "O Windows não aceitou reiniciar direto na BIOS (" + output.Trim() + "). Reinicie e aperte Del ou F2 enquanto o PC liga."
            : "O Windows não aceitou o reinício (" + output.Trim() + "). Reinicie pelo menu Iniciar.";
    }

    private static (int Code, string Output) Run(string exe, string[] args)
    {
        var start = new ProcessStartInfo(Sys(exe))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(start)!;
            string text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return (-1, "não respondeu"); }
            return (p.ExitCode, text);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
