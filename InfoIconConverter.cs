using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ResetExplode;

/// <summary>
/// Meu PC (pedido do dono, 11 Dez 2026): cada linha das listas ganha um ícone, escolhido pelo nome do campo.
/// Só decoração: o valor mostrado continua sendo o lido do Windows.
/// </summary>
public sealed class InfoIconConverter : IValueConverter
{
    private static readonly (string[] Words, string Icon)[] Rules =
    {
        (new[] { "temperatura" }, "Ico.Thermometer"),
        (new[] { "bateria", "energia", "plano", "carga" }, "Ico.Battery"),
        (new[] { "wi-fi", "wifi", "rede", "ip", "dns", "adaptador", "mac", "ethernet", "gateway", "sinal" }, "Ico.Wifi"),
        (new[] { "monitor", "tela", "resolução", "hz", "dpi", "escala" }, "Ico.Monitor"),
        (new[] { "gpu", "vídeo", "video", "vram", "driver", "directx" }, "Ico.Gpu"),
        (new[] { "cpu", "processador", "núcleo", "nucleo", "thread", "clock", "cache", "ghz" }, "Ico.Cpu"),
        (new[] { "memória", "memoria", "ram", "pente", "slot", "módulo", "modulo", "ecc", "timings", "xmp", "expo", "canais", "tensão" }, "Ico.Ram"),
        (new[] { "disco", "ssd", "hd", "unidade", "armazen", "partição", "volume", "nvme" }, "Ico.Disk"),
        (new[] { "placa-mãe", "placa mãe", "bios", "uefi", "fabricante", "modelo", "série", "serial", "tpm" }, "Ico.Board"),
        (new[] { "segurança", "antivírus", "antivirus", "secure", "defender", "firewall" }, "Ico.Shield"),
        (new[] { "áudio", "audio", "som", "microfone" }, "Ico.Mic"),
        (new[] { "tempo", "ligado", "data", "instala", "atualiza", "hora" }, "Ico.Clock"),
        (new[] { "arquitetura", "bits" }, "Ico.Layers"),
        (new[] { "windows", "sistema", "versão", "versao", "build", "edição", "edicao", "kernel" }, "Ico.Windows"),
        (new[] { "usuário", "usuario", "conta", "nome", "computador" }, "Ico.User"),
        (new[] { "idioma", "região", "fuso", "local" }, "Ico.Globe"),
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = (value as string ?? "").ToLowerInvariant();
        // Só no começo de palavra: "ip" não acende em "tipo".
        var key = Rules.FirstOrDefault(r => r.Words.Any(w => System.Text.RegularExpressions.Regex.IsMatch(text, @"(^|[^\p{L}])" + System.Text.RegularExpressions.Regex.Escape(w)))).Icon ?? "Ico.Box";
        return Application.Current?.TryFindResource(key);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
