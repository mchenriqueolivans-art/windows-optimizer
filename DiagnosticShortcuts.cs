using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>Atalho que abre no Windows a tela certa para resolver um achado. Command = o que roda (mostrado na tela).</summary>
public sealed record DiagnosticShortcut(string ButtonText, string File, string Arguments, string Where)
{
    /// <summary>Como aparece para a pessoa: o comando exato que o botão roda (o mesmo que daria para digitar no Executar).</summary>
    public string Command => string.IsNullOrEmpty(Arguments) ? File : File + " " + Arguments;
}

/// <summary>
/// Pedido do dono (3 Dez 2026): o "Como resolver" abre um painel no meio da tela com o passo a passo e, quando existe,
/// um botão que leva direto à tela do Windows (ms-settings:, painel de controle, Gerenciador de Dispositivos) ou ao site
/// oficial do driver. Só ABRE a tela: nada é alterado pelo app. BIOS/hardware não têm atalho (não dá para abrir daqui).
/// </summary>
public static class DiagnosticShortcuts
{
    public static DiagnosticFinding KeyboardGuide { get; } = new(
        "keyboard-guide", "Problemas com o teclado?",
        "Se uma tecla falha ou fica presa, comece pela limpeza. Se voltar a funcionar, pode fechar este guia.",
        DiagnosticSeverity.Warning, DiagnosticFix.Guide,
        "1) Desligue o PC e desconecte ou desligue o teclado externo. Passe um pincel macio e seco entre as teclas, sem removê-las nem aplicar líquidos. Reconecte, ligue o PC e teste. " +
        "2) Se a falha continuar, use o botão abaixo ou pressione Win + X e escolha Gerenciador de Dispositivos. Abra “Teclados”. " +
        "3) Para identificar um teclado USB, veja qual item desaparece e volta ao reconectá-lo. Se tiver dúvida ou não tiver outra forma de digitar sua senha, pare aqui. " +
        "4) Clique com o botão direito apenas no teclado com problema. Escolha “Desinstalar dispositivo” e mantenha o pacote de driver. Salve seu trabalho. " +
        "5) Reinicie o PC e teste as teclas novamente. Se a falha persistir em um teclado externo, experimente outra porta ou outro computador.");

    public static DiagnosticFinding MicrophoneGuide { get; } = new(
        "microphone-guide", "Problemas com o microfone?",
        "Confira o mudo, a entrada em Configurações › Sistema › Som e a permissão do aplicativo para usar o microfone.",
        DiagnosticSeverity.Warning, DiagnosticFix.Guide,
        "1) Use o botão abaixo ou pressione Win + X e escolha Gerenciador de Dispositivos. Abra “Entradas e saídas de áudio”. " +
        "2) Encontre o microfone usado no Teste de Voz e clique nele com o botão direito. O nome varia conforme o aparelho. Se não tiver certeza, pare aqui. " +
        "3) Selecione “Desinstalar dispositivo” apenas no microfone com problema. Mantenha os demais dispositivos e o pacote de driver. Salve seu trabalho antes de reiniciar. " +
        "4) Desconecte o microfone externo antes de reiniciar o PC. Mantenha-o desconectado durante toda a reinicialização. Só reconecte quando a área de trabalho do Windows aparecer. Teste a voz. Se a falha continuar, tente outra porta ou outro PC.");

    public static DiagnosticShortcut? For(DiagnosticFinding f) => f.Id switch
    {
        "mouse-acceleration" => new("ABRIR OPÇÕES DO MOUSE", "control.exe", "main.cpl,,2", "Propriedades do Mouse › Opções de ponteiro"),
        "keyboard-filter-keys" or "keyboard-accessibility-hotkeys" =>
            new("ABRIR CONFIGURAÇÕES DO TECLADO", "ms-settings:easeofaccess-keyboard", "", "Configurações › Acessibilidade › Teclado"),
        "monitor-low-hz" => new("ABRIR VÍDEO AVANÇADO", "ms-settings:display-advanced", "", "Configurações › Sistema › Tela › Vídeo avançado"),
        "devices-error" or "network-generic-driver" or "microphone-guide" or "keyboard-guide" =>
            new("ABRIR GERENCIADOR DE DISPOSITIVOS", "devmgmt.msc", "", "Gerenciador de Dispositivos"),
        "stability-bsod" or "stability-shutdown" or "stability-whea" =>
            new("ABRIR MONITOR DE CONFIABILIDADE", "perfmon.exe", "/rel", "Monitor de Confiabilidade (histórico de falhas, dia a dia)"),
        "security-tpm-secureboot" => new("VER O TPM DESTE PC", "tpm.msc", "", "Gerenciamento do TPM (só leitura)"),
        "gpu-old-driver" or "gpu-no-driver" => GpuSite(f.Detail),
        // Sem compressão de vídeo: driver (site da placa). Modelo sem NVENC ou vídeo integrado desligado: BIOS, sem botão.
        "video-encoder-missing" when f.Detail.Contains("driver", StringComparison.OrdinalIgnoreCase) => GpuSite(f.Detail),
        // Página Anti-Cheat (3 Dez 2026). Modo de teste e Vanguard não têm botão: pedem administrador ou reinício.
        "ac-drivers" => new("ABRIR GERENCIADOR DE DISPOSITIVOS", "devmgmt.msc", "", "Gerenciador de Dispositivos"),
        "uefi" or "iommu" => new("ABRIR RECUPERAÇÃO", "ms-settings:recovery", "", "Configurações › Recuperação › Inicialização avançada"),
        "ac-hvci" => new("ABRIR ISOLAMENTO DE NÚCLEO", "windowsdefender://coreisolation", "", "Segurança do Windows › Isolamento de Núcleo"),
        "ac-tpm" => new("VER O TPM DESTE PC", "tpm.msc", "", "Gerenciamento do TPM (só leitura)"),
        "ac-secureboot" => new("VER NAS INFORMAÇÕES DO SISTEMA", "msinfo32.exe", "", "Informações do Sistema › Estado da Inicialização Segura"),
        _ => null,
    };

    /// <summary>Site oficial de drivers pelo fabricante citado no achado (o nome da placa vem no texto).</summary>
    private static DiagnosticShortcut? GpuSite(string detail) =>
        detail.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? new("ABRIR SITE DA NVIDIA", "https://www.nvidia.com/pt-br/drivers/", "", "Site oficial de drivers da NVIDIA")
        : Regex.IsMatch(detail, @"\b(AMD|Radeon)\b", RegexOptions.IgnoreCase)
            ? (AmdDriverPage.ProductUrl(detail, CpuName()) is { } page
                ? new DiagnosticShortcut("BAIXAR DRIVER COMPLETO DA AMD", page, "", "Página do seu modelo no site da AMD: baixe o AMD Software: Adrenalin Edition (instalador completo)")
                : new DiagnosticShortcut("ABRIR SITE DA AMD", AmdDriverPage.Generic, "", "Site da AMD: use \"Pesquise ou navegue pelos produtos\" e baixe o instalador completo"))
        : detail.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? new("ABRIR SITE DA INTEL", "https://www.intel.com.br/content/www/br/pt/support/detect.html", "", "Assistente de Driver e Suporte da Intel")
        : new("ABRIR WINDOWS UPDATE", "ms-settings:windowsupdate-optionalupdates", "", "Windows Update › Atualizações opcionais (drivers)");

    /// <summary>Nome do processador (vídeo integrado da AMD não traz o modelo no nome da placa). Trocável nos testes.</summary>
    public static Func<string?> CpuName = () =>
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return k?.GetValue("ProcessorNameString") as string;
        }
        catch { return null; }
    };

    private static readonly Regex UriTarget = new(@"^(ms-settings|windowsdefender|https):[A-Za-z0-9/\-._:?=&%]*$", RegexOptions.CultureInvariant);
    private static readonly Regex SystemFile = new(@"^[a-z0-9]+\.(exe|msc)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Como o botão abre a tela, sem ShellExecute (o app roda como administrador; auditoria I6). ShellExecute leria
    /// a associação de <c>ms-settings:</c> e de <c>.msc</c> em HKCU\Software\Classes, que qualquer programa da conta
    /// troca, e rodaria o que estiver lá como administrador. Endereços (ms-settings:, windowsdefender:, https) vão pelo
    /// <c>explorer.exe</c>, que abre sem administrador; .msc abre no <c>mmc.exe</c> de System32; .exe é o de System32.
    /// </summary>
    public static ProcessStartInfo StartInfo(DiagnosticShortcut s)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system = Environment.SystemDirectory;
        ProcessStartInfo info;
        if (UriTarget.IsMatch(s.File) && s.Arguments.Length == 0)
        {
            if (s.File.StartsWith("https:", StringComparison.Ordinal)) return LinkOpener.StartInfo(s.File);
            info = new ProcessStartInfo(Path.Combine(windows, "explorer.exe"));
            info.ArgumentList.Add(s.File);
        }
        else if (SystemFile.IsMatch(s.File) && s.File.EndsWith(".msc", StringComparison.OrdinalIgnoreCase) && s.Arguments.Length == 0)
        {
            info = new ProcessStartInfo(Path.Combine(system, "mmc.exe"));
            info.ArgumentList.Add(Path.Combine(system, s.File));
        }
        else if (SystemFile.IsMatch(s.File) && s.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            info = new ProcessStartInfo(Path.Combine(system, s.File), s.Arguments);
        }
        else throw new ArgumentException("Atalho não reconhecido: " + s.Command, nameof(s));
        info.UseShellExecute = false;
        info.WorkingDirectory = system;
        return info;
    }

    /// <summary>O passo a passo em linhas: "1) ... 2) ..." vira uma linha por passo; senão, uma linha só.</summary>
    public static IReadOnlyList<string> Steps(string? howTo)
    {
        if (string.IsNullOrWhiteSpace(howTo)) return Array.Empty<string>();
        var parts = Regex.Split(howTo.Trim(), @"\s*(?=\b\d\)\s)")
            .Select(p => Regex.Replace(p, @"^\d\)\s*", "").Trim())
            .Where(p => p.Length > 0).ToList();
        return parts.Count > 0 ? parts : new List<string> { howTo.Trim() };
    }
}
