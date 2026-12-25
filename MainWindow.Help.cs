using System.IO;
using System.Text;
using System.Windows;

namespace ResetExplode;

/// <summary>Configurações › Ajuda: copiar o relatório de erro, suporte e termos (pedido do dono, 11 Dez 2026).</summary>
public partial class MainWindow
{
    internal const string SupportUrl = "https://discord.com/channels/1543646911444291637/1581175406571163648";
    internal const string TermsUrl = "https://blackholecup.com.br/hermes/termos";

    private void BtnCopyErrorReport_Click(object sender, RoutedEventArgs e)
    {
        var report = CrashReport.Build(CrashLog.DefaultFolder, 3, Environment.UserName);
        try { Clipboard.SetText(report); }
        catch (System.Runtime.InteropServices.ExternalException) { return; }
        Toast(Loc.T("Relatório copiado"), Loc.T("Cole na conversa com o suporte."), "");
    }

    private void BtnSupport_Click(object sender, RoutedEventArgs e) => LinkOpener.Open(SupportUrl);

    private void BtnTerms_Click(object sender, RoutedEventArgs e) => LinkOpener.Open(TermsUrl);

    private void Terms_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e) => LinkOpener.Open(TermsUrl);
}

/// <summary>Texto do "Copiar relatório de erro": versão, Windows e os últimos erros, sem o nome do usuário.</summary>
public static class CrashReport
{
    public static string Build(string folder, int maxFiles, string userName)
    {
        var text = new StringBuilder()
            .AppendLine("HIDRA Optimizer · relatório de erro")
            .AppendLine("Versão: " + (typeof(CrashReport).Assembly.GetName().Version?.ToString() ?? "?"))
            .AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " 64 bits" : ""))
            .AppendLine();
        string[] files;
        try { files = Directory.Exists(folder) ? Directory.GetFiles(folder, "erro-*.txt") : Array.Empty<string>(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { files = Array.Empty<string>(); }
        if (files.Length == 0) text.AppendLine("Nenhum erro registrado.");
        foreach (var file in files.OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).Take(maxFiles))
        {
            try { text.AppendLine("----- " + Path.GetFileName(file)).AppendLine(File.ReadAllText(file).Trim()).AppendLine(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var result = text.ToString();
        return string.IsNullOrEmpty(userName) ? result : result.Replace(userName, "<usuario>", StringComparison.OrdinalIgnoreCase);
    }
}
