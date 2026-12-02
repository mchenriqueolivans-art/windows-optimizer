using System.Linq;
using ResetExplode;

/// <summary>Testes do motor de diagnóstico (PcDiagnostics): detecções puras de RAM e inicialização.</summary>
static class DiagnosticsChecks
{
    private static MemoryModuleReading Mod(int running, int rated, int part, string? channel) =>
        new(8L * 1024 * 1024 * 1024, running, rated, part, channel);

    public static void Run(Action<bool, string> check)
    {
        check(PcDiagnostics.SpeedFromPartNumber("CMK32GX5M2B6000C30") == 6000
              && PcDiagnostics.SpeedFromPartNumber("F5-6000J3038F16GX2") == 6000
              && PcDiagnostics.SpeedFromPartNumber("sem velocidade aqui") == 0 && PcDiagnostics.SpeedFromPartNumber(null) == 0,
            "Diagnóstico: a velocidade do kit sai do part number (6000), ou 0 quando não há");
        check(PcDiagnostics.ChannelFromLocator("DIMM_A2") == "A" && PcDiagnostics.ChannelFromLocator("ChannelB") == "B"
              && PcDiagnostics.ChannelFromLocator("") == null && PcDiagnostics.ChannelFromLocator(null) == null,
            "Diagnóstico: o canal sai do nome do slot (DIMM_A2 → A), ou null");

        var oneStick = PcDiagnostics.AnalyzeMemory(new[] { Mod(2400, 3200, 3200, "A") }).ToList();
        check(oneStick.Any(f => f.Id == "ram-single-channel" && f.Severity == DiagnosticSeverity.Critical && f.Fix == DiagnosticFix.Guide),
            "Diagnóstico: um pente só vira achado crítico de single-channel (com passo a passo)");

        var sameChannel = PcDiagnostics.AnalyzeMemory(new[] { Mod(6000, 6000, 6000, "A"), Mod(6000, 6000, 6000, "A") }).ToList();
        var dualChannel = PcDiagnostics.AnalyzeMemory(new[] { Mod(6000, 6000, 6000, "A"), Mod(6000, 6000, 6000, "B") }).ToList();
        check(sameChannel.Any(f => f.Id == "ram-single-channel") && !dualChannel.Any(f => f.Id == "ram-single-channel"),
            "Diagnóstico: dois pentes no mesmo canal acusam single-channel; em canais diferentes, não");

        var xmpOff = PcDiagnostics.AnalyzeMemory(new[] { Mod(2133, 2133, 3200, "A"), Mod(2133, 2133, 3200, "B") }).ToList();
        var xmpOn = PcDiagnostics.AnalyzeMemory(new[] { Mod(3200, 3200, 3200, "A"), Mod(3200, 3200, 3200, "B") }).ToList();
        check(xmpOff.Any(f => f.Id == "ram-xmp-off" && f.Severity == DiagnosticSeverity.Warning) && !xmpOn.Any(f => f.Id == "ram-xmp-off"),
            "Diagnóstico: RAM abaixo da velocidade do part number acusa XMP/EXPO desligado; na velocidade certa, não");

        check(PcDiagnostics.AnalyzeStartup(12).Any(f => f.Id == "startup-heavy" && f.Fix == DiagnosticFix.AutoFix)
              && !PcDiagnostics.AnalyzeStartup(3).Any(),
            "Diagnóstico: muitos programas no boot viram achado auto-corrigível; poucos, nada");

        check(PcDiagnostics.AnalyzeMemory(null).Any() == false && PcDiagnostics.AnalyzeMemory(System.Array.Empty<MemoryModuleReading>()).Any() == false,
            "Diagnóstico: sem leitura de memória, nenhum achado (sem falso alarme)");
    }
}
