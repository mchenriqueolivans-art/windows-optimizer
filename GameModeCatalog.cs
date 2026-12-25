namespace HIDRA;

// Modo de Jogo — TODAS as listas ficam neste arquivo, como dados, para serem fáceis de revisar e ampliar.
//
// Formato de cada item (sempre sem ".exe", maiúsculas/minúsculas não importam):
//   "nome"            nome exato do processo
//   "nome*"           começa com
//   "*nome"           termina com
//   "*nome*"          contém
//   "nome@\pasta\"    nome exato E o caminho precisa conter o trecho (para nomes genéricos como "launcher")
//
// Regra de ouro: lista PROTEGIDA pode ser larga (errar aqui só deixa um programa aberto);
// lista FECHÁVEL precisa ser exata (errar aqui fecha o programa errado).

/// <summary>Um padrão de nome de processo, com trecho de caminho opcional.</summary>
public sealed class ProcPattern
{
    private readonly string _text;
    private readonly bool _startsOpen, _endsOpen;
    private readonly string? _pathFragment;

    private ProcPattern(string text, bool startsOpen, bool endsOpen, string? pathFragment)
    {
        _text = text; _startsOpen = startsOpen; _endsOpen = endsOpen; _pathFragment = pathFragment;
    }

    public static ProcPattern Parse(string raw)
    {
        string name = raw.Trim().ToLowerInvariant();
        string? fragment = null;
        int at = name.IndexOf('@');
        if (at >= 0) { fragment = name[(at + 1)..]; name = name[..at]; }
        bool startsOpen = name.StartsWith('*');
        if (startsOpen) name = name[1..];
        bool endsOpen = name.EndsWith('*');
        if (endsOpen) name = name[..^1];
        if (name.Length == 0) throw new ArgumentException("Padrão de processo vazio: " + raw, nameof(raw));
        return new ProcPattern(name, startsOpen, endsOpen, string.IsNullOrEmpty(fragment) ? null : fragment);
    }

    /// <param name="name">Nome já normalizado por <see cref="GameModeCatalog.Normalize"/>.</param>
    public bool Matches(string name, string? path)
    {
        bool nameOk = (_startsOpen, _endsOpen) switch
        {
            (false, false) => name == _text,
            (false, true) => name.StartsWith(_text, StringComparison.Ordinal),
            (true, false) => name.EndsWith(_text, StringComparison.Ordinal),
            _ => name.Contains(_text, StringComparison.Ordinal),
        };
        if (!nameOk) return false;
        return _pathFragment == null || (path != null && path.Contains(_pathFragment, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Lista nomeada de padrões.</summary>
public sealed class ProcList
{
    private readonly ProcPattern[] _patterns;
    public ProcList(params string[] patterns) => _patterns = patterns.Select(ProcPattern.Parse).ToArray();
    public bool Matches(string name, string? path) { foreach (var p in _patterns) if (p.Matches(name, path)) return true; return false; }
}

/// <summary>Grupo que nunca é tocado. Casa por nome OU por trecho de caminho.</summary>
public sealed record ProtectedGroup(string Id, string Label, ProcList Names, string[] PathFragments)
{
    public bool Matches(string name, string? path)
    {
        if (Names.Matches(name, path)) return true;
        if (path == null) return false;
        foreach (var f in PathFragments) if (path.Contains(f, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>Uma loja/launcher e tudo que precisa ficar aberto junto com um jogo dela.</summary>
public sealed record LauncherFamily(string Id, string Label)
{
    /// <summary>Processos do launcher (lista exata).</summary>
    public ProcList Processes { get; init; } = new();
    /// <summary>Valores de <see cref="GameIdentity.Store"/> que indicam esta família.</summary>
    public string[] Stores { get; init; } = Array.Empty<string>();
    /// <summary>Trechos do caminho do JOGO que indicam esta família.</summary>
    public string[] GamePathHints { get; init; } = Array.Empty<string>();
    /// <summary>Nomes de executável que, escolhidos como "jogo", indicam esta família.</summary>
    public ProcList GameExecutables { get; init; } = new();
    /// <summary>Processo principal e argumento de saída limpa, quando o launcher tem um.</summary>
    public (string Process, string Args)? GracefulExit { get; init; }
    /// <summary>Processo principal que só recebe o pedido na janela (WM_CLOSE) e nunca é forçado.</summary>
    public string? WindowCloseOnly { get; init; }
    /// <summary>Com esta família no jogo escolhido, todo Java fica aberto (Minecraft).</summary>
    public bool KeepsJava { get; init; }
    /// <summary>Com esta família no jogo escolhido, nenhuma máquina virtual é desligada (emulador Android usa o hipervisor).</summary>
    public bool KeepsHypervisor { get; init; }
}

/// <summary>Grupo que pode ser fechado. Casa só pela lista exata.</summary>
public sealed record ClosableGroup(string Id, string Label, ProcList Names)
{
    /// <summary>Só entra no plano quando a memória livre está baixa.</summary>
    public bool OnlyWhenLowMemory { get; init; }
}

/// <summary>Processo que pertence a um produto de virtualização: nunca é fechado direto.</summary>
public sealed record VmRule(VmProduct Product, ProcList Names)
{
    /// <summary>Falso para processos que existem mesmo sem máquina ligada (não contam como evidência).</summary>
    public bool IsEvidenceOfRunning { get; init; } = true;
}

public static class GameModeCatalog
{
    // =====================================================================================
    // 1. PROCESSOS DO WINDOWS — só existem de verdade dentro da pasta do Windows.
    //    Fora dela, o nome continua protegido (regra do impostor: não fechamos, sinalizamos).
    // =====================================================================================
    public static readonly ProcList WindowsCore = new(
        "system", "idle", "registry", "memory compression", "secure system", "system interrupts",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "fontdrvhost",
        "dwm", "sihost", "taskhostw", "explorer", "ctfmon", "conhost", "dllhost", "runtimebroker",
        "searchhost", "searchindexer", "searchapp", "searchprotocolhost", "searchfilterhost",
        "startmenuexperiencehost", "shellexperiencehost", "shellhost", "textinputhost", "applicationframehost",
        "spoolsv", "audiodg", "wudfhost", "dashost", "sppsvc", "smartscreen", "lockapp", "logonui", "userinit",
        "wmiprvse", "unsecapp", "taskmgr", "msiexec", "trustedinstaller", "tiworker", "mousocoreworker",
        "wlanext", "werfault", "wermgr", "backgroundtaskhost", "systemsettings", "useroobebroker", "consent",
        "rundll32", "securityhealthservice", "securityhealthsystray", "sgrmbroker", "vmcompute", "vmms",
        "winrshost", "dwminit", "taskeng", "mmc", "usoclient", "wuauclt", "musnotification*", "gamebarpresencewriter");

    // =====================================================================================
    // 2. PROTEGIDOS — nunca são fechados, com ou sem janela, com ou sem pouca memória.
    // =====================================================================================
    public static readonly ProtectedGroup[] Protected =
    {
        new("windows-apps", "Componente do Windows instalado fora da pasta do sistema",
            new ProcList(
                "widgets", "widgetservice", "gamebar", "gamebarftserver", "gameinputsvc", "gamingservices", "gamingservicesnet",
                "phoneexperiencehost", "crossdeviceresume", "crossdeviceservice", "microsoft.aad.brokerplugin",
                "windowspackagemanagerserver", "msedgewebview2", "openconsole", "storeexperiencehost", "winstore.app",
                "microsoft.cmdpal*", "inputapp", "windowsinternal.*", "microsoftsecurityapp", "secureassessmentbrowser"),
            Array.Empty<string>()),

        new("seguranca", "Segurança (antivírus e proteção)",
            new ProcList(
                "msmpeng", "nissrv", "mpcmdrun", "mpdefendercoreservice", "mssense", "sensendr", "msseces", "securityhealth*",
                "avp", "avpui", "ksde", "ksdeui", "kavtray",                                   // Kaspersky
                "avgsvc", "avgui", "avgtoolssvc", "avastsvc", "avastui", "aswidsagent", "aswtoolssvc", "wsc_proxy",
                "bdagent", "bdservicehost", "bdredline", "vsserv", "seccenter", "bdwtxag",       // Bitdefender
                "mbam", "mbamservice", "mbamtray", "mbambgnativemsg",                          // Malwarebytes
                "ekrn", "egui", "eguiproxy", "efwd",                                           // ESET
                "mcshield", "mfemms", "mfevtps", "mcuicnt", "mcapexe", "mcafee*", "mmsshost", "modulecoreservice",
                "nortonsecurity", "nortonui", "ns", "nswscsvc", "nllclientsvc", "norton*",
                "savservice", "savadminservice", "sophos*", "hmpalert", "wrsa",
                "cylancesvc", "cylanceui", "csfalconservice", "csfalconcontainer", "sentinelagent", "sentinelui",
                "fshoster*", "fsulprothoster", "psanhost", "psuaservice", "psuamain",
                "avguard", "avgnt", "avira*", "sentryeye",
                "360tray", "360sd", "zhudongfangyu", "zatray", "vsmon",
                "coreserviceshell", "pccntmon", "ntrtscan", "tmbmsrv", "tmlisten", "uiwatchdog",
                "cmdagent", "cis", "cistray", "cavwp", "dragon*agent",
                "glasswire", "gwctlsrv", "simplewall", "tinywall", "1password*", "bitwarden", "keepass*", "keepassxc"),
            new[]
            {
                @"\windows defender\", @"\windows defender advanced threat protection\", @"\kaspersky lab\", @"\avast software\",
                @"\avg\antivirus\", @"\bitdefender\", @"\malwarebytes\", @"\eset\", @"\mcafee\", @"\norton", @"\sophos\",
                @"\avira\", @"\trend micro\", @"\panda security\", @"\f-secure\", @"\webroot\", @"\comodo\", @"\crowdstrike\",
                @"\sentinelone\", @"\cylance\", @"\360\360safe\", @"\checkpoint\zonealarm\",
            }),

        new("anticheat", "Anti-cheat",
            new ProcList(
                "vgc", "vgtray", "vgm", "vgk", "vanguard*",                                     // Riot Vanguard
                "easyanticheat*", "eac_launcher", "start_protected_game", "eaanticheat*",        // EAC e EA AntiCheat
                "beservice*", "bedaisy", "battleye*", "belauncher",                              // BattlEye
                "faceit*", "esea*", "eseadriver*",                                               // FACEIT e ESEA
                "gamemon*", "gameguard*", "npggnt", "ggerror",                                   // nProtect GameGuard
                "xigncode*", "xcoronahost*", "xxd-0*", "xhunter*", "ucldr*",                    // XIGNCODE / Wellbia
                "sguard*", "sguardsvc*", "ace-tray", "ace-guard*", "anticheatexpert*",           // Tencent ACE
                "hoyokprotect*", "mhyprot*", "pnkbstra", "pnkbstrb", "blackcipher*", "nexonguard*",
                "atvi-randgrid*", "denuvo*", "uncheater*", "hackshield*", "ahnlab*", "mrac*", "equ8*", "vac*service",
                // Hidra AC: anti-cheat dos campeonatos BLACK HOLE (2026-12-02). Fechar ou congelar = "sem sinal" no painel.
                "hidraac"),
            new[]
            {
                @"\riot vanguard\", @"\easyanticheat", @"\battleye\", @"\faceit ac\", @"\faceit\", @"\gameguard\",
                @"\anticheatexpert\", @"\xigncode\", @"\punkbuster\", @"\ea anticheat\", @"\eaanticheat\", @"\esea\",
                @"\hidraac\", @"\hidra ac\",
            }),

        new("entrada", "Mouse, teclado, headset e controle",
            new ProcList(
                "lghub*", "lcore", "logioptions*", "logi*plugin*", "logitechg*", "lgs*", "logibolt", "logioverlay",
                "razer*", "rz*", "gamemanagerservice*", "cortexlauncherservice",
                "steelseries*", "sseoverlay*",
                "icue*", "corsair*", "cue*",
                "ngenuity*", "hyperx*", "roccat*", "swarm*", "glorious*", "wootility*", "wooting*", "zowie*",
                "redragon*", "cmportal*", "masterplus*", "hidhide*", "vigem*", "ds4windows", "dsx", "rewasd*",
                "joytokey", "x360ce*", "vjoy*", "antimicro*", "interception*", "xboxaccessories*", "controllercompanion",
                "wacom*", "wtablet*", "pentablet*", "huion*", "xp-pen*", "streamdeck*", "tobii*", "trackir*", "opentrack",
                "fanatec*", "thrustmaster*", "simhub*", "moza*", "simucube*", "g27*", "mousewithoutborders", "powertoys*",
                "autohotkey*", "x-mouse*", "xmousebuttoncontrol", "rawaccel*", "sharpkeys", "keytweak",
                // Marcas comuns no Brasil (dono, 14 Dez 2026): fechar o app do mouse faz o DPI voltar ao de fábrica.
                "atk*", "*attack*shark*", "attackshark*", "vxe*", "vgn*", "fantech*", "ajazz*", "pulsar*", "lamzu*",
                "darmoshark*", "mchose*", "machenike*", "rapoo*", "finalmouse*", "xtrfy*", "endgame*", "aula*", "motospeed*",
                "havit*", "onikuma*", "t-dagger*", "coolermaster*", "dareu*", "royalkludge*", "rk*keyboard*", "akko*", "epomaker*"),
            new[]
            {
                @"\lghub\", @"\logitech\", @"\logi\", @"\razer\", @"\steelseries\", @"\corsair\", @"\hyperx\", @"\roccat\",
                @"\wacom\", @"\tablet\wacom\", @"\elgato\", @"\ds4windows\", @"\rewasd\", @"\nefarius", @"\tobii\",
                @"\glorious", @"\wooting", @"\powertoys\", @"\autohotkey\",
                @"\attack shark", @"\attackshark", @"\atk", @"\vxe", @"\vgn", @"\redragon", @"\fantech", @"\ajazz", @"\pulsar", @"\lamzu",
            }),

        new("video", "Placa de vídeo (driver e serviços do fabricante)",
            new ProcList(
                "nvcontainer*", "nvdisplay.container*", "nvidia*", "nvsphelper*", "nvbackend", "nvtray", "nvxdsync", "nvvsvc",
                "nvtelemetry*", "nvoawrappercache", "nvprofileupdater*", "nvcplui",
                "amdrsserv", "amdrssrcext", "atiesrxx", "atieclxx", "amdow", "amdfendrsr", "cncmd", "rsservcmd",
                "amddvr", "amdnoisesuppression", "amdlogsr", "aurora*amd*", "adrenalin*",
                "igfx*", "intelgraphicssoftware*", "arccontrol*", "igcc*", "intelcphdcpsvc", "intelcphecisvc", "presentmon*"),
            new[] { @"\nvidia corporation\", @"\nvidia\", @"\amd\", @"\ati technologies\", @"\intel\" }),

        new("audio", "Áudio",
            new ProcList(
                "rtkaud*", "rtkngui*", "ravcpl*", "ravbg*", "rthdvcpl*", "nahimic*", "a-volute*", "sonicstudio*", "sonicradar*",
                "dolby*", "dax3api", "dax2api", "dtsapo*", "dts*", "waves*", "maxxaudio*", "soundblaster*", "creative.*", "sbx*",
                "voicemeeter*", "vbaudio*", "vbcable*", "equalizerapo*", "peace", "fxsound*", "krisp*", "wavelink*",
                "goxlr*", "focusrite*", "scarlett*", "asio*", "astro*commandcenter*", "jabra*", "senngaming*", "sennheiser*",
                "arctis*", "sonar*", "bose*", "elgato*", "eartrumpet", "soundswitch", "audiorelay*", "sndvol", "nvidia broadcast*"),
            new[] { @"\realtek\", @"\nahimic", @"\dolby\", @"\vb\voicemeeter\", @"\vb\cable", @"\fxsound\", @"\krisp\", @"\creative\" }),

        new("acessibilidade", "Acessibilidade",
            new ProcList(
                "narrator", "magnify", "osk", "tabtip", "voiceaccess", "livecaptions", "atbroker", "sethc", "utilman",
                "displayswitch", "eoaexperiences", "nvda*", "jfw", "jaws*", "fsreader*", "zt", "zoomtext*", "supernova*",
                "dragon*", "natspeak", "windoweyes*", "chsime", "chtime", "imejp*", "imebroker", "inputpersonalization",
                "speechruntime", "speechux*", "eyecontrol*", "colorveil", "f.lux", "flux"),
            new[] { @"\nvda\", @"\freedom scientific\", @"\ai squared\", @"\nuance\" }),

        new("remoto", "Acesso remoto e transmissão do jogo",
            new ProcList(
                "anydesk*", "teamviewer*", "tv_w32", "tv_x64", "parsec*", "rustdesk*", "remoting_host", "remoting_desktop",
                "sunshine*", "moonlight*", "steamlink*", "splashtop*", "sragent", "srservice", "rdpclip", "mstsc", "msrdc",
                "vncserver*", "winvnc*", "tvnserver*", "uvnc*", "ammyy*", "supremo*", "dwagent*", "dwrcs*", "logmein*",
                "gotoassist*", "quickassist", "msra", "nomachine*", "nxserver*", "virtualdesktop*", "alvr*", "oculus*", "ovr*",
                "vrserver", "vrmonitor", "vrcompositor", "vrdashboard", "steamvr*", "wmr*", "mixedreality*", "pimax*"),
            new[] { @"\anydesk", @"\teamviewer\", @"\parsec\", @"\rustdesk\", @"\sunshine\", @"\oculus\", @"\steamvr\" }),

        new("hardware", "Controle de hardware (ventoinhas, RGB, monitoramento)",
            new ProcList(
                "msiafterburner", "rtss", "rtsshooksloader*", "encoderserver*", "hwinfo*", "capframex*", "fancontrol",
                "speedfan", "argusmonitor*", "nzxt cam", "cam_helper*", "kraken*", "lian*li*", "l-connect*", "openrgb*",
                "signalrgb*", "armoury*", "asus*", "aura*", "lightingservice", "roglive*", "rog live*", "aac*", "aisuite*", "dipawaymode",
                "msi.*", "msi center*", "msicenter*", "dragoncenter*", "mysticlight*", "ledkeeper*", "dcv2", "mbledsvc*",
                "gigabyte*", "rgbfusion*", "siv", "gcc", "easytune*", "asrock*", "polychrome*", "a-tuning*",
                "thermaltake*", "ttrgb*", "coolermaster*", "nzxt*", "deepcool*", "aquasuite*", "ryzenmaster*", "amdryzenmaster*",
                "xtu*", "intel*extreme*", "throttlestop", "quickcpu*", "processlasso*", "bitsum*", "parkcontrol*",
                "hwmonitor*", "coretemp", "cpuid*", "openhardwaremonitor", "librehardwaremonitor", "aida64*", "apcupsd*",
                "powerchute*", "displayfusion*", "lgonscreencontrol*", "onscreen control*", "dell*display*", "ddm*", "monitorian",
                "twinkletray*", "lenovo*", "legion*", "vantage*", "omen*", "hp*command*", "predatorsense*", "nitrosense*",
                "acer*", "alienware*", "awcc*", "dell*", "samsung*magician*", "wd*dashboard*", "crystaldisk*"),
            new[]
            {
                @"\msi afterburner\", @"\rivatuner statistics server\", @"\asus\", @"\msi\", @"\gigabyte\", @"\asrock\",
                @"\nzxt", @"\openrgb\", @"\signalrgb\", @"\hwinfo", @"\lenovo\", @"\alienware\", @"\dell\", @"\hp\", @"\acer\",
                @"\fancontrol\", @"\process lasso\",
            }),

        new("rede", "Rede, VPN e redutores de ping",
            new ProcList(
                "exitlag*", "noping*", "wtfast*", "haste*", "mudfish*", "gearup*", "lagofast*", "pingzapper*", "outfox*",
                "killernetwork*", "killercontrol*", "killeranalytics*", "killer*service*", "rivet*", "cfosspeed*", "netlimiter*", "nlsvc", "nlclientapp",
                "openvpn*", "wireguard*", "tailscale*", "zerotier*", "hamachi*", "radmin*vpn*", "rvcontrolsvc", "rvrvpngui",
                "nordvpn*", "expressvpn*", "surfshark*", "protonvpn*", "cyberghost*", "mullvad*", "windscribe*", "pia-client", "pia-service", "pia_*",
                "privateinternetaccess*", "tunnelbear*", "hotspotshield*", "warp-svc", "cloudflare warp", "cloudflared",
                "forticlient*", "fortitray", "fortisslvpn*", "vpnui", "vpnagent", "globalprotect*", "pangp*", "anyconnect*",
                "softether*", "vpnclient*", "connectify*", "dnscrypt*", "adguard*", "pi-hole*", "simplednscrypt*", "nextdns*"),
            new[] { @"\exitlag\", @"\noping\", @"\wtfast\", @"\openvpn\", @"\wireguard\", @"\tailscale\", @"\cloudflare warp\", @"\killer" }),

        new("voz", "Voz em grupo (TeamSpeak e Mumble)",
            new ProcList("ts3client*", "teamspeak*", "mumble*"),
            new[] { @"\teamspeak", @"\mumble\" }),

        new("instalacao", "Instalação, atualização de firmware e gravação em andamento",
            new ProcList(
                "setup*", "install*", "unins*", "*installer*", "*setup", "dism", "dismhost", "wusa", "winget", "choco",
                "vs_installer*", "vs_setup*", "vs_bootstrapper*", "msixbundle*", "appinstaller*", "sfc", "chkdsk", "defrag",
                "diskpart", "robocopy", "*flash*", "*firmware*", "afuwin*", "rufus*", "balenaetcher", "win32diskimager",
                "imgburn", "nero*", "macrium*", "reflect*", "acronis*", "trueimage*", "veeam*", "clonezilla*", "aomei*",
                "easeus*", "minitool*", "recuva*", "testdisk*", "photorec*", "memtest*", "occt*", "prime95*"),
            Array.Empty<string>()),
    };

    // =====================================================================================
    // 3. FAMÍLIAS DE LAUNCHER — o que fica aberto junto com o jogo escolhido.
    //    O launcher de OUTRA família é fechado. Anti-cheat nunca é fechado (lista acima).
    // =====================================================================================
    public static readonly LauncherFamily[] Families =
    {
        new("steam", "Steam")
        {
            Processes = new("steam", "steamwebhelper", "steamservice", "gameoverlayui", "gameoverlayui64", "steamerrorreporter", "steamerrorreporter64", "streaming_client"),
            Stores = new[] { "Steam" },
            GamePathHints = new[] { @"\steamapps\common\" },
            // Sem "steam.exe -shutdown": o app é elevado e a pasta da Steam é gravável por qualquer usuário (SEGURANCA I3).
            WindowCloseOnly = "steam",
        },
        new("epic", "Epic Games (com Epic Online Services)")
        {
            Processes = new("epicgameslauncher", "epicwebhelper", "epiconlineservicesuserhelper", "epiconlineserviceshost",
                "epiconlineservicesuihelper", "eosoverlayrenderer-win64-shipping", "eosoverlayrenderer-win32-shipping",
                @"unrealcefsubprocess@\epic games\launcher\", @"crashreportclient@\epic games\launcher\"),
            Stores = new[] { "Epic Games", "Epic" },
            GamePathHints = new[] { @"\epic games\" },
        },
        new("riot", "Riot Client (com Vanguard)")
        {
            Processes = new("riotclientservices", "riotclientux", "riotclientuxrender", "riotclientcrashhandler", "riot client",
                "leagueclient", "leagueclientux", "leagueclientuxrender", "leaguecrashhandler", "leaguecrashhandler64"),
            Stores = new[] { "Riot Games", "Riot" },
            GamePathHints = new[] { @"\riot games\" },
            GameExecutables = new("valorant", "valorant-win64-shipping", "league of legends", "lor", "2xko*"),
        },
        new("battlenet", "Battle.net")
        {
            Processes = new("battle.net", "battle.net helper", @"agent@\battle.net\", @"blizzarderror@\battle.net\", "blizzardbrowser"),
            Stores = new[] { "Battle.net", "Blizzard" },
            GamePathHints = new[] { @"\battle.net\", @"\blizzard" },
        },
        new("ea", "EA app")
        {
            Processes = new("eadesktop", "ealauncher", "eabackgroundservice", "ealocalhostsvc", "eaconnect_microsoft", "eacefsubprocess",
                "eaerrorreporter", "eagep", "origin", "originwebhelperservice", "originclientservice", "originthinsetupinternal", "link2ea"),
            Stores = new[] { "EA app", "EA", "Origin" },
            GamePathHints = new[] { @"\ea games\", @"\origin games\", @"\electronic arts\" },
        },
        new("ubisoft", "Ubisoft Connect")
        {
            Processes = new("upc", "ubisoftconnect", "uplaywebcore", "ubisoftgamelauncher", "ubisoftgamelauncher64", "uplayservice", "ubisoftextension", "uplaycrashreporter"),
            Stores = new[] { "Ubisoft Connect", "Ubisoft" },
            GamePathHints = new[] { @"\ubisoft game launcher\", @"\ubisoft\" },
        },
        new("rockstar", "Rockstar Games Launcher")
        {
            Processes = new(@"launcher@\rockstar games\", @"launcherpatcher@\rockstar games\", "rockstarservice", "rockstarerrorhandler",
                "rockstarsteamhelper", "socialclubhelper", "socialclub*"),
            Stores = new[] { "Rockstar Games", "Rockstar" },
            GamePathHints = new[] { @"\rockstar games\" },
        },
        new("gog", "GOG Galaxy")
        {
            Processes = new("galaxyclient", "galaxyclient helper", "galaxyclientservice", "galaxycommunication", "gog galaxy notifications renderer", "galaxyoverlay"),
            Stores = new[] { "GOG" },
            GamePathHints = new[] { @"\gog galaxy\games\", @"\gog games\" },
        },
        new("xbox", "Xbox (Microsoft Store)")
        {
            Processes = new("xboxpcapp", "xboxpcappft", "xboxpctray", "xboxappservices", "gamingservicesui", "gamelaunchhelper"),
            Stores = new[] { "Xbox", "Microsoft Store" },
            GamePathHints = new[] { @"\xboxgames\", @"\windowsapps\" },
            GameExecutables = new("minecraft.windows"),
        },
        new("minecraft", "Minecraft (com o Java dele)")
        {
            Processes = new("minecraftlauncher", "minecraft", "tlauncher*", "prismlauncher", "polymc", "multimc", "curseforge", "overwolf",
                "lunar client", "badlion client", "atlauncher", "gdlauncher*", "modrinth app", "feather launcher", "sklauncher*", "technic*launcher*"),
            Stores = new[] { "Minecraft" },
            GamePathHints = new[] { @"\.minecraft", @"\minecraft" },
            GameExecutables = new("javaw", "java", "minecraft", "minecraftlauncher", "minecraft.windows"),
            KeepsJava = true,
        },
        new("emulador", "Emulador Android (com o hipervisor)")
        {
            Processes = new("hd-player", "hd-agent", "hd-multiinstancemanager", "hd-logcollector", "bluestacks*", "bstksvc", "bstkvmmgr",
                "dnplayer", "ldplayer*", "dnmultiplayer*", "ldvboxsvc", "ldvboxheadless", "ld9boxsvc", "ld9boxheadless",
                "nox", "noxvmhandle", "noxvmsvc", "nox_adb", "multiplayermanager",
                "memu", "memuheadless", "memusvc", "memuconsole",
                "mumuplayer", "mumunxmain", "mumunxdevice", "mumuvmmheadless", "mumuvmmsvc", "nemuplayer", "nemuheadless", "nemusvc",
                "crosvm", "google play games*", "gpgservice", "wsaclient", "wsaservice", "wsacrashuploader",
                "androidemulatorex", "androidemulatoren", "aow_exe", "appmarket", "gameloop*", "msiappplayer*", "smartgaga*"),
            Stores = new[] { "Emulador" },
            GamePathHints = new[] { @"\bluestacks", @"\ldplayer", @"\nox\", @"\memu\", @"\mumu", @"\google\play games\", @"\txgameassistant\" },
            GameExecutables = new("hd-player", "bluestacks*", "dnplayer", "ldplayer*", "nox", "memu", "mumuplayer", "mumunxmain", "nemuplayer",
                "crosvm", "google play games*", "wsaclient", "androidemulatorex", "androidemulatoren", "gameloop*", "msiappplayer*", "smartgaga*"),
            KeepsHypervisor = true,
        },
        new("hoyoplay", "HoYoPlay")
        {
            Processes = new("hyp", "hoyoplay*", @"launcher@\hoyoplay\", @"launcher@\genshin impact\", @"launcher@\star rail\", @"launcher@\zenlesszonezero"),
            Stores = new[] { "HoYoPlay" },
            GamePathHints = new[] { @"\hoyoplay\", @"\genshin impact", @"\star rail", @"\zenlesszonezero" },
        },
        new("elrush", "El Rush")
        {
            Processes = new("el rush launcher"),
            Stores = new[] { "El Rush" },
            GamePathHints = new[] { @"\el rush\" },
        },
        new("roblox", "Roblox")
        {
            Processes = new("robloxplayerlauncher", "robloxplayerinstaller", "roblox", "bloxstrap", "fishstrap"),
            Stores = new[] { "Roblox" },
            GamePathHints = new[] { @"\roblox\" },
        },
        new("fivem", "FiveM")
        {
            Processes = new("fivem", "fivem_chromebrowser", "fivem_rocksrarlauncher", "fivem_steamchild", "fivem_dumpserver"),
            Stores = new[] { "FiveM" },
            GamePathHints = new[] { @"\fivem\" },
        },
        new("outros", "Outros launchers")
        {
            Processes = new("itch", "amazon games", "amazon games ui", "wgc", "wgc_renderer", "garena", "gxxsvc", "bsglauncher",
                "playnite.desktopapp", "playnite.fullscreenapp", "heroic", "legendary", "gamecenter", "vkplay*", "nexon_launcher", "nexon_runtime",
                "plariumplay*", "glyphclient*", "pso2launcher", "gfclient", "hirezlauncherui", "indiegalaclient",
                "bethesda.net_launcher", "bethesdanetlauncher", "paradox launcher", "gamejolt", "wegame", "wegameapp"),
            Stores = new[] { "itch.io", "Amazon Games", "Wargaming" },
        },
    };

    // =====================================================================================
    // 4. FECHÁVEIS — fora o launcher e o jogo de outra família, só o que está aqui é fechado sem janela.
    // =====================================================================================
    public static readonly ClosableGroup[] Closable =
    {
        // Dono, 14 Dez 2026: o AMD Software fica tentando controlar os jogos em segundo plano. Só a janela/bandeja;
        // as configurações gráficas continuam valendo (quem aplica é o driver).
        new("amd-software", "AMD Software (janela e bandeja)", new ProcList("radeonsoftware")),
        new("atualizador", "Atualizador",
            new ProcList(
                "googleupdate", "googleupdater", "googlecrashhandler", "googlecrashhandler64", "microsoftedgeupdate", "braveupdate",
                "opera_autoupdate", "operagxupdate*", "vivaldi_update*", "firefox*updater", @"maintenanceservice@\mozilla",
                "onedrivestandaloneupdater", "onedrive.sync.service", "adobearm", "adobearmhelper", "adobegcclient", "adobeupdate*",
                "adobe*updater*", "acrotray", "ccxprocess", "jusched", "jucheck", "jaureg", "dropboxupdate", "ituneshelper",
                "software_reporter_tool", "zoomautoupdater", "teamsupdater", "msteamsupdate", "ccupdate", "ccleaner*monitor*",
                "iobit*updater*", "spotifymigrator", "epicgamesupdatelauncher", "battle.net update agent")),

        new("dev", "Ferramenta de programação",
            new ProcList(
                "node", "nodejs", "nodemon", "deno", "bun", "npm", "pnpm", "yarn",
                "python", "pythonw", "python3", "python3.*", "py", "pyw", "ipython", "jupyter*", "conda", "uvicorn", "gunicorn",
                "java", "javaw", "javaws", "kotlin*daemon*", "gradle*", "ruby", "rubyw", "php", "php-cgi", "perl", "lua", "luajit",
                "dotnet", "msbuild", "vbcscompiler", "servicehub.*", "perfwatson2", "adb",
                "esbuild", "rust-analyzer", "gopls", "clangd", "tsserver", "omnisharp*", "language_server*", "copilot-agent*",
                "watchman", "webpack*", "vite", "ngrok", "localtunnel*", "live-server", "http-server", "browsersync")),

        new("vm-frontend", "Tela de máquina virtual",
            new ProcList("virtualbox", "vmware", "vmplayer", "vmware-tray", "vmware-unity-helper", "vmconnect", "virt-manager", "qemu-gui*", "sandboxie*control", "sbiectrl")),

        new("comunicador", "Bate-papo e voz (fora de chamada)",
            // O Discord só chega aqui quando o detector respondeu "não está em chamada".
            new ProcList("discord", "discordptb", "discordcanary", "discorddevelopment")),

        new("navegador", "Outro navegador (não é o principal)",
            new ProcList("chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "chromium", "waterfox", "librewolf",
                "zen", "arc", "thorium", "yandex", "iexplore", "floorp", "duckduckgo", "maxthon", "seamonkey")),

        // Só entra no plano com pouca memória livre.
        new("segundo-plano", "Programa de segundo plano",
            new ProcList(
                "onedrive", "dropbox", "googledrivefs", "megasync", "pcloud", "boxsync", "icloud", "iclouddrive", "icloudservices", "nextcloud", "syncthing",
                "spotify", "deezer", "tidal", "applemusic", "itunes", "amazon music", "youtube music",
                "teams", "ms-teams", "msteams", "slack", "skype", "skypeapp", "telegram", "whatsapp", "signal", "zoom", "webexmta", "viber",
                "creative cloud", "adobe desktop service", "coresync", "adobeipcbroker", "adobenotificationclient", "adobecollabsync",
                "cortana", "yourphone", "wallpaper32", "wallpaper64", "lively", "rainmeter",
                "evernote", "notion", "obsidian", "todoist", "grammarly", "grammarly.desktop", "copilot", "m365copilot",
                "overwolfbrowser", "overwolfhelper", "overwolfhelper64", "medal", "medalencoder"))
        {
            OnlyWhenLowMemory = true,
        },
    };

    // =====================================================================================
    // 5. MÁQUINAS VIRTUAIS — nunca fechadas direto; o produto é desligado de forma limpa.
    // =====================================================================================
    public static readonly VmRule[] VirtualMachines =
    {
        new(VmProduct.DockerDesktop, new ProcList("docker desktop", "com.docker.backend", "com.docker.build", "com.docker.dev-envs", "com.docker.extensions",
            "dockerd", "docker-proxy", "vpnkit", "docker-desktop-*")),
        new(VmProduct.DockerDesktop, new ProcList("com.docker.service", "docker", "docker-compose", "docker-credential-*")) { IsEvidenceOfRunning = false },
        new(VmProduct.VirtualBox, new ProcList("virtualboxvm", "vboxheadless", "vboxnethdcp", "vboxnetdhcp", "vboxnetnat")),
        new(VmProduct.VirtualBox, new ProcList("vboxsvc", "vboxsds", "vboxmanage", "vboxtray")) { IsEvidenceOfRunning = false },
        new(VmProduct.VMware, new ProcList("vmware-vmx", "vmware-vmx-debug", "vmware-vmx-stats")),
        new(VmProduct.VMware, new ProcList("vmware-authd", "vmnat", "vmnetdhcp", "vmware-usbarbitrator*", "vmware-hostd", "vmrun")) { IsEvidenceOfRunning = false },
        new(VmProduct.Wsl, new ProcList("vmmemwsl", "wslhost", "wslrelay", "wsl", "wslg", @"bash@\windows\system32\")),
        new(VmProduct.Wsl, new ProcList("wslservice")) { IsEvidenceOfRunning = false },
        // vmmem e vmwp aparecem para WSL antigo, Hyper-V, Sandbox e Docker: o controlador confere qual produto está de fato ligado.
        new(VmProduct.HyperV, new ProcList("vmwp", "vmmem")),
    };

    /// <summary>Produtos a consultar quando só há evidência genérica (vmmem/vmwp).</summary>
    public static readonly VmProduct[] GenericVmEvidenceProducts = { VmProduct.HyperV, VmProduct.Wsl };

    /// <summary>Ordem de desligamento: Docker antes do WSL, porque o Docker Desktop roda sobre o WSL.</summary>
    public static readonly VmProduct[] VmShutdownOrder = { VmProduct.DockerDesktop, VmProduct.VirtualBox, VmProduct.VMware, VmProduct.HyperV, VmProduct.Wsl };

    // =====================================================================================
    // 6. PROGRAMAS COM REGRA PRÓPRIA
    // =====================================================================================
    public static readonly ProcList Discord = new("discord", "discordptb", "discordcanary", "discorddevelopment");
    public static readonly ProcList Obs = new("obs64", "obs32", "obs", "streamlabs obs", "streamlabs desktop", "obs-ffmpeg-mux", "obs-browser-page", "obs-amf-test", "obs-nvenc-test", "obs-qsv-test");
    /// <summary>Processo principal do OBS (os outros são auxiliares dele).</summary>
    public static readonly ProcList ObsMain = new("obs64", "obs32", "obs", "streamlabs obs", "streamlabs desktop");
    public static readonly ProcList ObsRecordingHelper = new("obs-ffmpeg-mux");
    public static readonly ProcList Java = new("java", "javaw", "javaws");

    /// <summary>Comunicadores com chamada de voz (fora o Discord): ficam abertos em chamada ou com estado desconhecido.</summary>
    public static readonly ProcList Communicators = new("teams", "ms-teams", "msteams", "zoom", "skype", "skypeapp", "whatsapp", "telegram",
        "signal", "slack");

    /// <summary>
    /// Atualizadores que podem estar no meio de uma atualização (Discord/Slack/Teams pelo Squirrel, Driver Booster):
    /// com janela só recebem o pedido de fechar; sem janela ficam abertos. Nunca são forçados.
    /// </summary>
    public static readonly ProcList NeverForcedUpdaters = new("squirrel", "update", "driverbooster*");

    /// <summary>Janelas onde a pessoa acompanha um terminal (uma ferramenta de programação filha delas fica aberta).</summary>
    public static readonly ProcList ConsoleHosts = new("conhost", "openconsole", "windowsterminal", "wt");

    /// <summary>Abaixo disto de memória livre, o grupo "segundo-plano" entra no plano.</summary>
    public const long LowMemoryFreeBytes = 4L * 1024 * 1024 * 1024;
    public const int LowMemoryFreePercent = 25;

    public static string VmLabel(VmProduct product) => product switch
    {
        VmProduct.DockerDesktop => "Docker Desktop",
        VmProduct.VirtualBox => "VirtualBox",
        VmProduct.VMware => "VMware",
        VmProduct.HyperV => "Hyper-V",
        VmProduct.Wsl => "WSL",
        _ => product.ToString(),
    };

    // ---------------- Funções puras de apoio ----------------

    /// <summary>Nome comparável: minúsculas, sem espaços nas pontas e sem ".exe".</summary>
    public static string Normalize(string? name)
    {
        string n = (name ?? "").Trim().ToLowerInvariant();
        return n.EndsWith(".exe", StringComparison.Ordinal) ? n[..^4] : n;
    }

    /// <summary>Nome do arquivo de um caminho, já normalizado. Não usa o disco.</summary>
    public static string FileNameOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string p = path.Trim().TrimEnd('\\', '/');
        int cut = p.LastIndexOfAny(new[] { '\\', '/' });
        return Normalize(cut >= 0 ? p[(cut + 1)..] : p);
    }

    /// <summary>Caminho comparável: barras invertidas, sem prefixo \\?\, sem barra final.</summary>
    public static string CleanPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string p = path.Trim().Trim('"').Replace('/', '\\');
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
        return p.TrimEnd('\\');
    }

    public static bool SamePath(string? a, string? b)
    {
        string x = CleanPath(a), y = CleanPath(b);
        return x.Length > 0 && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsUnder(string? path, string? directory)
    {
        string p = CleanPath(path), d = CleanPath(directory);
        return p.Length > 0 && d.Length > 0 && p.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Uma pasta de jogo só serve para FECHAR outros programas se for específica: pelo menos dois níveis
    /// abaixo da raiz e fora das pastas do sistema. "C:\", "C:\Jogos" e "C:\Program Files" não servem.
    /// </summary>
    public static bool IsSpecificGameDirectory(string? directory)
    {
        string d = CleanPath(directory);
        if (d.Length < 4 || d[1] != ':' || d[2] != '\\') return false;
        string[] parts = d[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        string first = parts[0].ToLowerInvariant();
        if (first is "windows" or "programdata" or "$recycle.bin" or "system volume information") return false;
        if (first is "program files" or "program files (x86)" or "users") return parts.Length >= (first == "users" ? 4 : 3);
        return true;
    }

    public static bool IsLowMemory(long totalBytes, long freeBytes)
    {
        if (totalBytes <= 0 || freeBytes < 0 || freeBytes > totalBytes) return false; // leitura inválida não amplia nada
        return freeBytes < LowMemoryFreeBytes || freeBytes * 100 / totalBytes < LowMemoryFreePercent;
    }

    public static ProtectedGroup? ProtectedGroupOf(string name, string? path)
    {
        // A janela/bandeja do AMD Software fica de fora da proteção do vídeo (dono, 14 Dez 2026): ela fica vigiando os
        // jogos em segundo plano. Os serviços do driver (amdrsserv, atiesrxx, atieclxx...) continuam protegidos.
        if (name == "radeonsoftware") return null;
        foreach (var g in Protected) if (g.Matches(name, path)) return g;
        return null;
    }

    public static LauncherFamily? FamilyOfProcess(string name, string? path)
    {
        foreach (var f in Families) if (f.Processes.Matches(name, path)) return f;
        return null;
    }

    public static ClosableGroup? ClosableGroupOf(string name, string? path, bool lowMemory)
    {
        foreach (var g in Closable)
        {
            if (g.OnlyWhenLowMemory && !lowMemory) continue;
            if (g.Names.Matches(name, path)) return g;
        }
        return null;
    }

    public static VmRule? VmRuleOf(string name, string? path)
    {
        foreach (var r in VirtualMachines) if (r.Names.Matches(name, path)) return r;
        return null;
    }

    /// <summary>
    /// Famílias que precisam ficar abertas com este jogo: pela loja, pelo caminho, pelo nome do executável
    /// e pela lista de jogos conhecidos. Conjunto vazio = não foi possível saber (o planejador então mantém todos os launchers).
    /// </summary>
    public static IReadOnlyList<LauncherFamily> FamiliesFor(GameIdentity? game)
    {
        var found = new List<LauncherFamily>();
        if (game == null) return found;
        void Add(LauncherFamily f) { if (!found.Contains(f)) found.Add(f); }

        string exeName = FileNameOf(game.ExePath);
        string exePath = CleanPath(game.ExePath);
        string dir = CleanPath(game.InstallDir);
        foreach (var f in Families)
        {
            if (f.Stores.Any(s => string.Equals(s, game.Store?.Trim(), StringComparison.OrdinalIgnoreCase))) Add(f);
            if (f.GamePathHints.Any(h => (exePath + "\\").Contains(h, StringComparison.OrdinalIgnoreCase) || (dir + "\\").Contains(h, StringComparison.OrdinalIgnoreCase))) Add(f);
            if (exeName.Length > 0 && (f.GameExecutables.Matches(exeName, exePath) || f.Processes.Matches(exeName, exePath))) Add(f);
        }
        if (exeName.Length > 0 && KnownGames.Find(exeName) is { } known)
            foreach (var id in known.Families)
                if (Families.FirstOrDefault(f => f.Id == id) is { } f) Add(f);
        return found;
    }
}
