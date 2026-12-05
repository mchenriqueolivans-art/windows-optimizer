using System.IO;
using System.Text.Json;
using ResetExplode;

/// <summary>VALORANT no Diagnóstico (Fase 1, 5 Dez 2026): só leitura da conta usada por último, trava de FPS e VSync.</summary>
static class ValorantConfigChecks
{
    // Como o arquivo de verdade deste PC (CRLF, sem BOM): conta d0067dcf, 9 grupos em 1 e a textura em 0.
    private const string Game =
        "[/Script/ShooterGame.ShooterGameUserSettings]\r\nbUseVSync=False\r\nbUseDynamicResolution=False\r\nResolutionSizeX=1600\r\n" +
        "FrameRateLimit=0.000000\r\n\r\n[ScalabilityGroups]\r\nsg.ViewDistanceQuality=1\r\nsg.AntiAliasingQuality=1\r\nsg.ShadowQuality=1\r\n" +
        "sg.GlobalIlluminationQuality=1\r\nsg.ReflectionQuality=1\r\nsg.PostProcessQuality=1\r\nsg.TextureQuality=0\r\nsg.EffectsQuality=1\r\n" +
        "sg.FoliageQuality=1\r\nsg.ShadingQuality=1\r\n\r\n[/Script/Engine.GameUserSettings]\r\nbUseDesiredScreenHeight=False\r\n";
    private const string Riot =
        "[Settings]\r\nEAresBoolSettingName::LimitFramerateOnBattery=False\r\nEAresBoolSettingName::LimitFramerateAlways=True\r\n" +
        "EAresFloatSettingName::MaxFramerateAlways=70\r\nEAresStringSettingName::SavedCrosshairProfileData={\"a\":\"b=c\"}\r\n";
    private static readonly MonitorReading Screen144 = new(1920, 1080, 144, 144);

    public static void Run(Action<bool, string> check)
    {
        var t0 = new DateTime(2026, 12, 2, 11, 29, 0, DateTimeKind.Utc);
        var t1 = new DateTime(2026, 12, 5, 15, 46, 0, DateTimeKind.Utc);
        var folders = new[]
        {
            new ValorantAccountFolder("91e10577-4bcb-5049-9f52-2528598e0f51-br", t1), // gravada por último, mas não é a da última sessão
            new ValorantAccountFolder("d0067dcf-6868-53f9-8c0c-c96a16d0c04f-br", t0),
        };
        check(ValorantConfig.PickAccount(folders, "d0067dcf-6868-53f9-8c0c-c96a16d0c04f") == "d0067dcf-6868-53f9-8c0c-c96a16d0c04f-br" &&
              ValorantConfig.PickAccount(folders, null) == "91e10577-4bcb-5049-9f52-2528598e0f51-br" &&
              ValorantConfig.PickAccount(folders, "ffffffff-0000") == "91e10577-4bcb-5049-9f52-2528598e0f51-br" &&
              ValorantConfig.PickAccount(folders, "d0067dcf") == "91e10577-4bcb-5049-9f52-2528598e0f51-br" && ValorantConfig.PickAccount(System.Array.Empty<ValorantAccountFolder>(), "x") is null,
            "VALORANT: the account is the RiotLocalMachine LastKnownUser; without a match, the one written last; none = nothing");
        check(ValorantConfig.PickAccount(folders, "d0067dcf-6868-53f9-8c0c-c96a16d0c04") == "91e10577-4bcb-5049-9f52-2528598e0f51-br",
            "VALORANT: a partial user id does not match a folder (needs the full id, then only the region)");

        var reading = ValorantConfig.Parse(Game, Riot, readOnly: false, accounts: 2);
        check(reading.Scalability.Count == 10 && reading.Scalability["sg.TextureQuality"] == 0 && reading.Scalability["sg.ShadowQuality"] == 1 &&
              reading.VSync == false && reading.FpsCapOn == true && reading.FpsCap == 70,
            "VALORANT: reads the 10 sg.* groups, VSync and the 'always' FPS cap from the two files (CRLF)");
        var bare = ValorantConfig.Parse("[ScalabilityGroups]\nsg.ShadowQuality=abc\nsg.EffectsQuality=9\nsg.TextureQuality=2\nnot.sg=1\n", null, false, 1);
        check(bare.Scalability.Count == 1 && bare.Scalability["sg.TextureQuality"] == 2 && bare.VSync is null && bare.FpsCapOn is null && bare.FpsCap is null,
            "VALORANT: odd values and missing keys stay unknown (never a guessed default)");
        check(ValorantConfig.Section("[A]\r\nx=1\r\n[B]\r\nx=2\r\n; x=3\r\n", "b")["x"] == "2" && ValorantConfig.Section(null, "A").Count == 0,
            "VALORANT: .ini sections are read apart, comments ignored");

        // Trava abaixo da tela: aviso com passo a passo, fora da nota.
        var findings = PcDiagnostics.AnalyzeValorant(reading, Screen144).ToList();
        var cap = findings.SingleOrDefault(f => f.Id == "valorant-fps-cap");
        check(cap is { Severity: DiagnosticSeverity.Warning, Fix: DiagnosticFix.Guide, Scored: false } &&
              cap.Detail.Contains("limitado a 70 FPS") && cap.Detail.Contains("144 Hz") && cap.HowTo!.Contains("para 144"),
            "VALORANT: a 70 FPS cap on a 144 Hz screen is a warning with steps, and it does not lower the score");
        check(!PcDiagnostics.AnalyzeValorant(reading, null).Any(f => f.Id == "valorant-fps-cap") &&
              !PcDiagnostics.AnalyzeValorant(reading with { FpsCap = 144 }, Screen144).Any(f => f.Id == "valorant-fps-cap") &&
              !PcDiagnostics.AnalyzeValorant(reading with { FpsCap = 143 }, Screen144).Any(f => f.Id == "valorant-fps-cap") &&
              !PcDiagnostics.AnalyzeValorant(reading with { FpsCapOn = false }, Screen144).Any(f => f.Id == "valorant-fps-cap") &&
              !PcDiagnostics.AnalyzeValorant(reading with { FpsCap = null }, Screen144).Any(f => f.Id == "valorant-fps-cap"),
            "VALORANT: no cap finding without the screen's Hz, at the screen's rate, with the cap off or without a number");
        check(!findings.Any(f => f.Id == "valorant-vsync") &&
              PcDiagnostics.AnalyzeValorant(reading with { VSync = true }, Screen144).Single(f => f.Id == "valorant-vsync") is { Severity: DiagnosticSeverity.Warning, Scored: false },
            "VALORANT: VSync on is a warning (outside the score); off is nothing");

        var info = findings.Single(f => f.Id == "valorant-graphics-info");
        check(info.Severity == DiagnosticSeverity.Good && !info.Scored &&
              info.Detail == "Grupos de gráfico: 1 em baixo, 9 em médio, 0 em alto ou mais.\nConta usada por último (2 neste PC). O Hermes só lê; nada muda no jogo." &&
              !info.Detail.Contains("mínimo") && PcDiagnostics.IsInfoOnly(info) && !findings.Any(f => f.Id == "valorant-readonly"),
            "VALORANT: graphics are only reported (levels, which account, 2 lines), never called 'above the minimum'");
        var lockedAll = PcDiagnostics.AnalyzeValorant(reading with { ReadOnly = true, Accounts = 1 }, Screen144).ToList();
        check(lockedAll.Single(f => f.Id == "valorant-readonly") is { Severity: DiagnosticSeverity.Warning, Fix: DiagnosticFix.Guide, Scored: false } ro &&
              ro.Detail.Contains("pode deixar") && ro.HowTo!.Contains(@"%LOCALAPPDATA%\VALORANT\Saved\Config") &&
              lockedAll.Single(f => f.Id == "valorant-graphics-info").Detail == "Grupos de gráfico: 1 em baixo, 9 em médio, 0 em alto ou mais.\nO Hermes só lê este arquivo; nada muda no jogo.",
            "VALORANT: a read-only settings file is its own warning (full text, 'you can keep it'); a single account is not mentioned");
        check(!PcDiagnostics.IsInfoOnly(new("monitor-ok", "Monitor", "", DiagnosticSeverity.Good, DiagnosticFix.None)) &&
              !PcDiagnostics.IsInfoOnly(new("x-info", "X", "", DiagnosticSeverity.Warning, DiagnosticFix.Guide)),
            "Diagnosis: only 'em ordem' findings ending in -info are info-only (app icon and INFO in the report)");
        var report = new ReportData
        {
            Findings = new() { new ReportFinding("Gráficos do VALORANT", "níveis", ReportBuilder.Info, null), new ReportFinding("Monitor", "144 Hz", ReportBuilder.Ok, null) },
        };
        var html = ReportBuilder.Html(report);
        var text = ReportBuilder.Text(report);
        check(html.Contains("<span class=\"dot na\"></span>Gráficos do VALORANT") && html.Contains("<span class=\"dot ok\"></span>Monitor") &&
              text.Contains("- Gráficos do VALORANT: níveis") && !text.Contains("Problemas encontrados"),
            "Report: an info-only finding is listed as checked with the grey dot (never the green 'OK'), and is not a problem");
        check(!PcDiagnostics.AnalyzeValorant(null, Screen144).Any() &&
              !PcDiagnostics.AnalyzeValorant(ValorantConfig.Parse("", null, false, 1), Screen144).Any(),
            "VALORANT: not installed or nothing readable = no finding");

        var before = PcDiagnostics.ScoreHealth(true, Array.Empty<DiagnosticFinding>());
        var after = PcDiagnostics.ScoreHealth(true, findings.Concat(PcDiagnostics.AnalyzeValorant(reading with { VSync = true }, Screen144)).ToList());
        check(before == after, "VALORANT: game findings never change the PC score (they are the player's choice)");
        var all = PcDiagnostics.Analyze(new DiagnosticsInput(null, 0, Monitor: Screen144, Valorant: reading));
        check(all.Any(f => f.Id == "valorant-fps-cap") && all.Any(f => f.Id == "valorant-graphics-info"),
            "VALORANT: the full diagnosis includes the game findings with the screen it read");

        // Cache de 24 h: os do VALORANT são trocados pelos lidos agora.
        var cache = new DiagnosticsCache
        {
            Findings = new() { new("valorant-vsync", "VSync ligado no VALORANT", "x", DiagnosticSeverity.Warning, DiagnosticFix.Guide), new("monitor-ok", "Monitor", "y", DiagnosticSeverity.Good, DiagnosticFix.None) },
        };
        var live = cache.WithLive(0, findings);
        check(!live.Any(f => f.Id == "valorant-vsync") && live.Any(f => f.Id == "valorant-fps-cap") && live.Any(f => f.Id == "monitor-ok") &&
              cache.WithStartup(0).Any(f => f.Id == "valorant-vsync") && !cache.WithLive(0, Array.Empty<DiagnosticFinding>()).Any(f => f.Id.StartsWith("valorant-")),
            "VALORANT: with the saved diagnosis, game findings are re-read (an empty read clears the old ones)");

        // Leitura de verdade numa pasta de teste: conta certa e NADA gravado.
        var root = Path.Combine(Path.GetTempPath(), "hermes-valorant-" + Guid.NewGuid().ToString("N"));
        try
        {
            var active = Path.Combine(root, "d0067dcf-6868-53f9-8c0c-c96a16d0c04f-br");
            var other = Path.Combine(root, "91e10577-4bcb-5049-9f52-2528598e0f51-br");
            Directory.CreateDirectory(Path.Combine(active, "WindowsClient"));
            Directory.CreateDirectory(Path.Combine(active, "Windows"));
            Directory.CreateDirectory(Path.Combine(other, "WindowsClient"));
            Directory.CreateDirectory(Path.Combine(root, "WindowsClient"));
            Directory.CreateDirectory(Path.Combine(root, "CrashReportClient"));
            var activeGame = Path.Combine(active, "WindowsClient", "GameUserSettings.ini");
            File.WriteAllText(activeGame, Game.Replace("bUseVSync=False", "bUseVSync=True"));
            File.WriteAllText(Path.Combine(active, "Windows", "RiotUserSettings.ini"), Riot);
            var otherGame = Path.Combine(other, "WindowsClient", "GameUserSettings.ini");
            File.WriteAllText(otherGame, "[ScalabilityGroups]\r\nsg.ShadowQuality=3\r\n");
            File.SetAttributes(otherGame, FileAttributes.ReadOnly);
            File.WriteAllText(Path.Combine(root, "WindowsClient", "GameUserSettings.ini"), "[/Script/ShooterGame.ShooterGameUserSettings]\r\nResolutionSizeX=1920\r\n");
            File.WriteAllText(Path.Combine(root, "WindowsClient", "RiotLocalMachine.ini"), "[UserInfo]\r\nLastKnownUser=d0067dcf-6868-53f9-8c0c-c96a16d0c04f\r\n");
            File.SetLastWriteTimeUtc(activeGame, t0);
            File.SetLastWriteTimeUtc(otherGame, t1);
            var bytes = File.ReadAllBytes(activeGame);

            var read = ValorantConfig.Read(root);
            check(read is { VSync: true, FpsCap: 70, ReadOnly: false, Accounts: 2 } && read.Scalability["sg.ShadowQuality"] == 1,
                "VALORANT: reads the LastKnownUser account (not the one written last, not the machine-level file)");
            check(File.ReadAllBytes(activeGame).SequenceEqual(bytes) && File.GetLastWriteTimeUtc(activeGame) == t0 &&
                  (File.GetAttributes(otherGame) & FileAttributes.ReadOnly) != 0,
                "VALORANT: reading never writes (same bytes, same time, read-only flag untouched)");
            File.WriteAllText(Path.Combine(root, "WindowsClient", "RiotLocalMachine.ini"), "[UserInfo]\r\nLastKnownUser=91e10577-4bcb-5049-9f52-2528598e0f51\r\n");
            var second = ValorantConfig.Read(root);
            check(second is { ReadOnly: true, FpsCap: null } && second.Scalability["sg.ShadowQuality"] == 3,
                "VALORANT: a read-only account file is detected; a missing RiotUserSettings.ini leaves the cap unknown");
            check(ValorantConfig.Read(Path.Combine(root, "nao-existe")) is null, "VALORANT: no config folder = nothing to show");
        }
        finally
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(root, true);
            }
            catch { }
        }

        // Os textos passam inteiros pelo tradutor de verdade (Lang/*.json), linha por linha.
        var lang = FindLangDir();
        check(lang is not null, "VALORANT: Lang folder found");
        if (lang is null) return;
        var texts = PcDiagnostics.AnalyzeValorant(reading with { VSync = true, ReadOnly = true }, Screen144)
            .SelectMany(f => new[] { f.Title, f.Detail, f.HowTo }).Where(s => s is not null).Select(s => s!).ToList();
        foreach (var code in new[] { "en", "es", "hi", "ja", "ko" })
        {
            var raw = File.ReadAllText(Path.Combine(lang, code + ".json"));
            var untranslated = texts.SelectMany(s => s.Split('\n')).Where(line => Loc.TranslateWith(raw, line) == line).ToList();
            check(untranslated.Count == 0, $"VALORANT {code}: every line is translated ({string.Join(" | ", untranslated)})");
            var capText = Loc.TranslateWith(raw, texts.First(s => s.StartsWith("O VALORANT está limitado")));
            check(capText.Contains("70") && capText.Contains("144"), $"VALORANT {code}: the cap sentence keeps 70 and 144 ({capText})");
        }
    }

    private static string? FindLangDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "Lang");
            if (File.Exists(Path.Combine(candidate, "en.json"))) return candidate;
        }
        return null;
    }
}
