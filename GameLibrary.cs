using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace ResetExplode;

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
/// Procura jogos instalados: Steam, Epic Games, GOG, Ubisoft Connect, Riot, Battle.net, EA app, Rockstar, Xbox (Microsoft Store)
/// e os adicionados manualmente. Só lê arquivos e registro, sem precisar de administrador; nunca executa nada.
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
        all = Deduplicate(all);
        foreach (var c in custom)
        {
            if (!File.Exists(c.Exe)) continue;
            all.Add(new LibGame
            {
                Store = "Manual", Id = c.Exe, Name = string.IsNullOrWhiteSpace(c.Name) ? Path.GetFileNameWithoutExtension(c.Exe) : c.Name,
                InstallDir = Path.GetDirectoryName(c.Exe) ?? "", ExePath = c.Exe, Args = c.Args,
            });
        }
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

    public static bool IsRunning => Process.GetProcessesByName("steam").Length > 0;

    /// <summary>localconfig.vdf mais recente (a conta que usou a Steam por último).</summary>
    private static string? LocalConfig()
    {
        string? steam = SteamPath();
        if (steam == null) return null;
        string ud = Path.Combine(steam, "userdata");
        if (!Directory.Exists(ud)) return null;
        return Directory.GetDirectories(ud).Select(d => Path.Combine(d, "config", "localconfig.vdf")).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    private static VdfNode? AppsNode(VdfNode root, bool create)
    {
        VdfNode? n = root.Child("UserLocalConfigStore");
        foreach (var key in new[] { "Software", "Valve", "Steam", "apps" })
        {
            if (n == null) return null;
            n = create ? n.GetOrAddChild(key) : n.Child(key);
        }
        return n;
    }

    public static string? GetLaunchOptions(string appId)
    {
        try
        {
            string? f = LocalConfig();
            if (f == null) return null;
            return AppsNode(Vdf.Parse(File.ReadAllText(f)), false)?.Child(appId)?.Get("LaunchOptions");
        }
        catch { return null; }
    }

    /// <summary>Grava as opções de inicialização do jogo. A Steam precisa estar fechada (senão ela sobrescreve ao sair). Devolve null se deu certo, ou o erro.</summary>
    public static string? SetLaunchOptions(string appId, string options)
    {
        if (IsRunning) return "A Steam está aberta. Feche-a para gravar as opções (ela sobrescreve o arquivo ao sair).";
        string? f = LocalConfig();
        if (f == null) return "Não achei o localconfig.vdf da Steam (entre na Steam ao menos uma vez neste PC).";
        try
        {
            var root = Vdf.Parse(File.ReadAllText(f));
            var apps = AppsNode(root, true)!;
            var app = apps.GetOrAddChild(appId);
            if (string.IsNullOrWhiteSpace(options)) app.Remove("LaunchOptions"); else app.Set("LaunchOptions", options.Trim());
            File.Copy(f, f + ".resetexplode.bak", true); // cópia de segurança do arquivo original
            File.WriteAllText(f, Vdf.Serialize(root), new System.Text.UTF8Encoding(false));
            return null;
        }
        catch (Exception ex) { return "Não consegui gravar: " + ex.Message; }
    }

    /// <summary>Pede à Steam para fechar (steam.exe -shutdown) e espera até 25 s.</summary>
    public static async Task<bool> ShutdownAsync()
    {
        string? steam = SteamPath();
        if (steam == null) return false;
        try { Process.Start(new ProcessStartInfo(Path.Combine(steam, "steam.exe"), "-shutdown") { UseShellExecute = true }); } catch { }
        for (int i = 0; i < 50 && IsRunning; i++) await Task.Delay(500);
        return !IsRunning;
    }
}
