using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Gera o PDF do relatório imprimindo o HTML com o Edge (vem em todo Windows 10/11) em modo oculto, com um perfil
/// temporário só para isso (não toca no perfil do usuário). Sem Edge, tenta o Chrome. Nada é baixado.
/// </summary>
public static class PdfExport
{
    /// <summary>O navegador instalado na máquina (só caminhos de HKLM e Arquivos de Programas: a conta não consegue trocar).</summary>
    public static string? BrowserPath()
    {
        foreach (var exe in new[] { "msedge.exe", "chrome.exe" })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
                if (key?.GetValue(null) is string p && IsMachinePath(p.Trim('"')) && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch (Exception) { }
        }
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            if (string.IsNullOrEmpty(root)) continue;
            foreach (var rel in new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" })
            {
                var p = Path.Combine(root, rel);
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    private static bool IsMachinePath(string p)
    {
        var full = Path.GetFullPath(p);
        return new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(Environment.GetFolderPath).Where(r => r.Length > 0)
            .Any(r => full.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Pasta de trabalho do PDF. Como administrador: dentro da pasta protegida (<c>%ProgramData%\BlackHole\Relatorio</c>,
    /// só Administradores e SYSTEM; a subpasta herda essa ACL), para a conta não trocar o HTML, o perfil do navegador
    /// nem o PDF por um link (auditoria 16). Sem administrador (build de teste), a pasta temporária da própria conta basta.
    /// </summary>
    private static string NewWorkFolder()
    {
        var root = Elevation.IsElevated ? ProtectedFolders.EnsureReportFolder() : Path.GetTempPath();
        return Path.Combine(root, "HermesRelatorio-" + Guid.NewGuid().ToString("N")[..10]);
    }

    /// <summary>Salva o HTML como PDF em <paramref name="pdfPath"/>. Falso = sem navegador ou falhou (o chamador salva em HTML).</summary>
    public static async Task<bool> SaveAsync(string html, string pdfPath)
    {
        var browser = BrowserPath();
        if (browser is null) return false;
        string work;
        try { work = NewWorkFolder(); }
        catch (Exception) { return false; } // pasta protegida indisponível: o chamador salva em HTML
        try
        {
            Directory.CreateDirectory(work);
            var htmlPath = Path.Combine(work, "relatorio.html");
            var outPdf = Path.Combine(work, "relatorio.pdf");
            await File.WriteAllTextAsync(htmlPath, html, new UTF8Encoding(false));
            var psi = new ProcessStartInfo(browser)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            foreach (var a in new[]
            {
                "--headless", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions",
                "--disable-sync", "--no-pdf-header-footer", "--print-to-pdf-no-header",
                "--user-data-dir=" + Path.Combine(work, "perfil"), "--print-to-pdf=" + outPdf, new Uri(htmlPath).AbsoluteUri,
            }) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try { await proc.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch (Exception) { }
                return false;
            }
            // Lê o PDF pelo handle da pasta de trabalho: recusa link, junção e arquivo com outros nomes (link físico).
            byte[] pdf;
            using (var folder = NoFollowDirectory.OpenTrusted(work))
            {
                if (!folder.Exists("relatorio.pdf")) return false;
                pdf = folder.ReadAllBytes("relatorio.pdf", 512L * 1024 * 1024);
            }
            if (pdf.Length < 1000) return false;
            await File.WriteAllBytesAsync(pdfPath, pdf);
            return true;
        }
        catch (Exception) { return false; }
        finally
        {
            // O Edge às vezes segura o perfil por um instante depois de sair.
            _ = Task.Run(async () =>
            {
                for (int i = 0; i < 5; i++)
                {
                    try { if (Directory.Exists(work)) Directory.Delete(work, true); return; }
                    catch (Exception) { await Task.Delay(1500); }
                }
            });
        }
    }
}

public static partial class ProtectedFolders
{
    public const string ReportFolderName = "Relatorio";

    /// <summary><c>%ProgramData%\BlackHole\Relatorio</c>: rascunho do PDF do relatório (HTML, perfil do navegador, PDF).</summary>
    public static string EnsureReportFolder() => EnsureUnderAppRoot(ReportFolderName);
}
