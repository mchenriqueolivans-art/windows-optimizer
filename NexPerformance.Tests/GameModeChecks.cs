using HIDRA;

/// <summary>Modo de Jogo: planejador, executor, detectores (regras puras), jogo aberto e leitura das lojas. Só implementações falsas.</summary>
public static class GameModeChecks
{
    private const long MB = 1024L * 1024;
    private const int Session = 1;
    private const int SelfPid = 9000;

    private static ProcessSnapshot P(int pid, string name, string? path, int parent = 0, bool window = false, int session = Session,
        ProcessOwner owner = ProcessOwner.CurrentUser, long memoryMb = 100) =>
        new(pid, name, path, parent, window, session, memoryMb * MB) { Owner = owner, StartTimeUtc = new DateTime(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc).AddSeconds(pid) };

    private static readonly GameIdentity Valorant = new("VALORANT", "Riot Games",
        @"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", @"C:\Riot Games\VALORANT\live");

    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";

    /// <summary>Lista grande e variada, com impostores, protegidos, jogo, launchers, VMs e ferramentas.</summary>
    private static List<ProcessSnapshot> World() => new()
    {
        // Windows e sessão
        P(4, "System", null, 0, session: 0, owner: ProcessOwner.System),
        P(100, "smss.exe", @"C:\Windows\System32\smss.exe", 4, session: 0, owner: ProcessOwner.System),
        P(110, "csrss.exe", @"C:\Windows\System32\csrss.exe", 0, session: Session, owner: ProcessOwner.System),
        P(120, "winlogon.exe", @"C:\Windows\System32\winlogon.exe", 0, session: Session, owner: ProcessOwner.System),
        P(130, "svchost.exe", @"C:\Windows\System32\svchost.exe", 0, session: 0, owner: ProcessOwner.System),
        P(131, "svchost.exe", @"\\?\C:\Windows\System32\svchost.exe", 0),
        P(140, "dwm.exe", @"C:\Windows\System32\dwm.exe", 120, owner: ProcessOwner.OtherUser),
        P(150, "explorer.exe", @"C:\Windows\explorer.exe", 0, window: true),
        P(151, "sihost.exe", @"C:\Windows\System32\sihost.exe", 0),
        P(152, "notepad.exe", @"C:\Windows\System32\notepad.exe", 150, window: true),
        P(153, "audiodg.exe", @"C:\Windows\System32\audiodg.exe", 0, session: 0, owner: ProcessOwner.OtherUser),
        P(154, "Narrator.exe", @"C:\Windows\System32\Narrator.exe", 150, window: true),
        P(155, "msedgewebview2.exe", @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\131.0\msedgewebview2.exe", 150),
        // Impostores
        P(160, "svchost.exe", @"C:\Users\Henrique\AppData\Roaming\svchost.exe", 150),
        P(161, "explorer.exe", @"C:\Users\Henrique\Downloads\explorer.exe", 150, window: true),
        P(162, "chrome.exe", @"C:\Users\Henrique\Downloads\evil.exe", 150, window: true),
        // Segurança
        P(200, "MsMpEng.exe", @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe", 0, session: 0, owner: ProcessOwner.System),
        P(201, "avpui.exe", @"C:\Program Files (x86)\Kaspersky Lab\Kaspersky 21\avpui.exe", 150, window: true),
        P(202, "mbamtray.exe", @"C:\Program Files\Malwarebytes\Anti-Malware\mbamtray.exe", 150),
        P(203, "bdagent.exe", @"C:\Program Files\Bitdefender\Bitdefender Security\bdagent.exe", 150, window: true),
        // Anti-cheat
        P(210, "vgc.exe", @"C:\Program Files\Riot Vanguard\vgc.exe", 0, session: 0, owner: ProcessOwner.System),
        P(211, "vgtray.exe", @"C:\Program Files\Riot Vanguard\vgtray.exe", 150, window: true),
        P(212, "EasyAntiCheat.exe", @"C:\Program Files (x86)\EasyAntiCheat\EasyAntiCheat.exe", 150),
        P(213, "BEService.exe", @"C:\Program Files (x86)\Common Files\BattlEye\BEService.exe", 150),
        P(214, "FACEIT.exe", @"C:\Users\Henrique\AppData\Local\FACEIT\FACEIT.exe", 150, window: true),
        // Entrada, vídeo, áudio, acessibilidade, hardware
        P(220, "lghub.exe", @"C:\Program Files\LGHUB\lghub.exe", 150, window: true),
        P(221, "RazerCentral.exe", @"C:\Program Files\Razer\RazerAppEngine\RazerCentral.exe", 150, window: true),
        P(222, "nvcontainer.exe", @"C:\Program Files\NVIDIA Corporation\NvContainer\nvcontainer.exe", 150),
        P(223, "amdrsserv.exe", @"C:\Program Files\AMD\CNext\CNext\amdrsserv.exe", 150, window: false), // serviço do driver (a janela RadeonSoftware fecha de propósito desde 14 Dez)
        P(224, "RtkAudUService64.exe", @"C:\Program Files\Realtek\Audio\RtkAudUService64.exe", 150),
        P(225, "voicemeeter8x64.exe", @"C:\Program Files (x86)\VB\Voicemeeter\voicemeeter8x64.exe", 150, window: true),
        P(226, "nvda.exe", @"C:\Program Files (x86)\NVDA\nvda.exe", 150, window: true),
        P(227, "MSIAfterburner.exe", @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe", 150, window: true),
        P(228, "ExitLag.exe", @"C:\Program Files\ExitLag\ExitLag.exe", 150, window: true),
        P(229, "setup.exe", @"C:\Users\Henrique\Downloads\driver\setup.exe", 150, window: true),
        // O próprio app e quem o abriu
        P(9100, "WindowsTerminal.exe", @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.21\WindowsTerminal.exe", 150, window: true)
            with { StartTimeUtc = new DateTime(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc) },
        P(SelfPid, "HIDRA.exe", @"C:\Program Files\BLACK HOLE\HIDRA.exe", 9100, window: true),
        P(9001, "conhost.exe", @"C:\Windows\System32\conhost.exe", SelfPid),
        // Outras sessões, dono desconhecido, caminho ilegível
        P(300, "chrome.exe", Chrome, 0, window: true, session: 2, owner: ProcessOwner.OtherUser),
        P(301, "notepad++.exe", @"C:\Program Files\Notepad++\notepad++.exe", 150, window: true, owner: ProcessOwner.Unknown),
        P(302, "mystery.exe", null, 150, window: true),
        // Jogo escolhido, launcher e árvore
        P(400, "RiotClientServices.exe", @"C:\Riot Games\Riot Client\RiotClientServices.exe", 150),
        P(401, "Riot Client.exe", @"C:\Riot Games\Riot Client\UX\Riot Client.exe", 400, window: true),
        P(402, "node.exe", @"C:\Program Files\nodejs\node.exe", 400),
        P(410, "VALORANT.exe", @"C:\Riot Games\VALORANT\live\VALORANT.exe", 400),
        P(411, "VALORANT-Win64-Shipping.exe", Valorant.ExePath, 410, window: true, memoryMb: 6000),
        P(412, "CrashReportClient.exe", @"C:\Riot Games\VALORANT\live\Engine\Binaries\Win64\CrashReportClient.exe", 411),
        P(413, "python.exe", @"C:\Python312\python.exe", 411),
        // Navegador principal e outro navegador
        P(500, "chrome.exe", Chrome, 150, window: true, memoryMb: 900),
        P(501, "chrome.exe", Chrome, 500, memoryMb: 300),
        P(502, "msedge.exe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", 150, window: true, memoryMb: 400),
        P(503, "chrome.exe", @"C:\Users\Henrique\Downloads\ChromePortable\chrome.exe", 150, window: true),
        // Discord e OBS
        P(600, "Discord.exe", @"C:\Users\Henrique\AppData\Local\Discord\app-1.0.9170\Discord.exe", 150, window: true, memoryMb: 350),
        P(601, "Discord.exe", @"C:\Users\Henrique\AppData\Local\Discord\app-1.0.9170\Discord.exe", 600, memoryMb: 200),
        P(610, "obs64.exe", @"C:\Program Files\obs-studio\bin\64bit\obs64.exe", 150, window: true, memoryMb: 500),
        P(611, "obs-ffmpeg-mux.exe", @"C:\Program Files\obs-studio\bin\64bit\obs-ffmpeg-mux.exe", 610),
        // Outros launchers e jogos
        P(700, "steam.exe", @"C:\Program Files (x86)\Steam\steam.exe", 150, memoryMb: 250),
        P(701, "steamwebhelper.exe", @"C:\Program Files (x86)\Steam\bin\cef\cef.win7x64\steamwebhelper.exe", 700, memoryMb: 300),
        P(710, "EpicGamesLauncher.exe", @"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", 150, window: true, memoryMb: 400),
        P(720, "Battle.net.exe", @"C:\Program Files (x86)\Battle.net\Battle.net.exe", 150, window: true),
        P(730, "cs2.exe", @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe", 700, window: true, memoryMb: 3000),
        P(731, "RustClient.exe", @"D:\SteamLibrary\steamapps\common\Rust\RustClient.exe", 700),
        P(740, "HD-Player.exe", @"C:\Program Files\BlueStacks_nxt\HD-Player.exe", 150, window: true),
        // Atualizadores e programação
        P(800, "GoogleUpdate.exe", @"C:\Program Files (x86)\Google\Update\GoogleUpdate.exe", 150),
        P(801, "node.exe", @"C:\Program Files\nodejs\node.exe", 9100, memoryMb: 700),
        P(802, "python.exe", @"C:\Python312\python.exe", 150, memoryMb: 300),
        P(803, "javaw.exe", @"C:\Program Files\Java\jdk-21\bin\javaw.exe", 150, memoryMb: 800),
        P(804, "Code.exe", @"C:\Users\Henrique\AppData\Local\Programs\Microsoft VS Code\Code.exe", 150, window: true),
        P(805, "Spotify.exe", @"C:\Users\Henrique\AppData\Roaming\Spotify\Spotify.exe", 150, memoryMb: 250),
        P(806, "helperd.exe", @"C:\Program Files\Something\helperd.exe", 150),
        // Máquinas virtuais
        P(900, "vmmemWSL", null, 0, session: 0, owner: ProcessOwner.System, memoryMb: 4000),
        P(901, "wslhost.exe", @"C:\Program Files\WSL\wslhost.exe", 150),
        P(902, "Docker Desktop.exe", @"C:\Program Files\Docker\Docker\Docker Desktop.exe", 150, window: true),
        P(903, "com.docker.backend.exe", @"C:\Program Files\Docker\Docker\resources\com.docker.backend.exe", 902),
        P(904, "VBoxSVC.exe", @"C:\Program Files\Oracle\VirtualBox\VBoxSVC.exe", 150),
    };

    private static GameModeInput Input(List<ProcessSnapshot>? processes = null, GameIdentity? game = null, DetectionState discord = DetectionState.No,
        DetectionState obs = DetectionState.No, string? browser = Chrome, long freeGb = 20) => new()
    {
        Processes = processes ?? World(),
        Game = game ?? Valorant,
        DefaultBrowserExe = browser,
        DiscordInCall = discord,
        ObsBusy = obs,
        TotalMemoryBytes = 32L * 1024 * MB,
        FreeMemoryBytes = freeGb * 1024 * MB,
        SelfPid = SelfPid,
        CurrentSessionId = Session,
        WindowsDirectory = @"C:\Windows",
        Library = new[]
        {
            Valorant,
            new GameIdentity("Counter-Strike 2", "Steam", null, @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive"),
            new GameIdentity("Rust", "Steam", null, @"D:\SteamLibrary\steamapps\common\Rust"),
        },
    };

    private static ProcessDecision D(GameModePlan plan, int pid) => plan.Decisions.Single(d => d.Process.Pid == pid);

    public static void Run(Action<bool, string> check)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "claude");
        var app = P(8001, "Claude.exe", Path.Combine(folder, "Claude.exe")) with { ListensOnTcp = false };
        var shell = P(8002, "cmd.exe", @"C:\Windows\System32\cmd.exe", 8001) with { ListensOnTcp = false };
        var node = P(8003, "node.exe", Path.Combine(folder, "bin", "node.exe"), 8002) with { ListensOnTcp = false };
        var host = P(8004, "SharedHost.exe", Path.Combine(folder, "SharedHost.exe")) with { HasVisibleWindow = true };
        check(GameModePlanner.Plan(Input([host])).HasNoActions, "Unclassified third party Host is preserved");
        check(GameModePlanner.Plan(Input([app]) with
            { ServiceHosts = new Dictionary<int, string[]> { [app.Pid] = ["One", "Two"] } }).HasNoActions,
            "A service host is kept even if it matches a closable app");
        var helpers = GameModePlanner.Plan(Input([app, shell, node]));
        check(helpers.ToCloseWindowless.Count() == 3, "Hidden assistant and its dedicated CMD and bundled Node");
        check(GameModePlanner.Plan(Input([app, shell, node with { ListensOnTcp = true }])).HasNoActions,
            "Listening Node protects the assistant tree");
        check(GameModePlanner.Plan(Input([shell, node])).HasNoActions, "Never force unknown CMD or Node");
        var closed = new GameModeResult([new GameModeItemResult("Claude", app.Pid, GameModeAction.CloseWindowless,
            GameModeOutcome.Closed, "", 0)], [], 0, "");
        var back = app with { Pid = 9001 };
        var fresh = GameModePlanner.Plan(Input([back]));
        var visible = new HashSet<(int, DateTime?)>();
        check(GameModePlanner.Reopened(helpers, closed, fresh, visible).ToCloseWindowless.Single().Process == back &&
            GameModePlanner.Reopened(helpers, closed, helpers, visible).HasNoActions, "Retry only a new instance of a closed app");
        var leftover = GameModePlanner.Plan(Input([node]));
        check(GameModePlanner.Reopened(helpers, closed, leftover, visible).ToCloseWindowless.Single().Process == node,
            "An orphaned bundled assistant helper must keep its original identity");
        check(GameModePlanner.Reopened(helpers, closed, GameModePlanner.Plan(Input([node with { ListensOnTcp = true }])), visible).HasNoActions &&
              GameModePlanner.Reopened(helpers, closed, GameModePlanner.Plan(Input([node with { StartTimeUtc = DateTime.UtcNow }])), visible).HasNoActions,
            "Listening and reused helper processes stay open");
        visible.Add((back.Pid, back.StartTimeUtc));
        check(GameModePlanner.Reopened(helpers, closed, fresh, visible).HasNoActions, "Leave manually reopened apps alone");
        var minute = new GameMinuteWatch();
        minute.Track(app, () => null);
        foreach (double load in new[] { 30, 24, 80, 30, 22 }) minute.Sample(load);
        check(minute.Sampling && minute.NextDelay(TimeSpan.Zero).TotalSeconds == 1, "Game launch waits for consecutive low CPU samples");
        minute.Sample(35);
        check(!minute.Sampling && minute.NextDelay(TimeSpan.FromSeconds(58)).TotalSeconds == 2 &&
            minute.NextDelay(TimeSpan.FromSeconds(60)) == TimeSpan.Zero, "Stable game keeps the fixed one-minute monitoring deadline");
        minute.Track(back, () => null);
        for (int i = 0; i < 30; i++) minute.Sample(85);
        check(!minute.Sampling, "Heavy game stops stabilization checks after 30 samples");
        PanelText(check);
        Planner(check);
        Families(check);
        Detectors(check);
        Executor(check);
        RunningGames(check);
        Library(check);
    }

    // =====================================================================================

    private static void Planner(Action<bool, string> check)
    {
        var plan = GameModePlanner.Plan(Input());

        int[] protectedPids = { 4, 100, 110, 120, 130, 131, 140, 150, 151, 152, 153, 154, 155, 200, 201, 202, 203, 210, 211, 212, 213, 214,
            220, 221, 222, 223, 224, 225, 226, 227, 228, 229, SelfPid, 9100, 9001, 300, 301, 302, 160, 162, 806 };
        check(protectedPids.All(pid => D(plan, pid).Action == GameModeAction.Keep), "Game Mode never selects Windows, security, anti-cheat, input, GPU, audio, accessibility, self or unreadable processes");
        check(plan.Decisions.Where(d => d.Action != GameModeAction.Keep).All(d => !protectedPids.Contains(d.Process.Pid)), "Game Mode closable set contains no protected process");
        check(D(plan, 300).Rule == GameModeRules.OtherSession && D(plan, 301).Rule == GameModeRules.NotOwned && D(plan, 302).Rule == GameModeRules.NoPath,
            "Game Mode keeps other sessions, unknown owners and unreadable paths");
        check(D(plan, SelfPid).Rule == GameModeRules.App && D(plan, 9100).Rule == GameModeRules.App && D(plan, 9001).Rule == GameModeRules.App,
            "Game Mode keeps the app, the program that opened it and its own children");
        check(D(plan, 131).Rule == GameModeRules.System, "Game Mode reads \\\\?\\ paths as the Windows folder");

        // Impostores: identificação pelo caminho
        var hidden = D(plan, 160);
        check(hidden.Action == GameModeAction.Keep && hidden.Suspicious && hidden.Rule == GameModeRules.Impostor, "Windowless svchost.exe outside Windows is kept and flagged, never killed");
        var windowed = D(plan, 161);
        check(windowed.Action == GameModeAction.AskToClose && !windowed.AllowForce && windowed.Suspicious, "Windowed explorer.exe outside Windows only gets the normal close request");
        check(D(plan, 162).Rule == GameModeRules.Identity, "A process whose name differs from its executable file is kept");
        check(D(plan, 503).Action == GameModeAction.AskToClose && D(plan, 500).Rule == GameModeRules.Browser,
            "Default browser is recognised by path: a portable chrome.exe elsewhere is not the main browser");
        check(plan.Summary.Contains("antivírus"), "Game Mode summary warns about impostors");

        // Jogo, launcher, anti-cheat e árvore
        check(D(plan, 411).Rule == GameModeRules.Game && D(plan, 410).Rule == GameModeRules.Game && D(plan, 412).Action == GameModeAction.Keep,
            "Chosen game, its folder and its crash reporter are kept");
        check(D(plan, 400).Action == GameModeAction.Keep && D(plan, 400).Rule is GameModeRules.GameTree or GameModeRules.GameLauncher
              && D(plan, 401).Rule == GameModeRules.GameLauncher, "Riot Client is kept with VALORANT (as the game's parent and as its launcher)");
        check(D(plan, 402).Action == GameModeAction.Keep && D(plan, 413).Action == GameModeAction.Keep, "node/python descended from the kept game tree stay open");
        // Auditoria I9: sem janela ainda fecha, mas não com porta em escuta (ou desconhecida) nem dentro de um terminal aberto.
        var devPlan = GameModePlanner.Plan(Input(World().Select(p => p.Pid is 801 or 802 or 803 ? p with { ListensOnTcp = false } : p).ToList()));
        check(D(devPlan, 801).Rule == GameModeRules.DevConsole && D(devPlan, 802).Action == GameModeAction.CloseWindowless &&
              D(plan, 802).Rule == GameModeRules.DevListening,
            "Stand-alone python without a window is closed; node in the user's open terminal and an unknown listener stay open");
        check(D(devPlan, 803).Action == GameModeAction.CloseWindowless, "Java without a window is closed when the game is not Minecraft");
        check(D(plan, 804).Action == GameModeAction.AskToClose && D(plan, 804).AllowForce,
            "An eligible editor is asked to close first and can then be closed after the deadline");
        check(D(plan, 501).Action == GameModeAction.Keep, "Main browser helper processes stay open");
        check(D(plan, 502).Action == GameModeAction.AskToClose && D(plan, 502).Rule == GameModeRules.ClosablePrefix + "navegador", "A second browser is asked to close");

        // Outros launchers e jogos
        var steam = D(plan, 700);
        // Auditoria SEGURANCA I3: nada de "steam.exe -shutdown" elevado; só o pedido na janela, nunca forçado.
        check(steam.Action == GameModeAction.AskToClose && steam.GracefulExitArgs is null && !steam.AllowForce, "Another store's Steam is only asked to close on its window");
        check(D(plan, 701).Action == GameModeAction.CloseWindowless && D(plan, 710).Action == GameModeAction.AskToClose && D(plan, 720).Action == GameModeAction.AskToClose,
            "Other launchers (Steam helper, Epic, Battle.net) are closed");
        check(D(plan, 730).Rule == GameModeRules.OtherGame && D(plan, 731).Rule == GameModeRules.OtherGame, "Other games, windowed or not, are closed");
        check(D(plan, 740).Action == GameModeAction.AskToClose && !D(plan, 740).AllowForce, "An Android emulator that is not the game is asked to close and never forced");
        check(D(plan, 800).Rule == GameModeRules.ClosablePrefix + "atualizador", "Updaters are closed");
        check(D(plan, 806).Rule == GameModeRules.NotListed, "Unknown windowless programs stay open");

        // Discord e OBS
        check(D(plan, 600).Action == GameModeAction.AskToClose && D(plan, 601).Action == GameModeAction.CloseWindowless, "Discord outside a call is closed");
        var inCall = GameModePlanner.Plan(Input(discord: DetectionState.Yes));
        check(D(inCall, 600).Rule == GameModeRules.DiscordCall && D(inCall, 601).Action == GameModeAction.Keep, "Discord in a voice call stays open");
        var callUnknown = GameModePlanner.Plan(Input(discord: DetectionState.Unknown));
        check(D(callUnknown, 600).Rule == GameModeRules.DiscordUnknown && D(callUnknown, 601).Action == GameModeAction.Keep, "Discord with unknown call state stays open");
        check(D(plan, 610).Action == GameModeAction.AskToClose && D(plan, 611).Action == GameModeAction.Keep, "Idle OBS is asked to close; its helper is never killed");
        check(D(GameModePlanner.Plan(Input(obs: DetectionState.Yes)), 610).Rule == GameModeRules.ObsBusy, "OBS live or recording stays open");
        check(D(GameModePlanner.Plan(Input(obs: DetectionState.Unknown)), 610).Rule == GameModeRules.ObsUnknown, "OBS with unknown state stays open");

        // Máquinas virtuais
        check(plan.VmShutdowns.Select(v => v.Product).SequenceEqual(new[] { VmProduct.DockerDesktop, VmProduct.Wsl }), "Docker Desktop is shut down before WSL; idle VirtualBox is left alone");
        check(D(plan, 900).Action == GameModeAction.VmShutdown && D(plan, 903).Action == GameModeAction.VmShutdown && D(plan, 904).Rule == GameModeRules.VmIdle,
            "VM processes are never closed directly");

        // Navegador desconhecido
        var noBrowser = GameModePlanner.Plan(Input(browser: null));
        check(new[] { 500, 501, 502, 503 }.All(pid => D(noBrowser, pid).Action == GameModeAction.Keep), "Unknown default browser keeps every browser open");

        // Pouca memória: amplia só dentro das listas
        check(D(plan, 805).Action == GameModeAction.Keep && !plan.LowMemory, "Background apps stay open with enough free memory");
        var low = GameModePlanner.Plan(Input(freeGb: 2));
        check(low.LowMemory && D(low, 805).Action == GameModeAction.CloseWindowless, "Low free memory closes listed background apps");
        check(protectedPids.All(pid => D(low, pid).Action == GameModeAction.Keep) && D(low, 806).Action == GameModeAction.Keep,
            "Low free memory never widens beyond the closable lists");
        check(!GameModeCatalog.IsLowMemory(0, 0) && !GameModeCatalog.IsLowMemory(10, 20), "Invalid memory readings never widen closing");

        // Loja desconhecida
        var mystery = new GameIdentity("Jogo X", "", @"D:\Jogos\JogoX\jogox.exe", @"D:\Jogos\JogoX");
        var unknownStore = GameModePlanner.Plan(Input(game: mystery));
        check(new[] { 400, 700, 710, 720 }.All(pid => D(unknownStore, pid).Action == GameModeAction.Keep), "Unknown store keeps every launcher open");

        // PID reaproveitado: "pai" que nasceu depois do filho não é pai
        var reused = World();
        reused.Add(P(950, "node.exe", @"C:\Program Files\nodejs\node.exe", 411) with { StartTimeUtc = new DateTime(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc), ListensOnTcp = false });
        check(D(GameModePlanner.Plan(Input(reused)), 950).Rule == GameModeRules.NotListed, "An unverified node with a reused parent PID stays open outside the game tree");
        var assistant = P(951, "Claude.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Claude\app-1\Claude.exe")) with { ListensOnTcp = false };
        var assistants = GameModePlanner.Plan(Input(World().Append(assistant)
            .Append(assistant with { Pid = 952, ExePath = @"C:\Downloads\Claude.exe" })
            .Append(assistant with { Pid = 953, ListensOnTcp = true }).ToList()));
        check(D(assistants, 951).Action == GameModeAction.CloseWindowless &&
              D(assistants, 952).Action == GameModeAction.Keep && D(assistants, 953).Action == GameModeAction.Keep,
              "Background assistant requires recognized path and no TCP listener");

        // Entrada vazia ou ilegível
        check(GameModePlanner.Plan(null).HasNoActions && GameModePlanner.Plan(null).Decisions.Count == 0, "Null input gives an empty safe plan");
        check(GameModePlanner.Plan(Input(new List<ProcessSnapshot>())).Decisions.Count == 0, "Empty process list gives an empty safe plan");
        check(GameModePlanner.Plan(Input() with { Game = null }).HasNoActions, "No chosen game closes nothing");
        check(GameModePlanner.Plan(Input() with { SelfPid = 0 }).HasNoActions, "Unknown own PID closes nothing");
        check(GameModePlanner.Plan(Input() with { CurrentSessionId = -1 }).HasNoActions, "Unknown session closes nothing");
        check(GameModePlanner.Plan(Input(game: new GameIdentity("Sem caminho", "Steam", null, null))).HasNoActions, "A game without path closes nothing");
        var duplicated = World(); duplicated.Add(P(411, "Code.exe", @"C:\x\Code.exe", 150, window: true));
        check(GameModePlanner.Plan(Input(duplicated)).HasNoActions, "Inconsistent snapshot (duplicate PID) closes nothing");

        // Determinístico
        var shuffled = World(); shuffled.Reverse();
        var again = GameModePlanner.Plan(Input(shuffled));
        check(again.Summary == plan.Summary && again.Decisions.Select(d => (d.Process.Pid, d.Action, d.Rule)).SequenceEqual(plan.Decisions.Select(d => (d.Process.Pid, d.Action, d.Rule))),
            "Game Mode plan is deterministic regardless of input order");
        check(plan.Summary.StartsWith("Modo de Jogo para VALORANT:") && plan.Decisions.All(d => d.Reason.Length > 0), "Every decision is explained in Portuguese");
    }

    private static void Families(Action<bool, string> check)
    {
        check(GameModeCatalog.FamiliesFor(Valorant).Any(f => f.Id == "riot"), "VALORANT maps to the Riot Client family");
        var cs2 = new GameIdentity("Counter-Strike 2", "Steam", @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe", null);
        var steamPlan = GameModePlanner.Plan(Input(game: cs2));
        check(D(steamPlan, 700).Action == GameModeAction.Keep && D(steamPlan, 701).Rule == GameModeRules.GameLauncher && D(steamPlan, 710).Action != GameModeAction.Keep && D(steamPlan, 701).Action == GameModeAction.Keep && D(steamPlan, 730).Rule == GameModeRules.Game,
            "A Steam game keeps Steam and its web helper");
        check(D(steamPlan, 400).Action == GameModeAction.AskToClose || D(steamPlan, 400).Action == GameModeAction.CloseWindowless, "A Steam game closes the Riot Client");
        check(D(steamPlan, 210).Action == GameModeAction.Keep && D(steamPlan, 211).Action == GameModeAction.Keep, "Vanguard stays even when the game is not from Riot");
        check(GameModeCatalog.FamiliesFor(new GameIdentity("Fortnite", "", @"E:\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe", null)).Any(f => f.Id == "epic"),
            "Known game list maps Fortnite to Epic even without a store");

        // Minecraft Java
        var world = World();
        world.Add(P(1000, "MinecraftLauncher.exe", @"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe", 150, window: true));
        const string mcJava = @"C:\Users\Henrique\AppData\Local\Packages\Microsoft.4297127D64EC6_8wekyb3d8bbwe\LocalCache\Local\runtime\java-runtime-gamma\windows-x64\java-runtime-gamma\bin\javaw.exe";
        world.Add(P(1001, "javaw.exe", mcJava, 1000, window: true, memoryMb: 4000));
        world.Add(P(1002, "java.exe", @"C:\Program Files\Java\jdk-21\bin\java.exe", 150, memoryMb: 300));
        world.Add(P(1003, "MinecraftLauncher.exe", @"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe", 150));
        var minecraft = new GameIdentity("Minecraft", "Minecraft", mcJava, null);
        var mc = GameModePlanner.Plan(Input(world, minecraft));
        check(D(mc, 1001).Rule == GameModeRules.Game && D(mc, 1000).Action == GameModeAction.Keep && D(mc, 1003).Rule == GameModeRules.GameLauncher,
            "Minecraft Java and its launcher are kept when Minecraft is the game");
        check(D(mc, 1002).Rule == GameModeRules.GameJava && D(mc, 803).Action == GameModeAction.Keep, "Every Java stays open when Minecraft is the game");
        check(D(GameModePlanner.Plan(Input(world)), 1001).Action == GameModeAction.AskToClose, "Minecraft Java is closed when another game is chosen");

        // Emulador como jogo
        var bluestacks = new GameIdentity("BlueStacks", "Emulador", @"C:\Program Files\BlueStacks_nxt\HD-Player.exe", null);
        var emu = GameModePlanner.Plan(Input(game: bluestacks));
        check(emu.VmShutdowns.Count == 0, "Emulator as the game skips WSL/Hyper-V/Docker shutdown");
        check(D(emu, 900).Rule == GameModeRules.HypervisorOfGame && D(emu, 903).Action == GameModeAction.Keep && D(emu, 740).Rule == GameModeRules.Game,
            "Emulator as the game keeps the hypervisor processes");

        check(GameModeCatalog.IsSpecificGameDirectory(@"D:\SteamLibrary\steamapps\common\Rust") && !GameModeCatalog.IsSpecificGameDirectory(@"C:\Program Files\Jogo")
            && !GameModeCatalog.IsSpecificGameDirectory(@"C:\Jogos") && !GameModeCatalog.IsSpecificGameDirectory(@"C:\Windows\System32"),
            "Generic folders never identify another game");
        check(KnownGames.Find("VALORANT-Win64-Shipping.EXE")?.Title == "VALORANT" && KnownGames.Find("game")?.Ambiguous == true && KnownGames.Find("notepad") == null,
            "Known game list matches executable names ignoring case and flags generic names");
    }

    private static void Detectors(Action<bool, string> check)
    {
        check(GameModeDetectionRules.DiscordInCall(true, true, null) == DetectionState.Yes, "Discord microphone capture means in call");
        check(GameModeDetectionRules.DiscordInCall(true, false, true) == DetectionState.Unknown, "Discord audio without capture is unknown (muted call)");
        check(GameModeDetectionRules.DiscordInCall(true, null, false) == DetectionState.Unknown, "Failed audio reading is unknown");
        check(GameModeDetectionRules.DiscordInCall(true, false, false) == DetectionState.No && GameModeDetectionRules.DiscordInCall(false, null, null) == DetectionState.No,
            "Discord is not in a call only with clean readings");
        check(GameModeDetectionRules.ObsLiveOrRecording(true, true, null, null, null) == DetectionState.Yes, "OBS recording helper means busy");
        check(GameModeDetectionRules.ObsLiveOrRecording(true, false, true, false, false) == DetectionState.Yes, "OBS RTMP connection means live");
        check(GameModeDetectionRules.ObsLiveOrRecording(true, false, false, true, false) == DetectionState.Unknown, "OBS TLS connection is unknown (maybe RTMPS)");
        check(GameModeDetectionRules.ObsLiveOrRecording(true, false, null, false, false) == DetectionState.Unknown, "Failed TCP table reading is unknown");
        check(GameModeDetectionRules.ObsLiveOrRecording(true, false, false, false, false) == DetectionState.No, "OBS with clean readings is idle");

        check(GameModeDetectionRules.ExecutableFromCommand("\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --single-argument %1") == Chrome,
            "Browser command line with quotes gives the executable");
        check(GameModeDetectionRules.ExecutableFromCommand(@"C:\Program Files\Mozilla Firefox\firefox.exe -osint -url ""%1""") == @"C:\Program Files\Mozilla Firefox\firefox.exe",
            "Browser command line without quotes gives the executable");
        check(GameModeDetectionRules.ExecutableFromCommand("rundll32 url.dll") == null && GameModeDetectionRules.ExecutableFromCommand("\"relative.exe\"") == null && GameModeDetectionRules.ExecutableFromCommand(null) == null,
            "Unusable browser commands give no executable");

        var ids = GameModeVmText.VirtualBoxRunningIds("\"Win11\" {0b4cb3a1-7f43-4d5e-9b1a-2b9d3e1c4f00}\r\n\"bad\" {not-a-guid}\r\n\"x\" {0b4cb3a1-7f43-4d5e-9b1a-2b9d3e1c4f00}\r\n");
        check(ids.Count == 1 && ids[0] == Guid.Parse("0b4cb3a1-7f43-4d5e-9b1a-2b9d3e1c4f00"), "VirtualBox running VM ids are parsed as GUIDs only");
        var vmx = GameModeVmText.VmwareRunningVmx("Total running VMs: 3\r\nD:\\VMs\\Win\\Win.vmx\r\nD:\\VMs\\\"evil\".vmx\r\n..\\x.vmx\r\nD:\\VMs\\Win\\Win.vmx\r\n");
        check(vmx.Count == 1 && vmx[0] == @"D:\VMs\Win\Win.vmx", "VMware running VM paths must be absolute .vmx paths without quotes");
    }

    // =====================================================================================

    private sealed class FakeCloser : IProcessCloser
    {
        public enum Behaviour { ExitsOnRequest, Ignores, SavePrompt, HidesToTray, Hangs, Gone, Reused, Throws, RefusesKill }
        public readonly Dictionary<int, Behaviour> Behaviours = new();
        public Action? OnWait { get; set; }
        public readonly List<string> Log = new();
        private readonly HashSet<int> _closed = new(), _asked = new();

        private Behaviour Of(ProcessSnapshot p) => Behaviours.TryGetValue(p.Pid, out var b) ? b : Behaviour.ExitsOnRequest;

        public ProcessLiveState Inspect(ProcessSnapshot p)
        {
            var b = Of(p);
            if (b == Behaviour.Throws) throw new InvalidOperationException("falha simulada");
            if (b == Behaviour.Gone || _closed.Contains(p.Pid)) return ProcessLiveState.Gone;
            if (b == Behaviour.Reused) return new ProcessLiveState(true, false, true, true);
            bool asked = _asked.Contains(p.Pid);
            return b switch
            {
                Behaviour.HidesToTray => new ProcessLiveState(true, true, !asked && p.HasVisibleWindow, true),
                Behaviour.Hangs => new ProcessLiveState(true, true, p.HasVisibleWindow, !asked),
                _ => new ProcessLiveState(true, true, p.HasVisibleWindow, true),
            };
        }

        public bool RequestClose(ProcessSnapshot p, string? args)
        {
            Log.Add($"ask:{p.Pid}{(args != null ? ":" + args : "")}");
            _asked.Add(p.Pid);
            if (Of(p) == Behaviour.ExitsOnRequest && p.HasVisibleWindow) _closed.Add(p.Pid);
            if (Of(p) == Behaviour.ExitsOnRequest && args != null) _closed.Add(p.Pid);
            return p.HasVisibleWindow || args != null;
        }

        public bool WaitForExit(ProcessSnapshot p, TimeSpan timeout)
        {
            OnWait?.Invoke();
            return _closed.Contains(p.Pid) || Of(p) == Behaviour.Gone;
        }

        public bool ForceClose(ProcessSnapshot p)
        {
            Log.Add($"force:{p.Pid}");
            if (Of(p) == Behaviour.RefusesKill) return false;
            _closed.Add(p.Pid);
            return true;
        }
    }

    private sealed class FakeVms : IVmController
    {
        public readonly Dictionary<VmProduct, VmProbe> Probes = new();
        public readonly Dictionary<VmProduct, bool> Succeeds = new();
        public readonly List<string> Log;
        public FakeVms(List<string> log) => Log = log;
        public VmProbe Probe(VmProduct product) => Probes.TryGetValue(product, out var p) ? p : VmProbe.Running;
        public VmShutdownResult ShutDownCleanly(VmProduct product, TimeSpan timeout)
        {
            Log.Add("vm:" + product);
            bool ok = !Succeeds.TryGetValue(product, out var s) || s;
            return new VmShutdownResult(ok, ok ? 1 : 0, ok ? "" : "recusou");
        }
    }

    private static ProcessDecision Dec(ProcessSnapshot p, GameModeAction action, bool force = false, string? args = null, VmProduct? vm = null) =>
        new(p, action, "teste", "teste") { AllowForce = force, GracefulExitArgs = args, Vm = vm };

    private static void Executor(Action<bool, string> check)
    {
        var steam = P(1, "steam.exe", @"C:\Steam\steam.exe", 0, memoryMb: 200);
        var code = P(2, "Code.exe", @"C:\Code\Code.exe", 0, window: true, memoryMb: 500);
        var word = P(3, "WINWORD.EXE", @"C:\Office\WINWORD.EXE", 0, window: true, memoryMb: 300);
        var epic = P(4, "EpicGamesLauncher.exe", @"C:\Epic\EpicGamesLauncher.exe", 0, window: true, memoryMb: 400);
        var hung = P(5, "cs2.exe", @"D:\cs2\cs2.exe", 0, window: true, memoryMb: 3000);
        var edge = P(6, "msedge.exe", @"C:\Edge\msedge.exe", 0, window: true, memoryMb: 600);
        var gone = P(7, "old.exe", @"C:\x\old.exe", 0, window: true);
        var reused = P(8, "teams.exe", @"C:\x\teams.exe", 0, window: true);
        var broken = P(9, "broken.exe", @"C:\x\broken.exe", 0, window: true);
        var updater = P(10, "GoogleUpdate.exe", @"C:\G\GoogleUpdate.exe", 0, memoryMb: 50);
        var node = P(11, "node.exe", @"C:\node\node.exe", 0, memoryMb: 700);
        var stubborn = P(12, "python.exe", @"C:\py\python.exe", 0, memoryMb: 100);
        var vmmem = P(13, "vmmemWSL", null, 0, memoryMb: 4000);
        var docker = P(14, "com.docker.backend.exe", @"C:\Docker\com.docker.backend.exe", 0, memoryMb: 1000);

        GameModePlan MakePlan() => new(new[]
        {
            Dec(steam, GameModeAction.AskToClose, force: true, args: "-shutdown"),
            Dec(code, GameModeAction.AskToClose),
            Dec(word, GameModeAction.AskToClose, force: true),
            Dec(epic, GameModeAction.AskToClose, force: true),
            Dec(hung, GameModeAction.AskToClose, force: true),
            Dec(edge, GameModeAction.AskToClose, force: true),
            Dec(gone, GameModeAction.AskToClose),
            Dec(reused, GameModeAction.AskToClose, force: true),
            Dec(broken, GameModeAction.AskToClose, force: true),
            Dec(updater, GameModeAction.CloseWindowless, force: true),
            Dec(node, GameModeAction.CloseWindowless, force: true),
            Dec(stubborn, GameModeAction.CloseWindowless, force: true),
            Dec(vmmem, GameModeAction.VmShutdown, vm: VmProduct.Wsl),
            Dec(docker, GameModeAction.VmShutdown, vm: VmProduct.DockerDesktop),
            Dec(P(15, "explorer.exe", @"C:\Windows\explorer.exe", 0, window: true), GameModeAction.Keep),
        }, new[] { new VmPlanItem(VmProduct.DockerDesktop, ""), new VmPlanItem(VmProduct.Wsl, "") }, false, "");

        var closer = new FakeCloser();
        closer.Behaviours[word.Pid] = FakeCloser.Behaviour.Ignores;
        closer.Behaviours[epic.Pid] = FakeCloser.Behaviour.HidesToTray;
        closer.Behaviours[hung.Pid] = FakeCloser.Behaviour.Hangs;
        closer.Behaviours[edge.Pid] = FakeCloser.Behaviour.SavePrompt;
        closer.Behaviours[gone.Pid] = FakeCloser.Behaviour.Gone;
        closer.Behaviours[reused.Pid] = FakeCloser.Behaviour.Reused;
        closer.Behaviours[broken.Pid] = FakeCloser.Behaviour.Throws;
        closer.Behaviours[stubborn.Pid] = FakeCloser.Behaviour.RefusesKill;
        var vms = new FakeVms(closer.Log);
        long freedByStep = 0;
        var steps = new[] { new GameModeAfterStep(GameModeSteps.FreeMemory, "Liberar memória", () => new GameModeAfterStepOutcome(true, "ok", 256 * MB)) };
        var executor = new GameModeExecutor(closer, vms, new GameModeExecutorOptions { AskTimeout = TimeSpan.Zero, ForceTimeout = TimeSpan.Zero }, steps);
        var result = executor.Execute(MakePlan());
        GameModeItemResult R(int pid) => result.Items.Single(i => i.Pid == pid);
        GameModeItemResult V(VmProduct p) => result.Items.Single(i => i.Vm == p);

        int firstAsk = closer.Log.FindIndex(l => l.StartsWith("ask:"));
        int lastVm = closer.Log.FindLastIndex(l => l.StartsWith("vm:"));
        int firstWindowless = closer.Log.FindIndex(l => l == $"ask:{updater.Pid}" || l == $"force:{updater.Pid}");
        int lastWindowedAsk = closer.Log.FindLastIndex(l => l is "ask:1:-shutdown" or "ask:2" or "ask:3" or "ask:4" or "ask:5" or "ask:6");
        check(lastVm >= 0 && lastVm < firstAsk && closer.Log.IndexOf("vm:DockerDesktop") < closer.Log.IndexOf("vm:Wsl"), "Executor shuts VMs down first, Docker before WSL");
        check(firstWindowless > lastWindowedAsk, "Executor asks windowed apps before touching windowless processes");
        check(R(steam.Pid).Outcome == GameModeOutcome.Closed && closer.Log.Contains("ask:1:-shutdown") && !R(steam.Pid).Forced, "Steam closes through its own clean shutdown");
        check(R(code.Pid).Outcome == GameModeOutcome.Closed, "A windowed app that accepts the request is closed");
        check(R(word.Pid).Outcome == GameModeOutcome.Closed && R(word.Pid).Forced &&
              closer.Log.Count(s => s == $"ask:{word.Pid}") == 1 && closer.Log.IndexOf($"force:{word.Pid}") > lastWindowedAsk,
            "A responsive application is asked once before forced closure");
        check(R(edge.Pid).Outcome == GameModeOutcome.Closed && R(edge.Pid).Forced,
            "A responsive save prompt no longer exempts an eligible app from the deadline");
        check(R(epic.Pid).Outcome == GameModeOutcome.Closed && R(epic.Pid).Forced, "A launcher that hides to the tray after the request is forced");
        check(R(hung.Pid).Outcome == GameModeOutcome.Closed && R(hung.Pid).Forced, "An unresponsive listed process is forced");
        check(R(gone.Pid).Outcome == GameModeOutcome.AlreadyClosed && R(reused.Pid).Outcome == GameModeOutcome.Skipped && !closer.Log.Contains($"force:{reused.Pid}"),
            "Gone processes and reused PIDs are never touched");
        check(R(broken.Pid).Outcome == GameModeOutcome.Failed && R(updater.Pid).Outcome == GameModeOutcome.Closed && R(node.Pid).Outcome == GameModeOutcome.Closed,
            "One failing item does not stop the others");
        check(R(stubborn.Pid).Outcome == GameModeOutcome.Failed, "A windowless process that cannot be ended is reported as failed");
        check(result.Items.All(i => i.Pid != 15), "Kept processes are never acted on");
        check(V(VmProduct.DockerDesktop).Outcome == GameModeOutcome.Closed && V(VmProduct.Wsl).Outcome == GameModeOutcome.Closed && V(VmProduct.Wsl).FreedBytes == 4000 * MB,
            "VM products are shut down cleanly and their memory counted");
        long expected = new[] { steam, code, word, epic, hung, edge, updater, node, vmmem, docker }.Sum(p => p.MemoryBytes) + 256 * MB;
        check(result.EstimatedFreedBytes == expected, "Freed memory estimate sums closed items and after-steps");
        check(result.AfterSteps.Select(s => s.Id).SequenceEqual(new[] { GameModeSteps.FreeMemory, GameModeSteps.FlushDns })
              && result.AfterSteps[0].State == GameModeStepState.Done && result.AfterSteps[1].State == GameModeStepState.NotConfigured,
            "Free-memory and DNS-flush steps always appear, wired or not");
        check(result.Summary.Contains("fechados") && !result.Summary.Contains("deseja salvar") && result.Summary.Contains("Limpar o cache de DNS: ainda não ligado"),
            "Executor summary does not claim a save prompt keeps the application open");
        _ = freedByStep;

        // Idempotente: a segunda execução não força nem fecha nada de novo
        int forcesBefore = closer.Log.Count(l => l.StartsWith("force:"));
        var second = executor.Execute(MakePlan());
        check(second.Items.Where(i => i.Vm == null && i.Pid is 1 or 2 or 3 or 4 or 5 or 6 or 10 or 11).All(i => i.Outcome == GameModeOutcome.AlreadyClosed),
            "Running the executor again reports closed items as already closed");
        check(closer.Log.Count(l => l.StartsWith("force:")) - forcesBefore <= 1, "Running the executor again forces nothing new except what still refuses");

        // Docker falhou: WSL fica ligado; sondagem incerta não desliga nada
        var log2 = new List<string>();
        var vms2 = new FakeVms(log2);
        vms2.Succeeds[VmProduct.DockerDesktop] = false;
        var r2 = new GameModeExecutor(new FakeCloser(), vms2).Execute(new GameModePlan(Array.Empty<ProcessDecision>(),
            new[] { new VmPlanItem(VmProduct.DockerDesktop, ""), new VmPlanItem(VmProduct.Wsl, "") }, false, ""));
        check(r2.Items.Single(i => i.Vm == VmProduct.Wsl).Outcome == GameModeOutcome.Skipped && !log2.Contains("vm:Wsl"), "WSL is left running when Docker Desktop did not stop");
        var vms3 = new FakeVms(new List<string>());
        vms3.Probes[VmProduct.HyperV] = VmProbe.Unknown;
        vms3.Probes[VmProduct.VMware] = VmProbe.NotInstalled;
        var r3 = new GameModeExecutor(new FakeCloser(), vms3).Execute(new GameModePlan(Array.Empty<ProcessDecision>(),
            new[] { new VmPlanItem(VmProduct.HyperV, ""), new VmPlanItem(VmProduct.VMware, "") }, false, ""));
        check(r3.Items.All(i => i.Outcome == GameModeOutcome.Skipped) && vms3.Log.Count == 0, "Unknown or missing VM products are skipped without shutdown");

        // Etapa que falha não derruba o resto; plano vazio e nulo são seguros
        var throwing = new[]
        {
            new GameModeAfterStep(GameModeSteps.FreeMemory, "Liberar memória", () => throw new InvalidOperationException("x")),
            new GameModeAfterStep(GameModeSteps.FlushDns, "Limpar o cache de DNS", () => new GameModeAfterStepOutcome(true, "ok")),
        };
        var r4 = new GameModeExecutor(new FakeCloser(), new FakeVms(new List<string>()), null, throwing).Execute(GameModePlan.Empty(""));
        check(r4.AfterSteps[0].State == GameModeStepState.Failed && r4.AfterSteps[1].State == GameModeStepState.Done && r4.Items.Count == 0, "A failing after-step does not stop the next one");
        var r5 = new GameModeExecutor(new FakeCloser(), new FakeVms(new List<string>())).Execute(null);
        check(r5.Items.Count == 0 && r5.AfterSteps.All(s => s.State == GameModeStepState.NotConfigured), "A null plan executes nothing");

        // Mesmo após a confirmação, respeitar a identidade, as exceções e o cancelamento durante a espera.
        var editor = word with { Pid = 8011 };
        var assistant = P(8012, "Claude.exe", @"C:\Apps\Claude.exe", window: true);
        var music = P(8013, "Spotify.exe", @"C:\Apps\Spotify.exe", window: true);
        var pinned = steam with { Pid = 8014, HasVisibleWindow = true };
        var unknownStart = editor with { Pid = 8015, StartTimeUtc = null };
        var retryPlan = GameModePlanner.Plan(Input([editor, assistant, music, pinned, unknownStart], freeGb: 1));
        var simulated = new FakeCloser();
        foreach (var d in retryPlan.Decisions) simulated.Behaviours[d.Process.Pid] = FakeCloser.Behaviour.SavePrompt;
        var immediate = new GameModeExecutorOptions { AskTimeout = TimeSpan.Zero, ForceTimeout = TimeSpan.Zero };
        var forced = new GameModeExecutor(simulated, new FakeVms(simulated.Log), immediate).Execute(retryPlan);
        check(forced.Items.Where(i => i.Forced).Select(i => i.Pid).ToHashSet().SetEquals(new int?[] {8011,8012,8013}),
            "Editor, assistant and eligible background app close after the grace period");
        check(forced.Items.Single(i => i.Pid == 8014).Outcome == GameModeOutcome.AskedStillOpen &&
              forced.Items.Single(i => i.Pid == 8015).Outcome == GameModeOutcome.Skipped,
            "Protected launcher and unconfirmed process identity are never forced");
        using var cancel = new CancellationTokenSource();
        var cancelled = new FakeCloser { OnWait = cancel.Cancel };
        cancelled.Behaviours[editor.Pid] = FakeCloser.Behaviour.SavePrompt;
        var interrupted = new GameModeExecutor(cancelled, new FakeVms(cancelled.Log), immediate)
            .Execute(GameModePlanner.Plan(Input([editor])), cancel.Token);
        check(interrupted.Items.Single().Outcome == GameModeOutcome.Skipped && !cancelled.Log.Any(s => s.StartsWith("force:")),
            "Cancellation while waiting prevents forced closure");
        var changed = new FakeCloser();
        changed.Behaviours[editor.Pid] = FakeCloser.Behaviour.Ignores;
        changed.OnWait = () => changed.Behaviours[editor.Pid] = FakeCloser.Behaviour.Reused;
        var swapped = new GameModeExecutor(changed, new FakeVms(changed.Log), immediate).Execute(GameModePlanner.Plan(Input([editor])));
        check(swapped.Items.Single().Outcome == GameModeOutcome.Skipped && !changed.Log.Any(s => s.StartsWith("force:")),
            "Revalidate identity after the grace period, even when a window remains open");

        // Plano real + executor: o impostor com janela nunca é forçado
        var worldPlan = GameModePlanner.Plan(Input());
        var worldCloser = new FakeCloser();
        foreach (var d in worldPlan.Decisions) worldCloser.Behaviours[d.Process.Pid] = FakeCloser.Behaviour.Hangs;
        var worldResult = new GameModeExecutor(worldCloser, new FakeVms(worldCloser.Log), new GameModeExecutorOptions { AskTimeout = TimeSpan.Zero, ForceTimeout = TimeSpan.Zero }).Execute(worldPlan);
        check(!worldCloser.Log.Contains("force:161") && worldResult.Items.Single(i => i.Pid == 161).Outcome == GameModeOutcome.AskedStillOpen,
            "A windowed impostor is asked but never forced, even when it hangs");
        var touched = worldCloser.Log.Where(l => l.StartsWith("ask:") || l.StartsWith("force:")).Select(l => int.Parse(l.Split(':')[1])).ToHashSet();
        check(worldPlan.Kept.All(d => !touched.Contains(d.Process.Pid)), "Executor never touches a process the planner kept");
    }

    // =====================================================================================

    private sealed class FakeSource : IProcessSource
    {
        private readonly Func<IReadOnlyList<ProcessSnapshot>> _f;
        public FakeSource(Func<IReadOnlyList<ProcessSnapshot>> f) => _f = f;
        public IReadOnlyList<ProcessSnapshot> Snapshot() => _f();
    }

    private static void RunningGames(Action<bool, string> check)
    {
        var library = new[] { Valorant, new GameIdentity("Rust", "Steam", null, @"D:\SteamLibrary\steamapps\common\Rust") };
        var found = RunningGameDetector.Detect(new FakeSource(World), library);
        check(found?.Process.Pid == 411 && found.Name == "VALORANT" && found.Store == "Riot Games", "Running game detector prefers the library game's exact executable");
        var candidates = RunningGameDetector.Candidates(World(), library);
        check(candidates.Any(c => c.Process.Pid == 731 && c.Name == "Rust") && candidates.Any(c => c.Process.Pid == 730 && c.Name == "Counter-Strike 2"),
            "Running game detector recognises games in library folders and from the known-game list");
        check(candidates.All(c => c.Process.Pid is not (400 or 401 or 700 or 710 or 212 or 213 or 412)), "Launchers, anti-cheat and crash reporters are not running games");
        var onlyGeneric = new List<ProcessSnapshot> { P(20, "Game.exe", @"D:\Indie\Game.exe", 0), P(21, "javaw.exe", @"C:\Java\javaw.exe", 0) };
        check(RunningGameDetector.Detect(onlyGeneric) == null, "Generic executable names without a window are not taken as games");
        check(RunningGameDetector.Detect(new List<ProcessSnapshot> { P(22, "Game.exe", @"D:\Indie\Game.exe", 0, window: true) })?.Score == 50, "Generic names count only with a window");
        check(RunningGameDetector.Detect(new FakeSource(() => throw new InvalidOperationException())) == null && RunningGameDetector.Detect((IReadOnlyList<ProcessSnapshot>?)null) == null,
            "Running game detector is safe on unreadable input");
        check(RunningGameDetector.Detect(new List<ProcessSnapshot> { P(23, "cs2.exe", @"C:\Windows\Temp\cs2.exe", 0, window: true) }) == null, "Executables inside the Windows folder are never games");
        check(found!.ToIdentity().InstallDir == @"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64", "Running game converts to an identity for the planner");

        check(GameProcessFinder.Find(World(), Valorant.InstallDir, Valorant.ExePath)?.Pid == 411, "Game process finder prefers the exact executable");
        check(GameProcessFinder.Find(World(), @"C:\Riot Games\VALORANT\live", null)?.Pid == 411, "Game process finder falls back to the biggest windowed process in the folder");
        check(GameProcessFinder.Find(World(), @"C:\Program Files", null) == null && GameProcessFinder.Matches(@"C:\Program Files\X\x.exe", @"C:\Program Files", null, requireSpecificDir: false),
            "Game process finder ignores generic folders unless the launcher asks for the old loose rule");
    }

    private static void Library(Action<bool, string> check)
    {
        check(GameLibrary.SplitRiotFolder("valorant.live") == ("valorant", "live") && GameLibrary.SplitRiotFolder("league_of_legends.live.game_patch").Product == null
              && GameLibrary.SplitRiotFolder("Riot Client").Product == null, "Riot metadata folder names split into product and patchline");
        check(GameLibrary.RiotProductName("valorant") == "VALORANT" && GameLibrary.RiotProductName("league_of_legends") == "League of Legends" && GameLibrary.RiotProductName("teamfighttactics") == null,
            "Riot product names map to games; TFT shares the LoL install");
        const string yaml = "auto_patching_enabled_by_player: false\r\ndependencies:\r\n    vanguard: true\r\n    product_install_full_path: \"C:/Wrong\"\r\nproduct_install_full_path: \"C:/Riot Games/VALORANT/live\"\r\nproduct_install_root: \"C:/Riot Games\"\r\n";
        check(GameLibrary.ParseRiotProductSettings(yaml) == @"C:\Riot Games\VALORANT\live", "Riot product settings give the top-level install path");
        check(GameLibrary.ParseRiotProductSettings("product_install_full_path: \"../evil\"") == null && GameLibrary.ParseRiotProductSettings(null) == null, "Riot settings with relative or missing paths are ignored");
        const string installs = "{ \"associated_client\": { \"C:/Riot Games/VALORANT/live/\": \"C:/Riot Games/Riot Client/RiotClientServices.exe\", \"relative/\": \"x\" }, \"rc_default\": \"C:/Riot Games/Riot Client/RiotClientServices.exe\" }";
        var dirs = GameLibrary.ParseRiotClientInstalls(installs);
        check(dirs.Count == 1 && dirs[0] == @"C:\Riot Games\VALORANT\live", "RiotClientInstalls.json gives the associated game folders");
        check(GameLibrary.ParseRiotClientInstalls("{ broken").Count == 0, "Broken RiotClientInstalls.json gives nothing");

        var bnet = GameLibrary.StoreUninstallRule.BattleNet;
        var rushRoot = Path.Combine(Path.GetTempPath(), "hidra-elrush-" + Guid.NewGuid().ToString("N"));
        try
        {
            check(GameLibrary.ElRush(rushRoot) is null, "El Rush is not listed when the game is not installed");
            var rushDir = Path.Combine(rushRoot, "Programs", "El Rush");
            Directory.CreateDirectory(rushDir);
            File.WriteAllText(Path.Combine(rushDir, "El Rush.exe"), "");
            var rush = GameLibrary.ElRush(rushRoot);
            check(rush?.ExePath == Path.Combine(rushDir, "El Rush.exe") && GameLibrary.IsElRushLauncher(@"C:\x\El Rush Launcher.exe") && !GameLibrary.IsElRushLauncher(rush.ExePath),
                "El Rush is found by itself and points to the game, not to its launcher");
            check(GameModeCatalog.FamiliesFor(rush!.ToIdentity()).Any(f => f.Id == "elrush"), "The El Rush launcher stays open with El Rush");
        }
        finally { if (Directory.Exists(rushRoot)) Directory.Delete(rushRoot, true); }
        check(GameLibrary.IsStoreGameEntry(bnet, "Blizzard Entertainment", "Overwatch", @"C:\Program Files (x86)\Overwatch"), "Battle.net games are recognised from uninstall entries");
        check(!GameLibrary.IsStoreGameEntry(bnet, "Blizzard Entertainment", "Battle.net", @"C:\Program Files (x86)\Battle.net")
              && !GameLibrary.IsStoreGameEntry(bnet, "Blizzard Entertainment", "Overwatch", null)
              && !GameLibrary.IsStoreGameEntry(bnet, "Valve", "Overwatch", @"C:\x\y"), "The Battle.net launcher, entries without a folder and other publishers are not games");
        check(GameLibrary.IsStoreGameEntry(GameLibrary.StoreUninstallRule.Ea, "Electronic Arts", "EA SPORTS FC 26", @"C:\Program Files\EA Games\EA SPORTS FC 26")
              && !GameLibrary.IsStoreGameEntry(GameLibrary.StoreUninstallRule.Ea, "Electronic Arts", "EA app", @"C:\Program Files\Electronic Arts\EA Desktop")
              && !GameLibrary.IsStoreGameEntry(GameLibrary.StoreUninstallRule.Rockstar, "Rockstar Games", "Rockstar Games Launcher", @"C:\Program Files\Rockstar Games\Launcher")
              && GameLibrary.IsStoreGameEntry(GameLibrary.StoreUninstallRule.Rockstar, "Rockstar Games", "Grand Theft Auto V", @"C:\Program Files\Rockstar Games\Grand Theft Auto V"),
            "EA app and Rockstar games are told apart from their launchers");

        var gamingRoot = new byte[] { (byte)'R', (byte)'G', (byte)'B', (byte)'X', 1, 0, 0, 0 }.Concat(System.Text.Encoding.Unicode.GetBytes("XboxGames\0")).ToArray();
        check(GameLibrary.ParseGamingRoot(gamingRoot).SequenceEqual(new[] { "XboxGames" }), "Xbox .GamingRoot gives the games folder");
        check(GameLibrary.ParseGamingRoot(new byte[] { 1, 2, 3 }).Count == 0 && GameLibrary.ParseGamingRoot(null).Count == 0, "Invalid .GamingRoot gives nothing");
        const string config = "<?xml version=\"1.0\"?><Game configVersion=\"1\"><ExecutableList><Executable Name=\"gamelaunchhelper.exe\" Id=\"Game\"/></ExecutableList><ShellVisuals DefaultDisplayName=\"Forza Horizon 5\"/></Game>";
        check(GameLibrary.ParseMicrosoftGameConfig(config) == ("Forza Horizon 5", "gamelaunchhelper.exe"), "MicrosoftGame.config gives name and executable");
        check(GameLibrary.ParseMicrosoftGameConfig("<Game><ShellVisuals DefaultDisplayName=\"ms-resource:Name\"/></Game>") == (null, null)
              && GameLibrary.ParseMicrosoftGameConfig("<!DOCTYPE x [<!ENTITY a \"b\">]><Game/>") == (null, null), "Resource names and DTDs in MicrosoftGame.config are refused");
        var dedup = GameLibrary.Deduplicate(new[]
        {
            new LibGame { Store = "Steam", Id = "1", Name = "A", InstallDir = @"D:\Games\A" },
            new LibGame { Store = "EA app", Id = "2", Name = "A (EA)", InstallDir = @"d:\games\a\" },
            new LibGame { Store = "Riot Games", Id = "3", Name = "B", InstallDir = @"C:\Riot Games\B" },
        });
        check(dedup.Count == 2 && dedup[0].Store == "Steam", "Library keeps the first store when two report the same folder");
        check(new LibGame { Store = "Riot Games", Name = "VALORANT", InstallDir = @"C:\Riot Games\VALORANT\live" }.ToIdentity().Store == "Riot Games", "Library games convert to Game Mode identities");

        check(GameLibrary.ParseFuelExe("{\"Main\":{\"Command\":\"Game/Bin/game.exe\"}}") == @"Game\Bin\game.exe"
              && GameLibrary.ParseFuelExe("{\"Main\":{\"Command\":\"../evil.exe\"}}") == null
              && GameLibrary.ParseFuelExe("{\"Main\":{\"Command\":\"readme.txt\"}}") == null
              && GameLibrary.ParseFuelExe("{ broken") == null && GameLibrary.ParseFuelExe(null) == null,
            "Amazon fuel.json gives the relative launch exe, refusing traversal, non-exe and broken json");
        check(GameLibrary.IsLikelyGameExe("VALORANT-Win64-Shipping.exe") && GameLibrary.IsLikelyGameExe("ForzaHorizon5.exe")
              && !GameLibrary.IsLikelyGameExe("UnityCrashHandler64.exe") && !GameLibrary.IsLikelyGameExe("vc_redist.x64.exe")
              && !GameLibrary.IsLikelyGameExe("unins000.exe") && !GameLibrary.IsLikelyGameExe("EasyAntiCheat_Setup.exe")
              && !GameLibrary.IsLikelyGameExe("Launcher.exe") && !GameLibrary.IsLikelyGameExe(null),
            "A game exe is told apart from installers, redistributables, anti-cheat and launchers");
        const string valShip = @"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe";
        var valorantPackage = GameLibrary.PackageMembers(valShip,
            new[] { @"C:\Riot Games\VALORANT\live\VALORANT.exe", @"C:\Riot Games\VALORANT\live\UnrealCEFSubProcess.exe" },
            new[] { valShip, @"C:\Riot Games\VALORANT\live\Engine\Binaries\Win64\CrashReportClient-Win64-Shipping.exe" }, "VALORANT");
        var plainPackage = GameLibrary.PackageMembers(@"C:\Jogos\Celeste\Celeste.exe", new[] { @"C:\Jogos\Celeste\Celeste.exe", @"C:\Jogos\Celeste\Outro.exe" },
            Array.Empty<string>(), "Celeste");
        check(valorantPackage.SequenceEqual(new[] { valShip, @"C:\Riot Games\VALORANT\live\VALORANT.exe" }) &&
              plainPackage.SequenceEqual(new[] { @"C:\Jogos\Celeste\Celeste.exe" }),
            "Game package: VALORANT.exe (bootstrap) + VALORANT-Win64-Shipping.exe, never the crash reporter or helpers; a plain game stays one exe");
        PriorityChecks.Run(check, valorantPackage);
        var windowedProfile = TweakTestData.Desktop("Intel") with
        {
            WindowsBuild = 26100,
            GamePaths = new[] { valShip, @"C:\Riot Games\VALORANT\live\VALORANT.exe", @"C:\Riot Games\Riot Client\RiotClientServices.exe" },
        };
        var windowedTargets = TweakCatalog.All(windowedProfile).SelectMany(step => step.PlannedChanges()).Select(change => change.Target)
            .Where(target => target.Kind == ChangeKind.RegistryValue && target.Location.EndsWith(@"DirectX\UserGpuPreferences") && target.Name != "DirectXUserGlobalSettings")
            .Select(target => target.Name).ToArray();
        check(windowedTargets.SequenceEqual(new[] { valShip, @"C:\Riot Games\VALORANT\live\VALORANT.exe" }) &&
              TweakCatalog.MergeDirectXSettings("GpuPreference=2;SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable", "1") == "GpuPreference=2;SwapEffectUpgradeEnable=1;",
            "Step 2 turns on windowed-game optimizations for each game exe (never the Riot Client), keeping the GPU preference already there");
        check(GameLibrary.PickMainExe(new (string, long)[] { ("UnityCrashHandler64.exe", 999), ("Celeste.exe", 10), ("vcredist.exe", 50) }, "Celeste") == "Celeste.exe"
              && GameLibrary.PickMainExe(new (string, long)[] { (@"bin\game.exe", 100), (@"bin\big.exe", 500) }, "Unknown") == @"bin\big.exe"
              && GameLibrary.PickMainExe(new (string, long)[] { ("setup.exe", 100), ("unins000.exe", 200) }, "X") == null,
            "The main exe prefers a name match, else the largest, and nothing when only non-games remain");
    }

    /// <summary>Painel do Modo de Jogo (3 Dez 2026): passos que faltam, nomes e textos honestos.</summary>
    private static void PanelText(Action<bool, string> check)
    {
        static int Done(OptimizationStage stage) => GameModePanelText.UnlockSteps(stage).Count(s => s.Done);
        check(GameModePanelText.UnlockSteps(OptimizationStage.Prepare).Count == 3 && Done(OptimizationStage.Prepare) == 0 &&
              Done(OptimizationStage.AwaitingFirstRestart) == 1 && Done(OptimizationStage.Finish) == 1 &&
              Done(OptimizationStage.AwaitingSecondRestart) == 2 && Done(OptimizationStage.GameMode) == 3,
            "Painel do Modo de Jogo: cada estado marca os passos feitos na ordem (preparar, otimizar, reiniciar)");
        check(GameModePanelText.UnlockSteps(OptimizationStage.RestartUnconfirmed).Count == 0 &&
              GameModePanelText.UnlockSteps(OptimizationStage.ClockBehind).Count == 0,
            "Painel do Modo de Jogo: sem contagem confiável (reinício não confirmado, relógio atrasado) não inventa passos");
        check(GameModePanelText.NextStep(GameModePanelText.UnlockSteps(OptimizationStage.Finish)) == "Etapa 2 · Otimizar" &&
              GameModePanelText.NextStep(GameModePanelText.UnlockSteps(OptimizationStage.GameMode)) is null,
            "Painel do Modo de Jogo: o próximo passo é o primeiro que falta; tudo feito = nenhum");
        check(GameModePanelText.Names(new[] { "a", "b", "c", "d", "e", "f", "g" }) == "a, b, c, d, e +2" &&
              GameModePanelText.Names(Array.Empty<string>()) == "",
            "Painel do Modo de Jogo: até 5 nomes e +N");
        check(GameModePanelText.EstimatedMemory(0) is null && GameModePanelText.EstimatedMemory(512L * 1024 * 1024)!.Contains("cerca de") &&
              GameModePanelText.StillOpenResult(0) is null,
            "Painel do Modo de Jogo: memória dos programas fechados aparece como estimativa ('cerca de'); nada a mostrar = nada");
    }
}
