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

    private bool? _diskProtected;
    private void DiskProtection_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (_diskProtected == true || PreviewVideo || PcDiagnostics.BitLockerPreview)
        {
            RunBitLockerOff();
            return;
        }
        try { Process.Start(DiagnosticShortcuts.StartInfo(new("BitLocker", "control.exe", "/name Microsoft.BitLockerDriveEncryption", "BitLocker")))?.Dispose(); }
        catch { GlassDialog.Tell(this, "BitLocker", "Procure Criptografia do dispositivo nas configurações do Windows."); }
    }

    private async void RunBitLockerOff()
    {
        if (AnySystemOperationInProgress || !IsLoaded) return;
        var drive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
        var body = "O Windows vai remover a criptografia do disco em segundo plano. Para voltar a proteger seus arquivos, reative o BitLocker no Windows.";
        if (PreviewVideo || PcDiagnostics.BitLockerPreview)
        {
            new BitLockerProgressWindow(this, drive, simulated: true).Show(); // modo teste: só a animação, nada muda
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
        if (result.Code == 0) new BitLockerProgressWindow(this, drive, simulated: false).Show();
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
