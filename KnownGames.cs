namespace HIDRA;

/// <summary>Executável de jogo conhecido, para reconhecer um jogo aberto que nenhuma loja informou.</summary>
/// <param name="Exe">Nome do executável, sem ".exe".</param>
/// <param name="Families">Launchers que este jogo exige além da loja onde foi comprado (ids de <see cref="GameModeCatalog.Families"/>).</param>
/// <param name="Ambiguous">Nome genérico demais: sozinho não prova que é um jogo e nunca basta para fechar um processo sem janela.</param>
public sealed record KnownGame(string Exe, string Title, string[] Families, bool Ambiguous = false);

/// <summary>
/// Lista de executáveis de jogos. Os nomes da primeira parte vieram da lista de prioridade por executável (IFEO)
/// de um script de terceiros lido só como texto; os títulos e a segunda parte são conhecimento geral.
/// </summary>
public static class KnownGames
{
    private static KnownGame G(string exe, string title, params string[] families) => new(exe, title, families);
    private static KnownGame Amb(string exe, string title, params string[] families) => new(exe, title, families, Ambiguous: true);

    public static readonly KnownGame[] All =
    {
        // ---- nomes da lista IFEO ----
        G("7DaysToDie", "7 Days to Die"),
        G("AC2-Win64-Shipping", "Assetto Corsa Competizione"),
        Amb("acs", "Assetto Corsa"),
        G("amtrucks", "American Truck Simulator"),
        G("ArkAscended", "ARK: Survival Ascended"),
        G("b1-Win64-Shipping", "Black Myth: Wukong"),
        G("BeamNG.drive.x64", "BeamNG.drive"),
        G("BF2042", "Battlefield 2042", "ea"),
        G("bf4", "Battlefield 4", "ea"),
        G("bf6", "Battlefield 6", "ea"),
        G("bg3", "Baldur's Gate 3"),
        G("bg3_dx11", "Baldur's Gate 3"),
        G("BloodStrike", "Blood Strike"),
        G("Brawlhalla", "Brawlhalla"),
        G("Chivalry2-Win64-Shipping", "Chivalry 2"),
        Amb("Client-Win64-Shipping", "Wuthering Waves"),
        Amb("cod", "Call of Duty"),
        G("crossfire", "CrossFire"),
        G("cs2", "Counter-Strike 2", "steam"),
        G("Cult Of The Lamb", "Cult of the Lamb"),
        G("Cuphead", "Cuphead"),
        G("Cyberpunk2077", "Cyberpunk 2077"),
        G("DarkSoulsIII", "Dark Souls III"),
        G("DaysGone", "Days Gone"),
        G("DayZ_x64", "DayZ"),
        G("DeadByDaylight-Win64-Shipping", "Dead by Daylight"),
        G("deadlock", "Deadlock", "steam"),
        G("DeathStranding", "Death Stranding"),
        G("DeltaForceClient-Win64-Shipping", "Delta Force"),
        G("Diablo IV", "Diablo IV", "battlenet"),
        Amb("Discovery", "THE FINALS"),
        G("DOOMEternalx64vk", "DOOM Eternal"),
        G("DOOMTheDarkAges", "DOOM: The Dark Ages"),
        G("dota2", "Dota 2", "steam"),
        Amb("ds", "Death Stranding"),
        G("DyingLightGame", "Dying Light"),
        G("DyingLightGame_TheBeast_x64_rwdi", "Dying Light: The Beast"),
        G("DyingLightGame_x64_rwdi", "Dying Light 2"),
        G("eFootball", "eFootball"),
        G("eldenring", "ELDEN RING"),
        G("El Rush", "El Rush", "elrush"),
        G("EscapeFromTarkov", "Escape from Tarkov", "outros"),
        G("eurotrucks", "Euro Truck Simulator"),
        G("eurotrucks2", "Euro Truck Simulator 2"),
        G("F1_25", "F1 25", "ea"),
        G("FarmingSimulator2022Game", "Farming Simulator 22"),
        G("FarmingSimulator2025Game", "Farming Simulator 25"),
        G("FC26", "EA SPORTS FC 26", "ea"),
        G("ffxiv", "FINAL FANTASY XIV"),
        G("ffxiv_dx11", "FINAL FANTASY XIV"),
        G("FiveM_b3095_GTAProcess", "FiveM", "fivem", "rockstar"),
        G("FiveM_b3258_GTAProcess", "FiveM", "fivem", "rockstar"),
        G("FortniteClient-Win64-Shipping", "Fortnite", "epic"),
        G("ForzaHorizon4", "Forza Horizon 4"),
        G("ForzaHorizon5", "Forza Horizon 5"),
        Amb("Game", "Jogo (executável genérico)"),
        G("GenshinImpact", "Genshin Impact", "hoyoplay"),
        G("GhostOfTsushima", "Ghost of Tsushima"),
        G("GoW", "God of War"),
        G("GoWR", "God of War Ragnarök"),
        G("GTA5", "Grand Theft Auto V", "rockstar"),
        G("GTA5_Enhanced", "Grand Theft Auto V Enhanced", "rockstar"),
        G("gta_sa", "Grand Theft Auto: San Andreas"),
        G("HD-Player", "BlueStacks", "emulador"),
        G("helldivers2", "HELLDIVERS 2"),
        Amb("hl2", "Half-Life 2 (Source)"),
        G("HLL-Win64-Shipping", "Hell Let Loose"),
        G("HogwartsLegacy", "Hogwarts Legacy"),
        G("hollow_knight", "Hollow Knight"),
        G("Hytale", "Hytale"),
        Amb("javaw", "Minecraft (Java)", "minecraft"),
        G("League of Legends", "League of Legends", "riot"),
        G("left4dead", "Left 4 Dead"),
        G("left4dead2", "Left 4 Dead 2"),
        G("Lethal Company", "Lethal Company"),
        G("LOP-Win64-Shipping", "Lies of P"),
        G("Marvel-Win64-Shipping", "Marvel Rivals"),
        G("MecchaChameleon", "MecchaChameleon"),
        G("MetroExodus", "Metro Exodus"),
        G("Minecraft.Windows", "Minecraft (Bedrock)", "xbox"),
        G("MonsterHunterWilds", "Monster Hunter Wilds"),
        G("MonsterHunterWorld", "Monster Hunter: World"),
        G("Multi Theft Auto", "Multi Theft Auto"),
        G("mysummercar", "My Summer Car"),
        G("NMS", "No Man's Sky"),
        G("OakGame-Win64-Shipping", "Borderlands 3"),
        G("Obscure-Win64-Shipping", "Obscure"),
        G("Overwatch", "Overwatch 2", "battlenet"),
        G("Palworld-Win64-Shipping", "Palworld"),
        G("PathOfExileSteam", "Path of Exile"),
        G("PathOfExile_x64", "Path of Exile"),
        Amb("PB", "Point Blank"),
        G("PES2017", "PES 2017"),
        G("PES2018", "PES 2018"),
        G("PES2019", "PES 2019"),
        G("PES2020", "eFootball PES 2020"),
        G("PES2021", "eFootball PES 2021"),
        G("Phasmophobia", "Phasmophobia"),
        G("PioneerGame", "ARC Raiders"),
        G("Playtime_Prototype4-Win64-Shipping", "Poppy Playtime: Chapter 4"),
        G("PointBlank", "Point Blank"),
        G("Poppy_Playtime-Win64-Shipping", "Poppy Playtime"),
        G("ProjectZomboid32", "Project Zomboid"),
        G("ProjectZomboid64", "Project Zomboid"),
        G("r5apex", "Apex Legends"),
        G("RainbowSix", "Rainbow Six Siege", "ubisoft"),
        G("RainbowSix_Vulkan", "Rainbow Six Siege", "ubisoft"),
        G("RDR2", "Red Dead Redemption 2", "rockstar"),
        Amb("re2", "Resident Evil 2"),
        Amb("re4", "Resident Evil 4"),
        Amb("re8", "Resident Evil Village"),
        Amb("re9", "Resident Evil Requiem"),
        G("ReadyOrNot-Win64-Shipping", "Ready or Not"),
        G("Rematch-Win64-Shipping", "REMATCH"),
        G("RobloxPlayerBeta", "Roblox", "roblox"),
        G("RocketLeague", "Rocket League"),
        G("RustClient", "Rust"),
        G("SandFall-Win64-Shipping", "Clair Obscur: Expedition 33"),
        G("sekiro", "Sekiro: Shadows Die Twice"),
        G("ShooterGame", "ARK: Survival Evolved"),
        G("SHProto-Win64-Shipping", "SILENT HILL 2"),
        G("SkyrimSE", "Skyrim Special Edition"),
        G("SnowRunner", "SnowRunner"),
        G("SonsOfTheForest", "Sons of the Forest"),
        G("Stalker2-Win64-Shipping", "S.T.A.L.K.E.R. 2"),
        G("StreetFighter6", "Street Fighter 6"),
        G("Subnautica", "Subnautica"),
        G("SubnauticaZero", "Subnautica: Below Zero"),
        G("Terraria", "Terraria"),
        G("TESV", "Skyrim"),
        G("tf_win64", "Team Fortress 2", "steam"),
        G("TheForest", "The Forest"),
        G("TheGreatCircle", "Indiana Jones and the Great Circle"),
        G("TheIsleClient-Win64-Shipping", "The Isle"),
        G("tlou-i", "The Last of Us Part I"),
        G("tlou-ii", "The Last of Us Part II"),
        G("TslGame", "PUBG: BATTLEGROUNDS"),
        G("UAGame", "UAGame"),
        G("ULTRAKILL", "ULTRAKILL"),
        G("VALORANT-Win64-Shipping", "VALORANT", "riot"),
        G("Warframe", "Warframe"),
        G("Warframe.x64", "Warframe"),
        G("YuanShen", "Genshin Impact", "hoyoplay"),
        G("ZenlessZoneZero", "Zenless Zone Zero", "hoyoplay"),

        // ---- acréscimos de conhecimento geral ----
        G("csgo", "Counter-Strike: Global Offensive", "steam"),
        G("StarRail", "Honkai: Star Rail", "hoyoplay"),
        G("Wow", "World of Warcraft", "battlenet"),
        G("WowClassic", "World of Warcraft Classic", "battlenet"),
        G("Hearthstone", "Hearthstone", "battlenet"),
        G("Diablo III64", "Diablo III", "battlenet"),
        G("D2R", "Diablo II: Resurrected", "battlenet"),
        G("SC2_x64", "StarCraft II", "battlenet"),
        G("HeroesOfTheStorm_x64", "Heroes of the Storm", "battlenet"),
        G("ModernWarfare", "Call of Duty: Modern Warfare", "battlenet"),
        G("LoR", "Legends of Runeterra", "riot"),
        G("FC25", "EA SPORTS FC 25", "ea"),
        G("FC24", "EA SPORTS FC 24", "ea"),
        G("FIFA23", "FIFA 23", "ea"),
        G("bf1", "Battlefield 1", "ea"),
        G("bfv", "Battlefield V", "ea"),
        G("TS4_x64", "The Sims 4", "ea"),
        G("destiny2", "Destiny 2"),
        G("HaloInfinite", "Halo Infinite"),
        G("NarakaBladepoint", "NARAKA: BLADEPOINT"),
        G("LOSTARK", "Lost Ark"),
        G("osu!", "osu!"),
        G("Stardew Valley", "Stardew Valley"),
        G("RimWorldWin64", "RimWorld"),
        G("factorio", "Factorio"),
        G("Among Us", "Among Us"),
        G("FallGuys_client_game", "Fall Guys", "epic"),
        G("WorldOfTanks", "World of Tanks", "outros"),
        G("WorldOfWarships", "World of Warships", "outros"),
        G("Albion-Online", "Albion Online"),
        G("GTAIV", "Grand Theft Auto IV", "rockstar"),
        G("NBA2K25", "NBA 2K25"),
        G("NBA2K26", "NBA 2K26"),
        G("dnplayer", "LDPlayer", "emulador"),
        G("Nox", "NoxPlayer", "emulador"),
        G("MEmu", "MEmu", "emulador"),
        G("MuMuPlayer", "MuMu Player", "emulador"),
        G("AndroidEmulatorEx", "GameLoop", "emulador"),
    };

    private static readonly Dictionary<string, KnownGame> ByName = BuildIndex();

    private static Dictionary<string, KnownGame> BuildIndex()
    {
        var map = new Dictionary<string, KnownGame>(StringComparer.Ordinal);
        foreach (var g in All) map.TryAdd(GameModeCatalog.Normalize(g.Exe), g);
        return map;
    }

    /// <summary>Procura pelo nome do executável (com ou sem ".exe").</summary>
    public static KnownGame? Find(string? executableName) =>
        ByName.TryGetValue(GameModeCatalog.Normalize(executableName), out var g) ? g : null;
}

/// <summary>Jogo em execução encontrado numa fotografia de processos.</summary>
public sealed record RunningGame(ProcessSnapshot Process, string Name, string Store, int Score, string Reason)
{
    public GameIdentity ToIdentity() => new(Name, Store, Process.ExePath, DirectoryOf(Process.ExePath));

    private static string? DirectoryOf(string? path)
    {
        string p = GameModeCatalog.CleanPath(path);
        int cut = p.LastIndexOf('\\');
        return cut > 2 ? p[..cut] : null;
    }
}

/// <summary>
/// Escolhe o melhor candidato a "jogo aberto agora". Puro: só olha a fotografia de processos e a biblioteca.
/// Pontuação: executável exato de um jogo da biblioteca (100) &gt; dentro da pasta de um jogo da biblioteca (80)
/// &gt; nome conhecido (70) &gt; nome conhecido porém genérico, só com janela (40). Janela visível soma 10.
/// Empate: mais memória; depois, menor PID.
/// </summary>
public static class RunningGameDetector
{
    public static RunningGame? Detect(IProcessSource source, IReadOnlyList<GameIdentity>? library = null, string windowsDirectory = @"C:\Windows")
    {
        IReadOnlyList<ProcessSnapshot> processes;
        try { processes = source.Snapshot(); } catch { return null; }
        return Detect(processes, library, windowsDirectory);
    }

    public static RunningGame? Detect(IReadOnlyList<ProcessSnapshot>? processes, IReadOnlyList<GameIdentity>? library = null, string windowsDirectory = @"C:\Windows") =>
        Candidates(processes, library, windowsDirectory).FirstOrDefault();

    /// <summary>Todos os candidatos, do melhor para o pior.</summary>
    public static IReadOnlyList<RunningGame> Candidates(IReadOnlyList<ProcessSnapshot>? processes, IReadOnlyList<GameIdentity>? library = null, string windowsDirectory = @"C:\Windows")
    {
        var found = new List<RunningGame>();
        if (processes == null) return found;
        library ??= Array.Empty<GameIdentity>();

        foreach (var p in processes)
        {
            if (p == null || p.Pid <= 4 || string.IsNullOrWhiteSpace(p.Name) || string.IsNullOrWhiteSpace(p.ExePath)) continue;
            string name = GameModeCatalog.Normalize(p.Name);
            string path = GameModeCatalog.CleanPath(p.ExePath);
            if (GameModeCatalog.IsUnder(path, windowsDirectory)) continue;
            if (GameModeCatalog.WindowsCore.Matches(name, path) || GameModeCatalog.ProtectedGroupOf(name, path) != null) continue;
            var family = GameModeCatalog.FamilyOfProcess(name, path);
            if (family != null && !family.GameExecutables.Matches(name, path)) continue; // launcher não é jogo

            RunningGame? candidate = null;
            foreach (var g in library)
            {
                if (GameModeCatalog.SamePath(path, g.ExePath))
                { candidate = new RunningGame(p, g.Name, g.Store, 100, "É o executável de um jogo da biblioteca."); break; }
            }
            if (candidate == null)
                foreach (var g in library)
                {
                    if (!GameModeCatalog.IsSpecificGameDirectory(g.InstallDir) || !GameModeCatalog.IsUnder(path, g.InstallDir)) continue;
                    if (IsHelperName(name)) continue;
                    candidate = new RunningGame(p, g.Name, g.Store, 80, "Está dentro da pasta de um jogo da biblioteca.");
                    break;
                }
            if (candidate == null && KnownGames.Find(name) is { } known)
            {
                if (!known.Ambiguous) candidate = new RunningGame(p, known.Title, "", 70, "O executável está na lista de jogos conhecidos.");
                else if (p.HasVisibleWindow) candidate = new RunningGame(p, known.Title, "", 40, "Nome genérico de jogo, com janela aberta.");
            }
            if (candidate == null) continue;
            if (p.HasVisibleWindow) candidate = candidate with { Score = candidate.Score + 10 };
            found.Add(candidate);
        }

        return found.OrderByDescending(c => c.Score).ThenByDescending(c => c.Process.MemoryBytes).ThenBy(c => c.Process.Pid).ToList();
    }

    private static readonly string[] HelperWords =
        { "crash", "report", "launcher", "helper", "unins", "setup", "redist", "vc_", "dxsetup", "cef", "webhelper", "overlay", "updater", "bootstrap", "anticheat", "service" };

    private static bool IsHelperName(string name) => HelperWords.Any(w => name.Contains(w, StringComparison.Ordinal));
}
