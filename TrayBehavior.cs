namespace ResetExplode;

/// <summary>
/// Decisões puras do ícone de bandeja (sem janela nem Win32), para teste. O app passa a rodar em segundo plano:
/// fechar no X recolhe para a área de notificação em vez de sair; só "Sair" no menu da bandeja encerra de verdade.
/// </summary>
public static class TrayBehavior
{
    /// <summary>O que o gesto de fechar a janela faz.</summary>
    public enum CloseKind
    {
        /// <summary>Recolhe para a bandeja e continua rodando.</summary>
        HideToTray,
        /// <summary>Encerra o app de verdade.</summary>
        Exit,
    }

    /// <summary>
    /// Fechar (X, Alt+F4) só encerra quando a pessoa pediu "Sair" pelo menu da bandeja; qualquer outro fechar
    /// recolhe para a área de notificação, com o app vivo em segundo plano.
    /// </summary>
    public static CloseKind OnWindowClose(bool exitRequested) =>
        exitRequested ? CloseKind.Exit : CloseKind.HideToTray;

    /// <summary>O balão "continua rodando aqui" aparece uma vez por sessão, na primeira vez que recolhe.</summary>
    public static bool ShouldShowFirstHideHint(bool alreadyHinted) => !alreadyHinted;

    // Textos do ícone e do menu, num só lugar.
    public const string Tooltip = "Hermes Optimizer";
    public const string OpenLabel = "Abrir Hermes Optimizer";
    public const string ExitLabel = "Sair";
    public const string HintTitle = "Hermes está dando uma atenção especial ao seu PC";
    public const string HintBody = "Fique tranquilo, estamos te protegendo. Clique no ícone da bandeja para abrir de novo.";
}
