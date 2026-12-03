namespace ResetExplode;

/// <summary>
/// Correções de um clique do Diagnóstico (pedido do dono, 3 Dez 2026: "focar nos botões e melhorar de fato o PC").
/// Só entram aqui achados que o app resolve sozinho, sem administrador, com o valor de antes guardado para desfazer:
/// Hz do monitor, aceleração do mouse, Teclas de Filtragem, atalhos de acessibilidade, gravação em segundo plano da
/// Barra de Jogo e plano "Economia de energia". Hardware/BIOS (XMP, dual-channel, drivers) continua "Como resolver".
/// Esta parte é pura (testável); as chamadas ao Windows ficam em <see cref="QuickFixRunner"/>.
/// </summary>
public static class QuickFixes
{
    public const string MonitorHz = "monitor-low-hz";
    public const string MouseAcceleration = "mouse-acceleration";
    public const string FilterKeys = "keyboard-filter-keys";
    public const string AccessibilityHotkeys = "keyboard-accessibility-hotkeys";
    public const string GameCapture = "game-capture-background";
    public const string PowerSaver = "power-saver-plan";

    public static readonly IReadOnlyList<string> Ids = new[] { MonitorHz, MouseAcceleration, FilterKeys, AccessibilityHotkeys, GameCapture, PowerSaver };

    /// <summary>O app corrige este achado sozinho (botão CORRIGIR em vez de COMO RESOLVER).</summary>
    public static bool CanFix(string id) => Ids.Contains(id, StringComparer.Ordinal);

    // Bits das estruturas do Windows (FILTERKEYS e STICKYKEYS).
    public const int FilterKeysOn = 0x1;   // FKF_FILTERKEYSON
    public const int HotkeyActive = 0x4;   // FKF_HOTKEYACTIVE / SKF_HOTKEYACTIVE

    public static int WithoutFilterKeys(int flags) => flags & ~FilterKeysOn;
    public static int WithoutHotkey(int flags) => flags & ~HotkeyActive;

    /// <summary>Planos de energia de fábrica do Windows.</summary>
    public const string PowerSaverScheme = "a1841308-3541-4fab-bc81-f71556f20b4a";
    public const string BalancedScheme = "381b4222-f694-41f0-9685-ff5bb260df2e";

    public static bool IsPowerSaver(string? scheme) =>
        string.Equals(scheme?.Trim('{', '}', ' '), PowerSaverScheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>O que o botão muda, dito antes de mudar (texto do diálogo de confirmação).</summary>
    public static string WhatChanges(string id) => id switch
    {
        MonitorHz => "O monitor passa para a maior taxa que ele aceita nesta resolução. A tela pode piscar uma vez.",
        MouseAcceleration => "Desliga \"Aprimorar precisão do ponteiro\": o mesmo movimento do mouse anda sempre a mesma distância.",
        FilterKeys => "Desliga as Teclas de Filtragem: o teclado volta a aceitar toques rápidos e repetidos.",
        AccessibilityHotkeys => "Desliga os atalhos que abrem janelas no meio do jogo (Shift 5 vezes e segurar o Shift direito). As funções continuam disponíveis nas Configurações.",
        GameCapture => "Desliga a gravação em segundo plano da Barra de Jogo. Gravar e capturar na hora (Win + Alt + R) continuam funcionando.",
        PowerSaver => "Troca o plano \"Economia de energia\" pelo \"Equilibrado\", o padrão do Windows.",
        _ => "",
    };

    /// <summary>Guarda o original: corrigir de novo o mesmo achado não troca o valor de antes pelo já corrigido.</summary>
    public static List<QuickFixBackup> Remember(IEnumerable<QuickFixBackup> current, QuickFixBackup backup)
    {
        var list = current.ToList();
        if (!list.Any(b => b.Id == backup.Id)) list.Add(backup);
        return list;
    }
}

/// <summary>O valor de antes de uma correção do Diagnóstico (texto simples, só deste usuário).</summary>
public sealed class QuickFixBackup
{
    public string Id { get; set; } = "";
    public string Original { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>Resultado de uma correção: o que aconteceu de verdade, conferido depois de aplicar.</summary>
public sealed record QuickFixResult(bool Ok, string Text, QuickFixBackup? Backup = null);
