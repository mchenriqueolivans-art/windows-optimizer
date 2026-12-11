using System.Diagnostics;
using System.IO;

namespace ResetExplode;

/// <summary>
/// Abre um link no navegador padrão sem ShellExecute no processo elevado (mesma regra do <see cref="ReportOpener"/>,
/// auditoria I6): o app roda como administrador, e ShellExecute leria o programa do link em HKCU\Software\Classes,
/// que qualquer programa da conta pode trocar. Aqui vai pelo <c>explorer.exe</c> de caminho completo, com o endereço
/// como único argumento; o Explorer da sessão abre o navegador padrão sem administrador.
/// </summary>
public static class LinkOpener
{
    public static ProcessStartInfo StartInfo(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Any(c => c == '"' || char.IsWhiteSpace(c) || char.IsControl(c)) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new ArgumentException("Endereço inválido.", nameof(url));
        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "rundll32.exe"),
            UseShellExecute = false,
        };
        // rundll32 abre o link no navegador padrão. O explorer.exe, chamado daqui, abria a pasta Documentos em vez do site.
        info.ArgumentList.Add("url.dll,FileProtocolHandler");
        info.ArgumentList.Add(uri.AbsoluteUri.Replace(",", "%2C", StringComparison.Ordinal)); // vírgula codificada: o site lê igual
        return info;
    }

    /// <summary>Abre o link. Lança <see cref="ArgumentException"/> para endereço inválido e o erro do Windows se não abrir.</summary>
    public static void Open(string url) => Process.Start(StartInfo(url))?.Dispose();
}
