using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace HIDRA;

/// <summary>Jogo instalado (de qualquer loja) ou adicionado à mão.</summary>
public sealed class LibGame
{
    public string Store { get; init; } = "";
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string InstallDir { get; init; } = "";
    public string? ExePath { get; set; }
    public string? LaunchUri { get; init; }
    public string Args { get; init; } = "";
    public string Key => Store + ":" + Id;
    public string Subtitle => Store;
    public bool IsSteam => Store == "Steam";

    /// <summary>Identidade usada pelo Modo de Jogo (planejador e detector de jogo aberto).</summary>
    public GameIdentity ToIdentity() => new(Name, Store, ExePath, string.IsNullOrWhiteSpace(InstallDir) ? null : InstallDir);
}

/// <summary>
/// Procura jogos instalados: Steam, Epic Games, GOG, Ubisoft Connect, Riot, Battle.net, EA app, Rockstar, Xbox (Microsoft
/// Store), Amazon Games, Roblox, Minecraft e itch.io, além dos adicionados manualmente. Depois tenta descobrir o .exe
/// principal dos jogos que vêm só com a pasta (Steam, Battle.net...), para o Modo de Jogo mirar o processo certo.
/// Só lê arquivos e registro, sem precisar de administrador; nunca executa nada.
/// </summary>
public static class GameLibrary
{
    public static List<LibGame> Scan(IEnumerable<CustomGame> custom)
    {
        var all = new List<LibGame>();
        try { all.AddRange(Steam()); } catch { }
        try { all.AddRange(Epic()); } catch { }
        try { all.AddRange(Gog()); } catch { }
        try { all.AddRange(Ubisoft()); } catch { }
        try { all.AddRange(Riot()); } catch { }
        try { all.AddRange(UninstallEntries(StoreUninstallRule.BattleNet)); } catch { }
        try { all.AddRange(Ea()); } catch { }
        try { all.AddRange(Rockstar()); } catch { }
        try { all.AddRange(Xbox()); } catch { }
        try { all.AddRange(AmazonGames()); } catch { }
        try { all.AddRange(Roblox()); } catch { }
        try { all.AddRange(Minecraft()); } catch { }
        try { all.AddRange(Itch()); } catch { }
        try { if (ElRush(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) is { } rush) all.Add(rush); } catch { }
        all = Deduplicate(all);
        foreach (var c in custom)
        {
            if (!File.Exists(c.Exe)) continue;
            // O launcher do El Rush adicionado à mão não é o jogo: com o jogo achado, só ele aparece.
            if (IsElRushLauncher(c.Exe) && all.Any(g => g.Store == ElRushStore)) continue;
            all.Add(new LibGame
            {
                Store = "Manual", Id = c.Exe, Name = string.IsNullOrWhiteSpace(c.Name) ? Path.GetFileNameWithoutExtension(c.Exe) : c.Name,
                InstallDir = Path.GetDirectoryName(c.Exe) ?? "", ExePath = c.Exe, Args = c.Args,
            });
        }
        // Jogos que vieram só com a pasta ganham o .exe principal (melhora a detecção de "jogo aberto" e a prioridade).
        foreach (var g in all)
            if (g.ExePath is null && !string.IsNullOrWhiteSpace(g.InstallDir))
                try { g.ExePath = ResolveMainExe(g.InstallDir, g.Name); } catch { }
        return all.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---------------- Steam ----------------

    private static IEnumerable<LibGame> Steam()
    {
        string? steam = SteamInfo.SteamPath();
        if (steam == null) yield break;
        foreach (var lib in SteamInfo.LibraryFolders(steam))
        {
            string apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                LibGame? g = null;
                try
                {
                    var st = Vdf.Parse(File.ReadAllText(acf)).Child("AppState");
                    if (st == null) continue;
                    string? id = st.Get("appid"), name = st.Get("name"), dir = st.Get("installdir");
                    if (id == null || name == null || dir == null) continue;
                    if (long.TryParse(st.Get("StateFlags"), out long flags) && (flags & 4) == 0) continue; // 4 = instalado por completo
                    if (id == "228980" || name.StartsWith("Steamworks Common", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)) continue;
                    string full = Path.Combine(apps, "common", dir);
                    if (!Directory.Exists(full)) continue;
                    g = new LibGame { Store = "Steam", Id = id, Name = name, InstallDir = full };
                }
                catch { }
                if (g != null) yield return g;
            }
        }
    }

    // ---------------- Epic ----------------

    private static IEnumerable<LibGame> Epic()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
        {
            LibGame? g = null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var r = doc.RootElement;
                string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                string? name = S("DisplayName"), loc = S("InstallLocation"), app = S("AppName"), ns = S("CatalogNamespace"), cat = S("CatalogItemId"), exe = S("LaunchExecutable");
                if (name == null || loc == null || app == null || !Directory.Exists(loc)) continue;
                string? exePath = !string.IsNullOrEmpty(exe) ? Path.Combine(loc, exe) : null;
                g = new LibGame
                {
                    Store = "Epic Games", Id = app, Name = name, InstallDir = loc,
                    ExePath = exePath != null && File.Exists(exePath) ? exePath : null,
                    LaunchUri = ns != null && cat != null ? $"com.epicgames.launcher://apps/{ns}%3A{cat}%3A{app}?action=launch&silent=true" : null,
                };
            }
            catch { }
            if (g != null) yield return g;
        }
    }

    // ---------------- GOG ----------------

    private static IEnumerable<LibGame> Gog()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (root == null) yield break;
        foreach (var sub in root.GetSubKeyNames())
        {
            LibGame? g = null;
            try
            {
                using var k = root.OpenSubKey(sub);
                string? name = k?.GetValue("gameName") as string, path = k?.GetValue("path") as string, exe = k?.GetValue("exe") as string;
                if (name == null || path == null || !Directory.Exists(path)) continue;
                g = new LibGame
                {
                    Store = "GOG", Id = sub, Name = name, InstallDir = path,
                    ExePath = exe != null && File.Exists(exe) ? exe : null,
                    Args = k?.GetValue("launchParam") as string ?? "",
                };
            }
            catch { }
            if (g != null) yield return g;
        }
    }

    // ---------------- Ubisoft Connect ----------------

    private static IEnumerable<LibGame> Ubisoft()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        if (root == null) yield break;
        foreach (var sub in root.GetSubKeyNames())
        {
            LibGame? g = null;
            try
            {
                using var k = root.OpenSubKey(sub);
                string? dir = (k?.GetValue("InstallDir") as string)?.Replace('/', '\\').TrimEnd('\\');
                if (dir == null || !Directory.Exists(dir)) continue;
                g = new LibGame { Store = "Ubisoft Connect", Id = sub, Name = Path.GetFileName(dir), InstallDir = dir, LaunchUri = $"uplay://launch/{sub}/0" };
            }
            catch { }
            if (g != null) yield return g;
        }
    }

    // ---------------- Riot ----------------

    /// <summary>Executável real de cada produto da Riot, relativo à pasta de instalação.</summary>
    private static readonly Dictionary<string, string> RiotExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["valorant"] = @"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe",
        ["league_of_legends"] = @"Game\League of Legends.exe",
        ["bacon"] = "LoR.exe",
    };

    private static IEnumerable<LibGame> Riot()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games");
        var found = new List<LibGame>();
        string metadata = Path.Combine(root, "Metadata");
        if (Directory.Exists(metadata))
        {
            foreach (var dir in Directory.EnumerateDirectories(metadata))
            {
                try
                {
                    string folder = Path.GetFileName(dir);
                    var (product, patchline) = SplitRiotFolder(folder);
                    if (product == null || !string.Equals(patchline, "live", StringComparison.OrdinalIgnoreCase)) continue;
                    string? name = RiotProductName(product);
                    if (name == null) continue;
                    string settings = Path.Combine(dir, folder + ".product_settings.yaml");
                    if (!File.Exists(settings)) continue;
                    string? install = ParseRiotProductSettings(File.ReadAllText(settings));
                    if (install == null || !Directory.Exists(install)) continue;
                    found.Add(RiotGame(product, name, install));
                }
                catch { }
            }
        }

        // RiotClientInstalls.json lista as pastas de jogo associadas ao Riot Client (cobre instalação sem metadados legíveis).
        try
        {
            string installs = Path.Combine(root, "RiotClientInstalls.json");
            if (File.Exists(installs))
                foreach (var dir in ParseRiotClientInstalls(File.ReadAllText(installs)))
                {
                    if (!Directory.Exists(dir) || found.Any(g => GameModeCatalog.SamePath(g.InstallDir, dir))) continue;
                    string? product = RiotProductFromPath(dir);
                    if (product == null) continue;
                    found.Add(RiotGame(product, RiotProductName(product)!, dir));
                }
        }
        catch { }
        return found;
    }

    private static LibGame RiotGame(string product, string name, string install)
    {
        string? exe = RiotExecutables.TryGetValue(product, out var rel) ? Path.Combine(install, rel) : null;
        return new LibGame
        {
            Store = "Riot Games", Id = product, Name = name, InstallDir = install,
            ExePath = exe != null && File.Exists(exe) ? exe : null,
        };
    }

    /// <summary>"valorant.live" → ("valorant", "live"). Pastas sem ponto não são produtos.</summary>
    public static (string? Product, string? Patchline) SplitRiotFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return (null, null);
        int dot = folder.IndexOf('.');
        if (dot <= 0 || dot == folder.Length - 1) return (null, null);
        string patchline = folder[(dot + 1)..];
        if (patchline.Contains('.')) return (null, null); // ex.: league_of_legends.live.game_patch
        return (folder[..dot], patchline);
    }

    /// <summary>Nome exibido de um produto da Riot; null para o que não é jogo à parte (Riot Client, TFT, que usa a pasta do LoL).</summary>
    public static string? RiotProductName(string? product) => product?.ToLowerInvariant() switch
    {
        "valorant" => "VALORANT",
        "league_of_legends" => "League of Legends",
        "bacon" => "Legends of Runeterra",
        "lion" => "2XKO",
        _ => null,
    };

    private static string? RiotProductFromPath(string dir)
    {
        string d = GameModeCatalog.CleanPath(dir).ToLowerInvariant();
        if (d.Contains(@"\valorant")) return "valorant";
        if (d.Contains(@"\league of legends") && !d.Contains("(pbe)")) return "league_of_legends";
        if (d.Contains(@"\lor") || d.Contains("runeterra")) return "bacon";
        if (d.Contains("2xko")) return "lion";
        return null;
    }

    /// <summary>Lê <c>product_install_full_path</c> de um product_settings.yaml da Riot. Puro.</summary>
    public static string? ParseRiotProductSettings(string? yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return null;
        foreach (var raw in yaml.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (!line.StartsWith("product_install_full_path:", StringComparison.Ordinal)) continue; // só a chave de topo, sem recuo
            string value = line["product_install_full_path:".Length..].Trim().Trim('"', '\'').Replace('/', '\\').TrimEnd('\\');
            return IsAbsoluteWindowsPath(value) ? value : null;
        }
        return null;
    }

    /// <summary>Pastas de jogo de RiotClientInstalls.json (chaves de "associated_client"). Puro.</summary>
    public static IReadOnlyList<string> ParseRiotClientInstalls(string? json)
    {
        var dirs = new List<string>();
        if (string.IsNullOrWhiteSpace(json)) return dirs;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("associated_client", out var assoc) || assoc.ValueKind != JsonValueKind.Object)
                return dirs;
            foreach (var p in assoc.EnumerateObject())
            {
                string d = p.Name.Replace('/', '\\').TrimEnd('\\');
                if (IsAbsoluteWindowsPath(d) && !dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d);
            }
        }
        catch (JsonException) { }
        return dirs;
    }

    private static bool IsAbsoluteWindowsPath(string? p) =>
        p != null && p.Length >= 4 && char.IsLetter(p[0]) && p[1] == ':' && p[2] == '\\' && !p.Contains("..", StringComparison.Ordinal);

    // ---------------- Battle.net, EA app, Rockstar (entradas de desinstalação) ----------------

    /// <summary>Como reconhecer, na lista de programas instalados, um jogo de uma loja (e não a loja em si nem um pré-requisito).</summary>
    public sealed record StoreUninstallRule(string Store, string[] Publishers, string[] LauncherNames)
    {
        public static readonly StoreUninstallRule BattleNet = new("Battle.net", new[] { "Blizzard Entertainment", "Activision" }, new[] { "Battle.net" });
        public static readonly StoreUninstallRule Ea = new("EA app", new[] { "Electronic Arts" }, new[] { "EA app", "EA Desktop", "Origin" });
        public static readonly StoreUninstallRule Rockstar = new("Rockstar Games", new[] { "Rockstar Games" }, new[] { "Rockstar Games Launcher", "Rockstar Games Social Club", "Social Club" });
    }

    private static readonly string[] NotAGameWords = { "redistributable", "prerequisite", "runtime", "directx", "visual c++", "uninstall", "launcher", "helper", "service", "anticheat", "anti-cheat", "easyanticheat", "punkbuster" };

    /// <summary>Verdadeiro quando a entrada de desinstalação parece um jogo da loja. Puro.</summary>
    public static bool IsStoreGameEntry(StoreUninstallRule rule, string? publisher, string? displayName, string? installLocation)
    {
        if (string.IsNullOrWhiteSpace(publisher) || string.IsNullOrWhiteSpace(displayName)) return false;
        string loc = (installLocation ?? "").Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
        if (!IsAbsoluteWindowsPath(loc)) return false;
        if (!rule.Publishers.Any(p => publisher.Trim().StartsWith(p, StringComparison.OrdinalIgnoreCase))) return false;
        string name = displayName.Trim();
        if (rule.LauncherNames.Any(l => string.Equals(l, name, StringComparison.OrdinalIgnoreCase))) return false;
        return !NotAGameWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<LibGame> UninstallEntries(StoreUninstallRule rule)
    {
        var found = new List<LibGame>();
        var roots = new (RegistryKey Hive, string Path)[]
        {
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        foreach (var (hive, path) in roots)
        {
            try
            {
                using var root = hive.OpenSubKey(path);
                if (root == null) continue;
                foreach (var sub in root.GetSubKeyNames())
                {
                    try
                    {
                        using var k = root.OpenSubKey(sub);
                        string? publisher = k?.GetValue("Publisher") as string, name = k?.GetValue("DisplayName") as string, loc = k?.GetValue("InstallLocation") as string;
                        if (!IsStoreGameEntry(rule, publisher, name, loc)) continue;
                        string dir = loc!.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
                        if (!Directory.Exists(dir) || found.Any(g => GameModeCatalog.SamePath(g.InstallDir, dir))) continue;
                        found.Add(new LibGame { Store = rule.Store, Id = sub, Name = name!.Trim(), InstallDir = dir });
                    }
                    catch { }
                }
            }
            catch { }
        }
        return found;
    }

    private static IEnumerable<LibGame> Ea()
    {
        var found = UninstallEntries(StoreUninstallRule.Ea).ToList();
        found.AddRange(RegistryInstallFolders(@"SOFTWARE\WOW6432Node\Electronic Arts", new[] { "Install Dir", "InstallDir" }, "EA app",
            skip: new[] { "EA Desktop", "EA Core", "Origin" }).Where(g => !found.Any(f => GameModeCatalog.SamePath(f.InstallDir, g.InstallDir))));
        return found;
    }

    private static IEnumerable<LibGame> Rockstar()
    {
        var found = UninstallEntries(StoreUninstallRule.Rockstar).ToList();
        found.AddRange(RegistryInstallFolders(@"SOFTWARE\WOW6432Node\Rockstar Games", new[] { "InstallFolder", "InstallFolderSteam", "InstallFolderEpic" }, "Rockstar Games",
            skip: new[] { "Launcher", "Rockstar Games Social Club", "Social Club" }).Where(g => !found.Any(f => GameModeCatalog.SamePath(f.InstallDir, g.InstallDir))));
        return found;
    }

    /// <summary>Subchaves "&lt;jogo&gt;" com um valor de pasta de instalação (formato usado pela EA e pela Rockstar).</summary>
    private static IEnumerable<LibGame> RegistryInstallFolders(string keyPath, string[] valueNames, string store, string[] skip)
    {
        var found = new List<LibGame>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(keyPath);
            if (root == null) return found;
            foreach (var sub in root.GetSubKeyNames())
            {
                if (skip.Any(s => string.Equals(s, sub, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    using var k = root.OpenSubKey(sub);
                    string? dir = valueNames.Select(v => k?.GetValue(v) as string).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
                    dir = dir?.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
                    if (!IsAbsoluteWindowsPath(dir) || !Directory.Exists(dir) || found.Any(g => GameModeCatalog.SamePath(g.InstallDir, dir))) continue;
                    found.Add(new LibGame { Store = store, Id = sub, Name = sub, InstallDir = dir! });
                }
                catch { }
            }
        }
        catch { }
        return found;
    }

    // ---------------- Xbox (Microsoft Store / Game Pass) ----------------

    private static IEnumerable<LibGame> Xbox()
    {
        var found = new List<LibGame>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                string marker = Path.Combine(drive.RootDirectory.FullName, ".GamingRoot");
                if (!File.Exists(marker)) continue;
                foreach (var folder in ParseGamingRoot(File.ReadAllBytes(marker)))
                {
                    string gamesDir = IsAbsoluteWindowsPath(folder) ? folder : Path.Combine(drive.RootDirectory.FullName, folder.TrimStart('\\'));
                    if (!Directory.Exists(gamesDir)) continue;
                    foreach (var gameDir in Directory.EnumerateDirectories(gamesDir))
                    {
                        try
                        {
                            string content = Path.Combine(gameDir, "Content");
                            string config = Path.Combine(content, "MicrosoftGame.config");
                            if (!File.Exists(config)) { content = gameDir; config = Path.Combine(gameDir, "MicrosoftGame.config"); }
                            var (name, exe) = File.Exists(config) ? ParseMicrosoftGameConfig(File.ReadAllText(config)) : (null, null);
                            string? exePath = exe != null && !exe.Contains("..", StringComparison.Ordinal) ? Path.Combine(content, exe) : null;
                            found.Add(new LibGame
                            {
                                Store = "Xbox", Id = Path.GetFileName(gameDir), Name = name ?? Path.GetFileName(gameDir), InstallDir = content,
                                ExePath = exePath != null && File.Exists(exePath) ? exePath : null,
                            });
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }
        return found;
    }

    /// <summary>
    /// Pastas de jogos do arquivo oculto ".GamingRoot" do app Xbox: assinatura "RGBX", 4 bytes, depois caminhos em UTF-16
    /// separados por zero (normalmente relativos à raiz do disco, como "XboxGames"). Puro.
    /// </summary>
    public static IReadOnlyList<string> ParseGamingRoot(byte[]? data)
    {
        var list = new List<string>();
        if (data == null || data.Length < 10 || data[0] != 'R' || data[1] != 'G' || data[2] != 'B' || data[3] != 'X') return list;
        string text = System.Text.Encoding.Unicode.GetString(data, 8, (data.Length - 8) & ~1);
        foreach (var part in text.Split('\0'))
        {
            string p = part.Trim().Replace('/', '\\').TrimEnd('\\');
            if (p.Length == 0 || p.Contains("..", StringComparison.Ordinal) || p.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
            if (!list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p);
        }
        return list;
    }

    /// <summary>Nome (DefaultDisplayName, se não for recurso "ms-resource:") e primeiro executável de um MicrosoftGame.config. Puro.</summary>
    public static (string? Name, string? Exe) ParseMicrosoftGameConfig(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return (null, null);
        try
        {
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = System.Xml.XmlReader.Create(new StringReader(xml), settings);
            var doc = System.Xml.Linq.XDocument.Load(reader);
            string? exe = doc.Descendants().Where(e => e.Name.LocalName == "Executable").Select(e => (string?)e.Attribute("Name")).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            string? name = doc.Descendants().Where(e => e.Name.LocalName == "ShellVisuals").Select(e => (string?)e.Attribute("DefaultDisplayName")).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            if (name != null && name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) name = null;
            if (exe != null) exe = exe.Replace('/', '\\').TrimStart('\\');
            return (name?.Trim(), exe);
        }
        catch { return (null, null); }
    }

    /// <summary>Remove repetidos pela pasta de instalação, mantendo o primeiro (a ordem das lojas acima).</summary>
    public static List<LibGame> Deduplicate(IEnumerable<LibGame> games)
    {
        var list = new List<LibGame>();
        foreach (var g in games)
        {
            if (g == null) continue;
            if (!string.IsNullOrWhiteSpace(g.InstallDir) && list.Any(x => GameModeCatalog.SamePath(x.InstallDir, g.InstallDir))) continue;
            list.Add(g);
        }
        return list;
    }

    // ---------------- Amazon Games, Roblox, Minecraft, itch.io ----------------

    private static IEnumerable<LibGame> AmazonGames()
    {
        string lib = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Amazon Games", "Library");
        if (!Directory.Exists(lib)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(lib))
        {
            LibGame? g = null;
            try
            {
                string fuel = Path.Combine(dir, "fuel.json");
                if (!File.Exists(fuel)) continue;
                string? exe = ParseFuelExe(File.ReadAllText(fuel));
                string? exePath = exe != null ? Path.Combine(dir, exe) : null;
                g = new LibGame
                {
                    Store = "Amazon Games", Id = Path.GetFileName(dir), Name = Path.GetFileName(dir), InstallDir = dir,
                    ExePath = exePath != null && File.Exists(exePath) ? exePath : null,
                };
            }
            catch { }
            if (g != null) yield return g;
        }
    }

    /// <summary>O executável de "Main.Command" do fuel.json da Amazon (relativo à pasta do jogo). Puro.</summary>
    public static string? ParseFuelExe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("Main", out var main)
                && main.ValueKind == JsonValueKind.Object && main.TryGetProperty("Command", out var cmd) && cmd.ValueKind == JsonValueKind.String)
            {
                string c = (cmd.GetString() ?? "").Replace('/', '\\').TrimStart('\\');
                if (c.Length > 0 && !c.Contains("..", StringComparison.Ordinal) && c.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return c;
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static IEnumerable<LibGame> Roblox()
    {
        string versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
        if (!Directory.Exists(versions)) yield break;
        string? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (var dir in Directory.EnumerateDirectories(versions))
        {
            string exe = Path.Combine(dir, "RobloxPlayerBeta.exe");
            if (!File.Exists(exe)) continue;
            try { var t = File.GetLastWriteTimeUtc(exe); if (t > bestTime) { bestTime = t; best = exe; } } catch { }
        }
        if (best != null)
            yield return new LibGame { Store = "Roblox", Id = "roblox", Name = "Roblox", InstallDir = Path.GetDirectoryName(best)!, ExePath = best };
    }

    private static IEnumerable<LibGame> Minecraft()
    {
        foreach (var baseDir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            if (string.IsNullOrEmpty(baseDir)) continue;
            string dir = Path.Combine(baseDir, "Minecraft Launcher");
            string exe = Path.Combine(dir, "MinecraftLauncher.exe");
            if (File.Exists(exe))
            {
                yield return new LibGame { Store = "Minecraft", Id = "minecraft-launcher", Name = "Minecraft Launcher", InstallDir = dir, ExePath = exe };
                yield break;
            }
        }
    }

    public const string ElRushStore = "El Rush";

    /// <summary>El Rush: o launcher próprio instala o jogo em %LocalAppData%\Programs\El Rush, fora de qualquer loja.</summary>
    public static LibGame? ElRush(string localAppData)
    {
        string dir = Path.Combine(localAppData, "Programs", "El Rush"), exe = Path.Combine(dir, "El Rush.exe");
        return File.Exists(exe) ? new LibGame { Store = ElRushStore, Id = "elrush", Name = "El Rush", InstallDir = dir, ExePath = exe } : null;
    }

    public static bool IsElRushLauncher(string? exe) =>
        string.Equals(Path.GetFileName(exe), "El Rush Launcher.exe", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<LibGame> Itch()
    {
        string apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "itch", "apps");
        if (!Directory.Exists(apps)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(apps))
        {
            LibGame? g = null;
            try { g = new LibGame { Store = "itch.io", Id = Path.GetFileName(dir), Name = Path.GetFileName(dir), InstallDir = dir, ExePath = ResolveMainExe(dir, Path.GetFileName(dir)) }; }
            catch { }
            if (g != null) yield return g;
        }
    }

    // ---------------- Descoberta do .exe principal ----------------

    /// <summary>Onde procurar o executável do jogo dentro da pasta de instalação (raso, sem varrer tudo).</summary>
    private static readonly string[] ExeSearchSubdirs = { "", "bin", "Bin", "Build", "game", "Game", "x64", @"Binaries\Win64", @"Binaries\Win32" };

    private static readonly string[] NotAGameExeWords =
    {
        "unins", "setup", "install", "vcredist", "vc_redist", "dxsetup", "dxwebsetup", "directx", "redist", "oalinst",
        "crashreport", "crashhandler", "unitycrashhandler", "unrealcrashhandler", "crashpad", "launcher", "helper",
        "service", "cleanup", "config", "settings", "report", "notification", "updater", "update", "patcher",
        "easyanticheat", "battleye", "beservice", "anticheat", "activationui", "touchup", "prereq", "dotnet", "uninstall",
    };

    /// <summary>Verdadeiro quando o nome do .exe parece ser o jogo em si (e não um instalador, redistribuível, anti-cheat, etc.). Puro.</summary>
    public static bool IsLikelyGameExe(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        string n = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        if (n.Length == 0) return false;
        return !NotAGameExeWords.Any(w => n.Contains(w)) && !NotAGameWords.Any(w => n.Contains(w));
    }

    /// <summary>
    /// Entre os candidatos (caminho, tamanho), escolhe o .exe de jogo mais provável: descarta os que não parecem jogo,
    /// prefere o que casa com o nome do jogo e, no empate, o maior. Null quando nenhum serve. Puro.
    /// </summary>
    public static string? PickMainExe(IReadOnlyList<(string Path, long Size)> exes, string? gameName)
    {
        var good = exes.Where(e => IsLikelyGameExe(e.Path)).ToList();
        if (good.Count == 0) return null;
        string Letters(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        string game = Letters(gameName ?? "");
        if (game.Length >= 3)
        {
            var byName = good
                .Where(e => { var k = Letters(System.IO.Path.GetFileNameWithoutExtension(e.Path)); return k.Length >= 3 && (k.Contains(game) || game.Contains(k)); })
                .OrderByDescending(e => e.Size).ToList();
            if (byName.Count > 0) return byName[0].Path;
        }
        return good.OrderByDescending(e => e.Size).First().Path;
    }

    /// <summary>Procura (raso) o .exe principal numa pasta de instalação. Só leitura; devolve o caminho completo ou null.</summary>
    public static string? ResolveMainExe(string? installDir, string? gameName)
    {
        if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir)) return null;
        var exes = new List<(string Path, long Size)>();
        foreach (var sub in ExeSearchSubdirs)
        {
            string dir = sub.Length == 0 ? installDir : Path.Combine(installDir, sub);
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*.exe"))
                {
                    try { var fi = new FileInfo(f); if (fi.Exists) exes.Add((Path.GetRelativePath(installDir, f), fi.Length)); } catch { }
                    if (exes.Count >= 300) break;
                }
            }
            catch { }
            if (exes.Count >= 300) break;
        }
        var pick = PickMainExe(exes, gameName);
        return pick == null ? null : Path.Combine(installDir, pick);
    }

    // ---------------- Pacote de executáveis de um jogo ----------------

    /// <summary>
    /// Todos os .exe que são "o jogo" (caminho completo): o principal, o executável empacotado da Unreal
    /// (&lt;Projeto&gt;\Binaries\Win64\X-Win64-Shipping.exe) e o .exe da raiz que o abre (ex.: VALORANT.exe →
    /// VALORANT-Win64-Shipping.exe). Só leitura, raso (uma pasta de projeto por nível, no máximo 40).
    /// </summary>
    public static IReadOnlyList<string> PackageExecutables(LibGame game)
    {
        try
        {
            string? main = !string.IsNullOrWhiteSpace(game.ExePath) && File.Exists(game.ExePath) ? game.ExePath : null;
            var dir = game.InstallDir;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return main is null ? Array.Empty<string>() : new[] { main };
            var shipping = new List<string>();
            foreach (var project in Directory.EnumerateDirectories(dir).Take(40))
                foreach (var bin in new[] { @"Binaries\Win64", @"Binaries\WinGDK" })
                {
                    var folder = Path.Combine(project, bin);
                    if (Directory.Exists(folder)) shipping.AddRange(Directory.EnumerateFiles(folder, "*-Shipping.exe").Take(5));
                }
            var root = Directory.EnumerateFiles(dir, "*.exe").Take(30).ToList();
            return PackageMembers(main, root, shipping, game.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return !string.IsNullOrWhiteSpace(game.ExePath) ? new[] { game.ExePath! } : Array.Empty<string>();
        }
    }

    /// <summary>Parte pura de <see cref="PackageExecutables"/>: da raiz só entra o .exe com o nome do projeto ou do jogo.</summary>
    public static IReadOnlyList<string> PackageMembers(string? main, IEnumerable<string> rootExes, IEnumerable<string> shippingExes, string? gameName)
    {
        static string Letters(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        static string Project(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var cut = name.IndexOf("-Win", StringComparison.OrdinalIgnoreCase);
            return Letters(cut > 0 ? name[..cut] : name);
        }
        var members = new List<string>();
        if (main is not null) members.Add(main);
        var shipping = shippingExes.Where(IsLikelyGameExe).ToList();
        if (main is not null && main.Contains(@"\Binaries\", StringComparison.OrdinalIgnoreCase)) shipping.Add(main);
        members.AddRange(shipping);
        if (shipping.Count > 0)
        {
            var names = shipping.Select(Project).Append(Letters(gameName ?? "")).Where(n => n.Length >= 3).ToHashSet();
            members.AddRange(rootExes.Where(exe => IsLikelyGameExe(exe) && names.Contains(Letters(Path.GetFileNameWithoutExtension(exe)))));
        }
        return members.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

/// <summary>Informações da instalação da Steam e edição das "Opções de inicialização" (localconfig.vdf).</summary>
public static class SteamInfo
{
    public static string? SteamPath()
    {
        try
        {
            string? p = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string;
            p ??= Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")?.GetValue("InstallPath") as string;
            if (p != null) p = Path.GetFullPath(p.Replace('/', '\\'));
            if (p != null && Directory.Exists(p)) return p;
        }
        catch { }
        string def = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(def) ? def : null;
    }

    public static List<string> LibraryFolders(string steam)
    {
        var list = new List<string> { steam };
        try
        {
            string f = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(f))
            {
                var root = Vdf.Parse(File.ReadAllText(f)).Child("libraryfolders");
                if (root != null)
                    foreach (var (_, c) in root.Children)
                    {
                        string? p = c.Get("path");
                        if (p != null && Directory.Exists(p.Replace('/', '\\')) && !list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p.Replace('/', '\\'));
                    }
            }
        }
        catch { }
        return list;
    }

    // Removidos (auditoria SEGURANCA M8): gravar opções de inicialização no localconfig.vdf e pedir à Steam para sair pelo executável dela.
    // Não tinham chamador, gravavam como administrador numa pasta em que qualquer usuário grava e abriam o steam.exe elevado.
}
