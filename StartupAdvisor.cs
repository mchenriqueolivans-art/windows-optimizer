using System.IO;

namespace ResetExplode;

/// <summary>O que o Hermes acha de um programa que abre com o Windows.</summary>
public enum StartupAdvice
{
    /// <summary>Programa que o Hermes não conhece: a pessoa decide; o Modo de Jogo nunca mexe.</summary>
    Decide,
    /// <summary>Precisa abrir com o Windows (anti-cheat, som, segurança, mouse/teclado, o próprio Hermes).</summary>
    Keep,
    /// <summary>Pode desligar: abre quando a pessoa quiser e só pesa em segundo plano enquanto ela joga.</summary>
    Suggest,
}

public sealed record StartupVerdict(StartupAdvice Advice, string Reason)
{
    /// <summary>Etiqueta curta da tela Inicialização.</summary>
    public string Tag => Advice switch
    {
        StartupAdvice.Keep => "PRECISA",
        StartupAdvice.Suggest => "PODE DESLIGAR",
        _ => "VOCÊ DECIDE",
    };
}

/// <summary>
/// Classifica os programas da inicialização (dono, 5 Dez 2026: "prepara meu PC, não quero nada pesado depois de
/// reiniciar", levado para dentro do Modo de Jogo). Só por lista conhecida: o que não está na lista fica "Você decide" e
/// nunca é desligado sozinho. As regras de "Precisa" vêm antes, então o anti-cheat (Riot Vanguard) nunca cai em
/// "launcher" (Riot Client). Nada aqui toca o Windows.
/// </summary>
public static class StartupAdvisor
{
    public static bool IsIntelPanel(string? exe) => !string.IsNullOrWhiteSpace(exe) &&
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath).Any(root => root.Length > 0 && string.Equals(exe,
                Path.Combine(root, "Intel", "Intel Graphics Software", "IntelGraphicsSoftware.exe"), StringComparison.OrdinalIgnoreCase));

    private sealed record Rule(StartupAdvice Advice, string Reason, string[] Keys);

    // Chave com 5+ letras vale como pedaço do nome ou do arquivo; chave curta só vale igual ao nome do arquivo ou do item
    // ("qq", "avg", "obs"), para não pegar "obs" dentro de outra palavra.
    private static readonly Rule[] Rules =
    {
        new(StartupAdvice.Keep, "Anti-cheat: os jogos exigem", new[]
        {
            "vanguard", "vgtray", "vgc", "faceit", "easyanticheat", "battleye", "beservice", "esea", "ricochet", "xigncode",
            "gameguard", "nprotect", "punkbuster", "mrac", "acesvc",
        }),
        new(StartupAdvice.Keep, "Segurança do PC", new[]
        {
            "securityhealth", "windows defender", "msmpeng", "avast", "avg", "kaspersky", "avp", "eset", "egui", "norton",
            "bitdefender", "mcafee", "malwarebytes", "mbamtray", "sophos", "trend micro", "webroot", "hidra",
        }),
        new(StartupAdvice.Keep, "Som (driver de áudio)", new[]
        {
            "waves", "realtek", "rtkaud", "nahimic", "dolby", "dts", "sonic studio", "maxxaudio", "smartaudio", "sound blaster",
            "soundblaster", "conexant",
        }),
        new(StartupAdvice.Keep, "Mouse, teclado ou touchpad", new[]
        {
            "synaptics", "etdctrl", "elan", "precision touchpad", "lghub", "logitech g hub", "razer", "synapse", "icue",
            "corsair", "steelseries", "wooting", "ngenuity", "bluetooth", "ctfmon",
            // App de mouse/teclado não abrindo = DPI e sensibilidade de fábrica (dono, 14 Dez 2026).
            "attack shark", "attackshark", "atk hub", "atk ", "vxe", "vxe hub", "vxe ", "vgn", "vgn hub", "vgn ", "redragon", "fantech", "ajazz", "pulsar", "lamzu",
            "glorious", "hyperx", "roccat", "zowie", "darmoshark", "mchose", "machenike", "rapoo", "finalmouse", "xtrfy",
            "motospeed", "havit", "onikuma", "dareu", "royal kludge", "akko", "epomaker", "cooler master", "masterplus",
        }),
        new(StartupAdvice.Keep, "É o HIDRA", new[] { "hidra optimizer", "hermes", "nex-performance", "nexperformance", "abrircomwindows" }),

        // Atualizadores (11 Dez 2026): vêm antes de "Navegador" para o do Chrome não cair em "abra quando for usar".
        new(StartupAdvice.Decide, "Atualizador do Google Chrome: deixe ligado se você usa o Chrome", new[] { "googleupdater", "googleupdate" }),
        new(StartupAdvice.Decide, "Atualizador do Microsoft Edge: só serve se você usa o Edge", new[] { "microsoftedgeupdate", "edgeupdate" }),
        new(StartupAdvice.Suggest, "Coleta de dados de uso da Intel: não melhora o PC", new[] { "queencreek", "esrv_svc", "esrv.exe" }),

        new(StartupAdvice.Suggest, "Assistente de IA: abra quando for usar", new[] { "claude", "chatgpt", "codex", "copilot" }),
        new(StartupAdvice.Suggest, "Navegador: abra quando for usar", new[]
        {
            "microsoftedgeautolaunch", "msedge", "chrome", "opera", "brave", "firefox", "vivaldi",
        }),
        new(StartupAdvice.Suggest, "Chat: abra quando for usar", new[]
        {
            "discord", "teams", "skype", "zoom", "slack", "telegram", "whatsapp", "qqnt", "qq", "wechat", "rave",
        }),
        new(StartupAdvice.Suggest, "Launcher: abre sozinho quando você inicia o jogo", new[]
        {
            "steam", "epicgameslauncher", "eadesktop", "origin", "ubisoft", "upc", "battle.net", "riotclient", "gog galaxy",
            "rockstar", "robloxplayer",
        }),
        new(StartupAdvice.Suggest, "Gravação ou overlay: abra quando for gravar", new[]
        {
            "medal", "overwolf", "outplayed", "obs", "obs64", "streamlabs", "xsplit",
        }),
        new(StartupAdvice.Suggest, "Música ou nuvem: abra quando for usar", new[]
        {
            "spotify", "itunes", "onedrive", "dropbox", "googledrive", "google drive", "icloud",
        }),
        new(StartupAdvice.Suggest, "Máquina virtual: pesa muito em segundo plano", new[] { "docker", "virtualbox", "vmware" }),
        new(StartupAdvice.Suggest, "Painel de vídeo: as configurações valem sem ele aberto", new[]
        {
            "intel graphics", "intel® graphics", "igcctray", "igfxtray",
        }),
        new(StartupAdvice.Suggest, "Não precisa abrir com o Windows", new[]
        {
            "p3ninha", "noping", "exitlag", "ccleaner", "adobegcinvoker", "adobe", "acrobat", "creative cloud", "jusched",
            "utorrent", "qbittorrent", "bittorrent", "cortana", "spline", "figma", "notion",
        }),
    };

    /// <summary>
    /// Classifica pelo nome do item e pelo arquivo que ele abre. Arquivo que não existe mais vira "Pode desligar"
    /// (o Windows tenta abrir e falha a cada inicialização).
    /// </summary>
    public static StartupVerdict Classify(string? name, string? exePath, bool fileMissing = false, bool notAProgram = false)
    {
        if (IsIntelPanel(exePath)) return new StartupVerdict(StartupAdvice.Decide, "Painel opcional da Intel. Ajuste em Diagnóstico.");
        if (notAProgram) return new StartupVerdict(StartupAdvice.Suggest, "Não é um programa: o Windows tenta abrir e falha");
        var item = (name ?? "").Trim().ToLowerInvariant();
        var file = string.IsNullOrWhiteSpace(exePath) ? "" : Path.GetFileNameWithoutExtension(exePath.Trim()).ToLowerInvariant();
        var folder = string.IsNullOrWhiteSpace(exePath) ? "" : (Path.GetDirectoryName(exePath.Trim()) ?? "").ToLowerInvariant();
        foreach (var rule in Rules)
        {
            foreach (var key in rule.Keys)
            {
                bool hit = key.Length >= 5
                    ? item.Contains(key) || file.Contains(key) || (rule.Advice == StartupAdvice.Keep && folder.Contains(key))
                    : item == key || file == key;
                if (hit) return new StartupVerdict(rule.Advice, rule.Reason);
            }
        }
        return fileMissing
            ? new StartupVerdict(StartupAdvice.Suggest, "O programa não existe mais")
            : new StartupVerdict(StartupAdvice.Decide, "Programa que o HIDRA não conhece");
    }

    /// <summary>
    /// Memória que esses programas usam agora (processos abertos do mesmo arquivo). Só um retrato do momento: o que eles
    /// gastariam depois do próximo reinício é parecido, não igual.
    /// </summary>
    public static long MemoryNow(IEnumerable<string?> exePaths, IEnumerable<ProcessSnapshot> processes)
    {
        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in exePaths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            try { exes.Add(Path.GetFullPath(p)); } catch { }
        }
        if (exes.Count == 0) return 0;
        long total = 0;
        foreach (var p in processes)
        {
            if (string.IsNullOrWhiteSpace(p.ExePath)) continue;
            string full;
            try { full = Path.GetFullPath(p.ExePath); } catch { continue; }
            if (exes.Contains(full)) total += Math.Max(0, p.MemoryBytes);
        }
        return total;
    }
}

/// <summary>
/// Tarefas agendadas de inicialização de outros programas (P3ninha, NoPing...) que a Inicialização e o Modo de Jogo podem
/// ligar e desligar. Nunca as do Windows (\Microsoft\...) fora do catálogo, nunca as do próprio Hermes (\BlackHole\...).
/// O caminho vai como argumento do schtasks (sem shell); aspas e controles são recusados.
/// </summary>
public static class StartupTaskRules
{
    public static bool IsAllowed(string? path) =>
        path is { Length: > 1 and <= 260 } &&
        path[0] == '\\' && !path.EndsWith('\\') &&
        !path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) &&
        !path.StartsWith(@"\BlackHole\", StringComparison.OrdinalIgnoreCase) &&
        !path.Contains("..", StringComparison.Ordinal) && !path.Contains('"') && !path.Contains('/') &&
        !path.Any(char.IsControl);
}

public static class FirmwareMatch
{
    // Só comparar o formato Dell conhecido. Números de pacote de outros fabricantes não são versões de BIOS.
    public static int? CompareDell(string? maker, string? current, string title)
    {
        if (maker?.Trim() != "Dell Inc." || !Version.TryParse(current, out var installed) || installed.Revision != -1 ||
            installed.Build < 0 || !title.StartsWith("Dell", StringComparison.OrdinalIgnoreCase)) return null;
        var match = System.Text.RegularExpressions.Regex.Match(title, @"\(0\.(\d+\.\d+\.\d+)\)\s*$");
        return match.Success && Version.TryParse(match.Groups[1].Value, out var offered) ? offered.CompareTo(installed) : null;
    }

    public static IEnumerable<string> SystemIds(string[] compatible, string[] hardware) =>
        compatible.Contains(@"UEFI\CC_00010001", StringComparer.OrdinalIgnoreCase)
            ? hardware.Where(id => id.StartsWith(@"UEFI\RES_{", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(id.Split('&')[0].Substring(9), "B", out _))
            : Array.Empty<string>();
}
