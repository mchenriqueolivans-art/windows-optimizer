using HIDRA;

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

        // Modo leve: minimizado ou na bandeja e parado, o Hermes não pesa; com etapa rodando, segue em velocidade normal.
        check(BackgroundModeRules.ShouldBeLight(hidden: true, minimized: false, busy: false) &&
              BackgroundModeRules.ShouldBeLight(hidden: false, minimized: true, busy: false) &&
              !BackgroundModeRules.ShouldBeLight(hidden: false, minimized: false, busy: false),
            "Modo leve: liga minimizado ou na bandeja, desliga com a janela à vista");
        check(!BackgroundModeRules.ShouldBeLight(hidden: true, minimized: false, busy: true) &&
              !BackgroundModeRules.ShouldBeLight(hidden: false, minimized: true, busy: true),
            "Modo leve: uma etapa ou manutenção rodando nunca é desacelerada");
        check(RenderPolicy.UseSoftware(1366, 768) && RenderPolicy.UseSoftware(1920, 1080) && RenderPolicy.UseSoftware(2560, 1440) &&
              !RenderPolicy.UseSoftware(3440, 1440) && !RenderPolicy.UseSoftware(3840, 2160) && !RenderPolicy.UseSoftware(0, 0),
            "The window is drawn without the video card up to 2560x1440; larger screens keep using it");
        var publishProfile = Fix2Checks.Source(Path.Combine("Properties", "PublishProfiles", "BlackHole.pubxml"));
        check(publishProfile.Contains("<EnableCompressionInSingleFile>false</EnableCompressionInSingleFile>"),
            "The published exe is not unpacked into memory on every start");
        check(BackgroundModeRules.ShouldAnimate(hidden: false, minimized: false) &&
              !BackgroundModeRules.ShouldAnimate(hidden: true, minimized: false) &&
              !BackgroundModeRules.ShouldAnimate(hidden: false, minimized: true),
            "Modo leve: animações só com a janela à vista");
        check(BackgroundModeRules.TrimDelay >= TimeSpan.FromSeconds(1),
            "Modo leve: espera antes de devolver memória (minimizar e voltar logo não custa nada)");

        var xaml = Fix2Checks.Source("MainWindow.xaml");
        check(!xaml.Contains("RepeatBehavior=\"Forever\"", StringComparison.Ordinal),
            "Modo leve: nenhuma animação eterna no XAML (elas rodavam até com a janela escondida)");
        var qos = Fix2Checks.Source("ProcessQos.cs");
        check(!qos.Contains("OpenProcess(", StringComparison.Ordinal) && !qos.Contains("GetProcesses", StringComparison.Ordinal) &&
              qos.Contains("GetCurrentProcess()", StringComparison.Ordinal),
            "Modo leve: só mexe no próprio processo do Hermes, nunca em outro programa");
    }
}
