using System.Globalization;
using System.IO;

namespace ResetExplode;

/// <summary>
/// O que o Diagnóstico leu do Fortnite. Nulo em cada campo = não estava no arquivo.
/// </summary>
/// <param name="FpsCap">"Limite de taxa de quadros" (FrameRateLimit; 0 = sem limite).</param>
/// <param name="VSync">Sincronização vertical.</param>
/// <param name="Rhi">Modo de renderização gravado (dx11, dx12...).</param>
/// <param name="PerformanceMode">Modo de renderização "Desempenho" (PreferredFeatureLevel=es31).</param>
/// <param name="ReadOnly">GameUserSettings.ini marcado como somente leitura (o jogo não salva o que muda no menu).</param>
public sealed record FortniteReading(double? FpsCap, bool? VSync, string? Rhi, bool PerformanceMode, bool ReadOnly);

/// <summary>
/// Configuração do Fortnite (dono, 14 Dez 2026), SÓ LEITURA, como a do VALORANT: o HIDRA lê o GameUserSettings.ini e
/// mostra o que segura o FPS (trava abaixo da tela, VSync, modo de renderização pesado em vídeo integrado). Nunca grava
/// na pasta do jogo (Easy Anti-Cheat); quem muda é o jogador, no menu do jogo. A parte de texto é pura e testada.
/// </summary>
public static class FortniteConfig
{
    public const string SettingsSection = "/Script/FortniteGame.FortGameUserSettings";
    public const string RhiSection = "D3DRHIPreference";
    private const long MaxFileBytes = 1024 * 1024;

    /// <summary>%LOCALAPPDATA%\FortniteGame\Saved\Config\WindowsClient\GameUserSettings.ini.</summary>
    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FortniteGame", "Saved", "Config", "WindowsClient", "GameUserSettings.ini");

    /// <summary>Monta a leitura a partir do texto do arquivo. Puro.</summary>
    public static FortniteReading Parse(string text, bool readOnly)
    {
        var settings = ValorantConfig.Section(text, SettingsSection);
        var rhi = ValorantConfig.Section(text, RhiSection);
        double? cap = settings.TryGetValue("FrameRateLimit", out var v) &&
                      double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && n >= 0 ? n : null;
        bool? vsync = settings.TryGetValue("bUseVSync", out var s) && bool.TryParse(s, out var b) ? b : null;
        var level = rhi.GetValueOrDefault("PreferredFeatureLevel");
        var api = rhi.GetValueOrDefault("PreferredRHI");
        return new FortniteReading(cap, vsync, string.IsNullOrWhiteSpace(api) ? null : api.Trim().ToLowerInvariant(),
            string.Equals(level?.Trim(), "es31", StringComparison.OrdinalIgnoreCase), readOnly);
    }

    /// <summary>Lê a configuração. Nulo quando o Fortnite não tem configuração neste PC ou não deu para ler.</summary>
    public static FortniteReading? Read(string? file = null)
    {
        try
        {
            file ??= DefaultFile;
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaxFileBytes) return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return Parse(reader.ReadToEnd(), (info.Attributes & FileAttributes.ReadOnly) != 0);
        }
        catch { return null; }
    }
}
