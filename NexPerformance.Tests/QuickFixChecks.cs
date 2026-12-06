using ResetExplode;

/// <summary>
/// Otimização inteligente (3 Dez 2026): correções de um clique do Diagnóstico e ajustes que olham o hardware
/// (Ryzen X3D, notebook na bateria, arquivo de paginação com muita RAM).
/// </summary>
static class QuickFixChecks
{
    public static void Run(Action<bool, string> check)
    {
        // ---- Correções de um clique ----
        check(QuickFixes.Ids.All(QuickFixes.CanFix) && !QuickFixes.CanFix("ram-xmp-off") && !QuickFixes.CanFix("gpu-old-driver") &&
              !QuickFixes.CanFix("ram-single-channel"),
            "CORRIGIR: só o que o app resolve sozinho; hardware, BIOS e drivers continuam 'Como resolver'");
        check(QuickFixes.Ids.All(id => QuickFixes.WhatChanges(id).Length > 20),
            "CORRIGIR: cada correção diz o que muda antes de mudar");
        check(QuickFixes.WithoutFilterKeys(0x7F) == 0x7E && QuickFixes.WithoutHotkey(0x7F) == 0x7B && QuickFixes.WithoutHotkey(0x2) == 0x2,
            "CORRIGIR: teclado mexe só no bit pedido (o resto das opções de acessibilidade fica)");
        check(QuickFixes.IsPowerSaver("a1841308-3541-4fab-bc81-f71556f20b4a") && QuickFixes.IsPowerSaver("{A1841308-3541-4FAB-BC81-F71556F20B4A}") &&
              !QuickFixes.IsPowerSaver(QuickFixes.BalancedScheme) && !QuickFixes.IsPowerSaver(null),
            "CORRIGIR: reconhece o plano Economia de energia (com ou sem chaves, maiúsculas)");
        var first = new QuickFixBackup { Id = QuickFixes.MonitorHz, Original = "60" };
        var again = new QuickFixBackup { Id = QuickFixes.MonitorHz, Original = "144" };
        var kept = QuickFixes.Remember(QuickFixes.Remember(new List<QuickFixBackup>(), first), again);
        check(kept.Count == 1 && kept[0].Original == "60",
            "CORRIGIR: corrigir duas vezes guarda o valor ORIGINAL (o desfazer volta a 60 Hz, não a 144)");

        // ---- Achados que viraram CORRIGIR ----
        var input = PcDiagnostics.AnalyzeInput(new InputReading(true, true, true, false)).ToList();
        var monitor = PcDiagnostics.AnalyzeMonitor(new MonitorReading(1920, 1080, 60, 144)).Single();
        check(input.Where(f => f.Severity != DiagnosticSeverity.Good).All(f => f.Fix == DiagnosticFix.AutoFix && QuickFixes.CanFix(f.Id)) &&
              monitor.Fix == DiagnosticFix.AutoFix && QuickFixes.CanFix(monitor.Id),
            "Diagnóstico: mouse, teclado e Hz do monitor agora têm CORRIGIR");
        var score = PcDiagnostics.ScoreHealth(true, new[] { monitor });
        check(score.Potential == 100 && score.Now < 100,
            "Nota: o Hz do monitor entra no que o app recupera sozinho (honesto: ele corrige de fato)");

        // ---- Achados novos ----
        var capture = PcDiagnostics.AnalyzeGameCapture(true).Single();
        check(capture.Id == QuickFixes.GameCapture && capture.Severity == DiagnosticSeverity.Warning && capture.Fix == DiagnosticFix.AutoFix &&
              PcDiagnostics.AnalyzeGameCapture(false).Single().Severity == DiagnosticSeverity.Good && !PcDiagnostics.AnalyzeGameCapture(null).Any(),
            "Diagnóstico: gravação em segundo plano ligada vira atenção com CORRIGIR; desligada aparece como conferida; não lida não inventa");
        check(PcDiagnostics.AnalyzePowerPlan(QuickFixes.PowerSaverScheme).Single().Id == QuickFixes.PowerSaver &&
              !PcDiagnostics.AnalyzePowerPlan(QuickFixes.BalancedScheme).Any() && !PcDiagnostics.AnalyzePowerPlan(null).Any(),
            "Diagnóstico: plano Economia de energia vira atenção; outro plano não gera ruído");
        var all = PcDiagnostics.Analyze(new DiagnosticsInput(null, 0, BackgroundCapture: true, PowerScheme: QuickFixes.PowerSaverScheme));
        check(all.Any(f => f.Id == QuickFixes.GameCapture) && all.Any(f => f.Id == QuickFixes.PowerSaver),
            "Diagnóstico: os achados novos entram na análise completa");

        // ---- Sob medida ----
        var desktop = TweakTestData.Desktop();
        check(desktop with { CpuName = "AMD Ryzen 9 7950X3D 16-Core Processor" } is { ParksCoresForCache: true } &&
              desktop with { CpuName = "AMD Ryzen 9 9900X3D 12-Core Processor" } is { ParksCoresForCache: true } &&
              desktop with { CpuName = "AMD Ryzen 7 7800X3D 8-Core Processor" } is { ParksCoresForCache: false } &&
              desktop with { CpuName = "AMD Ryzen 7 5800X3D 8-Core Processor" } is { ParksCoresForCache: false } &&
              desktop with { CpuName = "Intel(R) Core(TM) i5-1235U" } is { ParksCoresForCache: false } &&
              desktop with { CpuName = null } is { ParksCoresForCache: false },
            "Sob medida: só Ryzen X3D de dois CCDs (7900/7950/9900/9950X3D) é reconhecido");
        string? ParkingSkip(MachineProfile p) =>
            TweakCatalog.All(p).SelectMany(step => step.Items).Single(item => item.Id == "core-parking").Precondition(p);
        check(ParkingSkip(desktop with { CpuName = "AMD Ryzen 9 7950X3D 16-Core Processor" }) is { } reason && reason.Contains("X3D") &&
              ParkingSkip(desktop with { CpuName = "AMD Ryzen 7 7800X3D 8-Core Processor" }) is null &&
              ParkingSkip(desktop) is null,
            "Sob medida: no 7950X3D 'núcleos sempre acordados' fica como está (o driver da AMD escolhe o CCD com cache)");
        check(TimerTuningPlan.ShouldHold(wanted: true, onBattery: false) && !TimerTuningPlan.ShouldHold(wanted: true, onBattery: true) &&
              !TimerTuningPlan.ShouldHold(wanted: false, onBattery: false),
            "Sob medida: notebook na bateria solta o timer fino e segura de novo na tomada");
        check(!TweakCatalog.All(desktop).SelectMany(step => step.Items).Any(item => item.Title.Contains("shader", StringComparison.OrdinalIgnoreCase)),
            "Honestidade: nenhum item promete limpar caches de shader (só a Temp é limpa, de propósito)");
    }
}
