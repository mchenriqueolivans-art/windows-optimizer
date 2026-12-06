using System.Diagnostics;
using System.IO;

namespace ResetExplode;

/// <summary>
/// Abre um arquivo gerado pelo app sem ShellExecute no processo elevado (auditoria I6): <c>explorer.exe</c> por caminho
/// completo do Windows, com o caminho do arquivo como único argumento. O Explorer da sessão abre o arquivo com o
/// programa padrão, sem administrador.
/// </summary>
public static class ReportOpener
{
    public static ProcessStartInfo StartInfo(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !Path.IsPathFullyQualified(filePath) || filePath.Contains('"'))
            throw new ArgumentException("Caminho de relatório inválido.", nameof(filePath));
        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            UseShellExecute = false,
        };
        info.ArgumentList.Add(Path.GetFullPath(filePath));
        return info;
    }
}
