using ResetExplode;

/// <summary>Bandeja: o app roda em segundo plano — fechar recolhe para a área de notificação; só "Sair" encerra.</summary>
static class TrayChecks
{
    public static void Run(Action<bool, string> check)
    {
        check(TrayBehavior.OnWindowClose(exitRequested: false) == TrayBehavior.CloseKind.HideToTray,
            "Bandeja: fechar no X (sem pedir Sair) recolhe para a bandeja, não encerra");
        check(TrayBehavior.OnWindowClose(exitRequested: true) == TrayBehavior.CloseKind.Exit,
            "Bandeja: só 'Sair' pelo menu da bandeja encerra o app de verdade");
        check(TrayBehavior.ShouldShowFirstHideHint(alreadyHinted: false)
              && !TrayBehavior.ShouldShowFirstHideHint(alreadyHinted: true),
            "Bandeja: o balão 'continua rodando' aparece só na primeira vez que recolhe");
        // Encerrar de verdade continua respeitando uma etapa em andamento (mesma regra do fechar antigo).
        check(CloseGuard.ShouldBlock(stepRunning: true) && !CloseGuard.ShouldBlock(stepRunning: false),
            "Bandeja: 'Sair' no meio de uma etapa é segurado, igual ao fechar");
    }
}
