using ResetExplode;

/// <summary>
/// Inicialização no Modo de Jogo (dono, 5 Dez 2026): o classificador só desliga o que conhece, o anti-cheat nunca cai em
/// "launcher", e as tarefas agendadas de outros programas entram no Desfazer sem abrir as do Windows nem as do Hermes.
/// </summary>
public static class StartupAdvisorChecks
{
    private const string QuarantineRoot = @"C:\Users\Teste\AppData\Roaming\NexPerformance\quarantine\clean";

    public static void Run(Action<bool, string> check)
    {
        StartupAdvice A(string name, string? exe = null, bool missing = false) => StartupAdvisor.Classify(name, exe, missing).Advice;

        check(A("Riot Vanguard", @"C:\Program Files\Riot Vanguard\vgtray.exe") == StartupAdvice.Keep
              && A("Riot Client", @"C:\Riot Games\Riot Client\RiotClientServices.exe") == StartupAdvice.Suggest,
            "Startup: Vanguard (anti-cheat) is needed; the Riot Client launcher can be turned off");
        check(A("FACEIT") == StartupAdvice.Keep && A("RtkAudUService", @"C:\Windows\System32\RtkAudUService64.exe") == StartupAdvice.Keep
              && A("SecurityHealth") == StartupAdvice.Keep && A("Logitech G HUB", @"C:\Program Files\LGHUB\lghub.exe") == StartupAdvice.Keep,
            "Startup: anti-cheat, sound, security and mouse software are always kept");
        check(A("Hermes Optimizer") == StartupAdvice.Keep && A("HIDRA Optimizer") == StartupAdvice.Keep, "Startup: the app never turns itself off (old and new name)");
        check(A("Claude", @"C:\Users\x\AppData\Local\AnthropicClaude\claude.exe") == StartupAdvice.Suggest
              && A("Discord") == StartupAdvice.Suggest && A("Steam") == StartupAdvice.Suggest
              && A(@"\NoPing\NoPing") == StartupAdvice.Suggest && A("Docker Desktop") == StartupAdvice.Suggest,
            "Startup: AI, chat, launchers, ping tools and VMs can be turned off");
        check(A("Meu Programa", @"C:\Tools\meuprograma.exe") == StartupAdvice.Decide
              && A("Meu Programa", @"C:\Tools\meuprograma.exe", missing: true) == StartupAdvice.Suggest,
            "Startup: an unknown program is the person's call; a missing file can be turned off");
        check(A("Jobs", @"C:\Tools\jobs.exe") == StartupAdvice.Decide && A("obs") == StartupAdvice.Suggest,
            "Startup: short keys only match the whole name ('obs' does not hit 'jobs')");
        // App do mouse (dono, 14 Dez 2026): nunca é desligado nem fechado (o DPI voltaria ao de fábrica).
        check(A("ATK Hub", @"C:\Program Files\ATK\ATK Hub.exe") == StartupAdvice.Keep && A("Attack Shark Driver") == StartupAdvice.Keep
              && A("VXE Hub") == StartupAdvice.Keep && A("Redragon") == StartupAdvice.Keep
              && GameModeCatalog.ProtectedGroupOf(GameModeCatalog.Normalize("ATK Hub.exe"), @"C:\Program Files\ATK\ATK Hub.exe")?.Id == "entrada"
              && GameModeCatalog.ProtectedGroupOf(GameModeCatalog.Normalize("lghub.exe"), null)?.Id == "entrada",
            "Mouse software (ATK/Attack Shark, VXE, Redragon, G HUB) stays at startup and is never closed by Game Mode");
        // Fortnite (dono, 14 Dez 2026): só leitura; trava, VSync e modo Desempenho em vídeo integrado.
        const string fnIni = "[/Script/FortniteGame.FortGameUserSettings]\r\nbUseVSync=True\r\nFrameRateLimit=60.000000\r\n[D3DRHIPreference]\r\nPreferredRHI=dx12\r\n";
        var fn = FortniteConfig.Parse(fnIni, readOnly: false);
        var fnFindings = PcDiagnostics.AnalyzeFortnite(fn, new MonitorReading(1920, 1080, 144, 144), integratedOnly: true).Select(f => f.Id).ToList();
        var fnPerf = FortniteConfig.Parse("[/Script/FortniteGame.FortGameUserSettings]\nFrameRateLimit=0.000000\n[D3DRHIPreference]\nPreferredRHI=dx11\nPreferredFeatureLevel=es31\n", readOnly: false);
        var fnPerfIds = PcDiagnostics.AnalyzeFortnite(fnPerf, new MonitorReading(1920, 1080, 144, 144), integratedOnly: true).Select(f => f.Id).ToList();
        check(fn.FpsCap == 60 && fn.VSync == true && fn.Rhi == "dx12" && !fn.PerformanceMode
              && fnFindings.Contains("fortnite-fps-cap") && fnFindings.Contains("fortnite-vsync") && fnFindings.Contains("fortnite-render-mode")
              && fnPerf.PerformanceMode && fnPerfIds.SequenceEqual(new[] { "fortnite-graphics-info" })
              && !PcDiagnostics.AnalyzeFortnite(fn, new MonitorReading(1920, 1080, 144, 144), integratedOnly: false).Any(f => f.Id == "fortnite-render-mode")
              && !PcDiagnostics.AnalyzeFortnite(null, null, true).Any(),
            "Fortnite: reads FPS cap, VSync and rendering mode; Performance mode advice only on integrated-graphics PCs; unlimited cap is fine");
        // Etapa 2 mexe no Saved (dono, 14 Dez 2026): sg.* acima de 1 vira 1, 0 fica, ResolutionQuality nunca; VSync desliga.
        const string valIni = "\uFEFF[ScalabilityGroups]\r\nsg.ResolutionQuality=100.000000\r\nsg.ShadowQuality=3\r\nsg.TextureQuality=0\r\nsg.EffectsQuality=2\r\n\r\n[/Script/ShooterGame.ShooterGameUserSettings]\r\nbUseVSync=True\r\nResolutionSizeX=1920\r\nsg.ShadowQuality=3\r\n";
        var valOut = GameConfigTweaks.Edit(GameConfigTweaks.Valorant, valIni, out var valG, out var valV);
        const string fnIni2 = "[/Script/FortniteGame.FortGameUserSettings]\nbUseVSync=True\nFrameRateLimit=60.000000\n[ScalabilityGroups]\nsg.ViewDistanceQuality=3\nsg.ResolutionQuality=100.000000\nsg.ShadowQuality=1\n";
        var fnOut = GameConfigTweaks.Edit(GameConfigTweaks.Fortnite, fnIni2, out var fnG, out var fnV);
        var again = GameConfigTweaks.Edit(GameConfigTweaks.Fortnite, fnOut, out var g2, out var v2);
        check(valG == 2 && valV && valOut.Contains("sg.ShadowQuality=1\r\nsg.TextureQuality=0\r\nsg.EffectsQuality=1\r\n")
              && valOut.Contains("sg.ResolutionQuality=100.000000\r\n") && valOut.Contains("bUseVSync=False\r\nResolutionSizeX=1920\r\nsg.ShadowQuality=3\r\n")
              && valOut.StartsWith("\uFEFF[ScalabilityGroups]\r\n") && valOut.Length == valIni.Length + 1
              && fnG == 1 && fnV && fnOut.Contains("FrameRateLimit=60.000000\n") && fnOut.Contains("sg.ViewDistanceQuality=1\n") && fnOut.Contains("sg.ResolutionQuality=100.000000\n")
              && again == fnOut && g2 == 0 && !v2,
            "Game config: graphics above 1 drop to 1, 0 stays, resolution scale and other sections untouched, VSync off, line endings kept, second run changes nothing");
        const string bdir = @"C:\Users\x\AppData\Roaming\NexPerformance\jogos-backup";
        const string vfile = @"C:\Users\x\AppData\Local\VALORANT\Saved\Config\a-br\WindowsClient\GameUserSettings.ini";
        check(GameConfigTweaks.BackupIsSafe(new("VALORANT", vfile, bdir + @"\VALORANT-20261214010203.ini", default), vfile, bdir)
              && !GameConfigTweaks.BackupIsSafe(new("VALORANT", @"C:\Windows\System32\drivers\etc\hosts", bdir + @"\VALORANT-20261214010203.ini", default), vfile, bdir)
              && !GameConfigTweaks.BackupIsSafe(new("VALORANT", vfile, @"C:\Windows\System32\config\SAM", default), vfile, bdir)
              && !GameConfigTweaks.BackupIsSafe(new("VALORANT", vfile, bdir + @"\..\x\VALORANT-20261214010203.ini", default), vfile, bdir)
              && !GameConfigTweaks.BackupIsSafe(new("Fortnite", vfile, bdir + @"\VALORANT-20261214010203.ini", default), vfile, bdir)
              && !GameConfigTweaks.BackupIsSafe(new("Outro", vfile, bdir + @"\Outro-20261214010203.ini", default), vfile, bdir),
            "Game config undo: only a backup in the backup folder, named for its game, restoring onto the recomputed game file");
        // Launcher obrigatório (dono, 14 Dez 2026).
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        const string launcher = @"C:\Users\x\AppData\Local\Programs\BLACK HOLE\BlackHole.exe";
        string T(DateTime at, int pid = 42) => $"{at.Ticks}|{pid}|0123456789ABCDEF0123";
        Func<int, string?> alive = pid => pid == 42 ? launcher : pid == 7 ? @"C:\evil\BlackHole.exe" : null;
        check(LauncherPass.Valid(T(now.AddSeconds(-5)), now, launcher, alive)
              && !LauncherPass.Valid(T(now.AddSeconds(-90)), now, launcher, alive)
              && !LauncherPass.Valid(T(now.AddSeconds(-5), 99), now, launcher, alive)
              && !LauncherPass.Valid(T(now.AddSeconds(-5), 7), now, launcher, alive)
              && !LauncherPass.Valid(T(now.AddSeconds(-5)), now, @"C:\x\Outro.exe", alive)
              && !LauncherPass.Valid(null, now, launcher, alive) && !LauncherPass.Valid("lixo", now, launcher, alive)
              && LauncherPass.Exempt(new[] { "--tray" }) && LauncherPass.Exempt(new[] { "--atualizado" }) && !LauncherPass.Exempt(new[] { "--qualquer" }),
            "Launcher pass: only a fresh pass from the live registered launcher opens HIDRA; logon tray start and post-update reopen are exempt");
        // AMD Software (dono, 14 Dez 2026): a janela/bandeja pode fechar no Modo de Jogo; os serviços do driver não.
        const string rs = @"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe";
        check(GameModeCatalog.ProtectedGroupOf("radeonsoftware", rs) is null
              && GameModeCatalog.ClosableGroupOf("radeonsoftware", rs, lowMemory: false)?.Id == "amd-software"
              && GameModeCatalog.ProtectedGroupOf("amdrsserv", @"C:\Program Files\AMD\CNext\CNext\amdrsserv.exe")?.Id == "video"
              && GameModeCatalog.ProtectedGroupOf("atieclxx", @"C:\Windows\System32\DriverStore\x\atieclxx.exe")?.Id == "video",
            "Game Mode closes the AMD Software window/tray, never the AMD driver services");
        check(StartupAdvisor.Classify("Discord", null).Tag == "PODE DESLIGAR" && StartupAdvisor.Classify("FACEIT", null).Tag == "PRECISA"
              && StartupAdvisor.Classify("x", null).Tag == "VOCÊ DECIDE",
            "Startup: tags read PRECISA / PODE DESLIGAR / VOCÊ DECIDE");

        var procs = new[]
        {
            new ProcessSnapshot(1, "Discord", @"C:\Apps\Discord\Discord.exe", 0, true, 1, 300L << 20),
            new ProcessSnapshot(2, "Discord", @"C:\Apps\Discord\Discord.exe", 1, false, 1, 100L << 20),
            new ProcessSnapshot(3, "game", @"C:\Games\game.exe", 0, true, 1, 2000L << 20),
        };
        check(StartupAdvisor.MemoryNow(new[] { @"C:\Apps\Discord\Discord.exe", null }, procs) == 400L << 20
              && StartupAdvisor.MemoryNow(Array.Empty<string?>(), procs) == 0,
            "Startup: memory now sums only the processes of the startup programs");

        check(StartupTaskRules.IsAllowed(@"\NoPing\NoPing") && StartupTaskRules.IsAllowed(@"\P3ninha")
              && !StartupTaskRules.IsAllowed(@"\Microsoft\Windows\Defender\Scan") && !StartupTaskRules.IsAllowed(@"\BlackHole\HermesLogon")
              && !StartupTaskRules.IsAllowed(@"\a\..\Microsoft\x") && !StartupTaskRules.IsAllowed("\\x\" /DELETE")
              && !StartupTaskRules.IsAllowed("NoPing") && !StartupTaskRules.IsAllowed(@"\NoPing\") && !StartupTaskRules.IsAllowed(null),
            "Startup tasks: third-party tasks only; never Windows, Hermes, '..', quotes or relative paths");

        var allow = RestoreAllowList.ForApp(QuarantineRoot);
        var third = ScheduledTaskAccessor.TargetFor(@"\NoPing\NoPing");
        var windows = ScheduledTaskAccessor.TargetFor(@"\Microsoft\Windows\Defender\Scan");
        check(allow.Reject(third, ChangeValue.Of("Enabled")) is null && allow.Reject(windows, ChangeValue.Of("Enabled")) is not null
              && allow.Reject(third, ChangeValue.Of("Deleted")) is not null,
            "Startup tasks: Undo may re-enable a third-party task, never a Windows task, and only to a task state");

        var tools = new FakeTools();
        tools.Tasks[@"\NoPing\NoPing"] = true;
        var tasks = new ScheduledTaskAccessor(tools.Run, @"C:\Windows\System32", task => tools.Tasks.ContainsKey(task));
        tasks.Write(third, ChangeValue.Of("Disabled"));
        var refused = false;
        try { tasks.Write(windows, ChangeValue.Of("Disabled")); } catch (InvalidOperationException) { refused = true; }
        check(!tools.Tasks[@"\NoPing\NoPing"] && tasks.Read(third).SameAs(ChangeValue.Of("Disabled")) && refused,
            "Startup tasks: a third-party task is turned off with schtasks; a Windows task outside the catalog is still refused");

        check(GameModePanelText.StartupPreview(0, 0) == "Nada pesado abre com o Windows."
              && GameModePanelText.StartupPreview(3, 0) == "3 programas param de abrir com o Windows."
              && GameModePanelText.StartupPreview(1, 0) == "1 programa para de abrir com o Windows.",
            "Game Mode preview: startup row counts the programs and never invents memory it did not measure");
        var result = GameModePanelText.StartupResult(new[] { "Discord", "Steam" }, new[] { "Claude" });
        check(result == "2 programas não abrem mais com o Windows: Discord, Steam. Volta pelo Desfazer. · Não deu para desligar: Claude."
              && GameModePanelText.StartupResult(Array.Empty<string>(), Array.Empty<string>()) == "Nada pesado abre com o Windows.",
            "Game Mode result: startup row says what really changed and what Windows refused");
    }
}
