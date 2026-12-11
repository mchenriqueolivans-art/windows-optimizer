using System.Diagnostics;
using System.IO;

namespace ResetExplode;

/// <summary>
/// RESOLVER do achado "BitLocker ligado" (pedido do dono, 11 Dez 2026): só com o consentimento do jogador roda
/// manage-bde -off no disco do Windows. Não tem Desfazer automático: religar cria uma chave de recuperação nova, que a
/// própria pessoa precisa guardar (Configurações › Privacidade e segurança › Criptografia do dispositivo).
/// </summary>
public partial class MainWindow
{
    private bool _bitLockerBusy;

    private async void RunBitLockerOff(DiagnosticFinding finding)
    {
        if (_bitLockerBusy || AnySystemOperationInProgress) return;
        var drive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
        var body = Loc.T("O BitLocker vai ser desligado e o disco do Windows descriptografado. Isso pode levar de minutos a horas; dá para usar o PC enquanto isso, mas não desligue no meio.") + "\n\n" +
                   Loc.T("Depois disso, quem pegar este disco consegue ler os arquivos. Para religar, use Configurações › Privacidade e segurança › Criptografia do dispositivo (uma chave de recuperação nova é criada; guarde-a).") + "\n\n" +
                   Loc.T("Você concorda em desligar o BitLocker deste PC?");
        if (IsOptimizationTestMode || PcDiagnostics.BitLockerPreview)
        {
            GlassDialog.Tell(this, Loc.T(finding.Title), Loc.T("Modo teste: nada é alterado.") + "\n\n" + body);
            return;
        }
        if (!GlassDialog.AskDanger(this, Loc.T("Desligar o BitLocker?"), body, Loc.T("SIM, DESLIGAR"), Loc.T("CANCELAR"))) return;

        _bitLockerBusy = true;
        (int Code, string Output) result;
        try { result = await Task.Run(() => ManageBdeOff(drive)); }
        finally { _bitLockerBusy = false; }

        Toast(Loc.T(result.Code == 0 ? "BitLocker sendo desligado" : "BitLocker não foi desligado"),
            result.Code == 0
                ? Loc.T("A descriptografia começou e continua sozinha em segundo plano.")
                : Loc.T("O Windows recusou o pedido.") + " " + result.Output, "");
        RefreshDiagnostics(force: true);
    }

    private static (int Code, string Output) ManageBdeOff(string drive)
    {
        try
        {
            var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "manage-bde.exe");
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-off");
            start.ArgumentList.Add(drive);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(60_000);
            var lastLine = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
            return (process.ExitCode, lastLine);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
