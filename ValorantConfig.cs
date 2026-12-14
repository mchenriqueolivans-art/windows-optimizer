using System.Globalization;
using System.IO;

namespace ResetExplode;

/// <summary>
/// O que o Diagnóstico leu da configuração do VALORANT (conta usada por último). Nulo em cada campo = não estava no
/// arquivo (o jogo não grava o que está no padrão, e o padrão não é inventado aqui).
/// </summary>
/// <param name="Scalability">Grupos <c>sg.*</c> de [ScalabilityGroups] → nível do Unreal (0 baixo, 1 médio, 2 alto, 3 épico).</param>
/// <param name="FpsCapOn">"Limitar FPS sempre" (<c>EAresBoolSettingName::LimitFramerateAlways</c>).</param>
/// <param name="FpsCap">O limite (<c>EAresFloatSettingName::MaxFramerateAlways</c>).</param>
/// <param name="ReadOnly">O GameUserSettings.ini da conta está marcado como somente leitura.</param>
/// <param name="Accounts">Quantas contas com configuração existem neste PC.</param>
public sealed record ValorantReading(
    IReadOnlyDictionary<string, int> Scalability,
    bool? VSync,
    bool? FpsCapOn,
    double? FpsCap,
    bool ReadOnly,
    int Accounts);

/// <summary>Uma pasta de conta (<c>&lt;uuid&gt;-&lt;região&gt;</c>) que tem WindowsClient\GameUserSettings.ini.</summary>
public sealed record ValorantAccountFolder(string Name, DateTime Written);

/// <summary>
/// Configuração do VALORANT (Fase 1, 5 Dez 2026): SÓ LEITURA. Acha a conta usada por último e lê os gráficos
/// (GameUserSettings.ini) e a trava de FPS (RiotUserSettings.ini). Nunca grava nada na pasta do jogo nem toca em
/// processo da Riot. A parte pura (escolha da conta e leitura do texto) é testada; <see cref="Read"/> só abre arquivos.
/// </summary>
public static class ValorantConfig
{
    public const string ShooterSection = "/Script/ShooterGame.ShooterGameUserSettings";
    public const string ScalabilitySection = "ScalabilityGroups";
    public const string FpsCapOnKey = "EAresBoolSettingName::LimitFramerateAlways";
    public const string FpsCapKey = "EAresFloatSettingName::MaxFramerateAlways";

    /// <summary>Arquivos de configuração são pequenos (o maior, com a mira, tem ~60 KB). Acima disso não lê.</summary>
    private const long MaxFileBytes = 1024 * 1024;

    /// <summary>%LOCALAPPDATA%\VALORANT\Saved\Config.</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VALORANT", "Saved", "Config");

    /// <summary>
    /// A conta que o jogo usou por último: a pasta que começa com o <c>LastKnownUser</c> do RiotLocalMachine.ini. Sem ele
    /// (ou sem pasta que bata), a que teve o GameUserSettings.ini gravado por último. Nula quando não há conta. Puro.
    /// </summary>
    public static string? PickAccount(IReadOnlyList<ValorantAccountFolder> folders, string? lastKnownUser)
    {
        if (folders.Count == 0) return null;
        var user = lastKnownUser?.Trim();
        if (!string.IsNullOrEmpty(user))
        {
            // <uuid>-<região>: depois do id vem só a região (sem outro "-"), então um pedaço do id não casa com outra pasta.
            var match = folders.Where(f => f.Name.Length > user.Length + 1 && f.Name.StartsWith(user + "-", StringComparison.OrdinalIgnoreCase) &&
                                           !f.Name[(user.Length + 1)..].Contains('-'))
                .OrderByDescending(f => f.Written).FirstOrDefault();
            if (match is not null) return match.Name;
        }
        return folders.OrderByDescending(f => f.Written).ThenBy(f => f.Name, StringComparer.Ordinal).First().Name;
    }

    /// <summary>Os pares chave=valor de uma seção do .ini (seção nula = o arquivo todo). Primeira ocorrência vale. Puro.</summary>
    public static IReadOnlyDictionary<string, string> Section(string? text, string? section)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(text)) return result;
        bool inside = section is null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                if (section is not null) inside = string.Equals(line[1..^1].Trim(), section, StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inside) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            result.TryAdd(line[..eq].Trim(), line[(eq + 1)..].Trim());
        }
        return result;
    }

    /// <summary>Monta a leitura a partir do texto dos dois arquivos (o da Riot pode faltar). Puro.</summary>
    public static ValorantReading Parse(string gameUserSettings, string? riotUserSettings, bool readOnly, int accounts)
    {
        var scalability = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in Section(gameUserSettings, ScalabilitySection))
            if (key.StartsWith("sg.", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) && level is >= 0 and <= 4)
                scalability[key] = level;
        var shooter = Section(gameUserSettings, ShooterSection);
        var riot = Section(riotUserSettings, null); // [Settings]; as chaves EAres* não se repetem em outra seção
        return new ValorantReading(scalability, Bool(shooter, "bUseVSync"), Bool(riot, FpsCapOnKey), Number(riot, FpsCapKey),
            readOnly, accounts);
    }

    private static bool? Bool(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : null;

    private static double? Number(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) &&
        double.IsFinite(n) ? n : null;

    /// <summary>
    /// Lê a configuração da conta usada por último. Nulo quando o VALORANT não tem configuração neste PC ou não deu para
    /// ler (o Diagnóstico simplesmente não mostra nada). Só abre arquivos para leitura, com o jogo podendo gravar ao lado.
    /// </summary>
    /// <summary>GameUserSettings.ini da conta usada por último (nulo se não houver).</summary>
    public static string? ActiveGameFile(string? root = null)
    {
        try
        {
            root ??= DefaultRoot;
            if (!Directory.Exists(root)) return null;
            var folders = new List<ValorantAccountFolder>();
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var file = Path.Combine(dir, "WindowsClient", "GameUserSettings.ini");
                if (File.Exists(file)) folders.Add(new ValorantAccountFolder(Path.GetFileName(dir), File.GetLastWriteTimeUtc(file)));
            }
            var machine = ReadText(Path.Combine(root, "WindowsClient", "RiotLocalMachine.ini"));
            var account = PickAccount(folders, Section(machine, "UserInfo").GetValueOrDefault("LastKnownUser"));
            return account is null ? null : Path.Combine(root, account, "WindowsClient", "GameUserSettings.ini");
        }
        catch { return null; }
    }

    /// <summary>
    /// O caminho, recalculado a partir da raiz, quando <paramref name="filePath"/> é o GameUserSettings.ini de UMA conta
    /// (<c>raiz\&lt;conta&gt;\WindowsClient\GameUserSettings.ini</c>); nulo para qualquer outro caminho. Serve para o
    /// Desfazer devolver a config de todas as contas, não só a usada por último. Puro.
    /// </summary>
    public static string? AccountGameFile(string filePath, string? root = null)
    {
        try
        {
            var full = Path.GetFullPath(filePath);
            var baseDir = Path.GetFullPath(root ?? DefaultRoot).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(Path.GetFileName(full), "GameUserSettings.ini", StringComparison.OrdinalIgnoreCase)) return null;
            var client = Path.GetDirectoryName(full);
            if (client is null || !string.Equals(Path.GetFileName(client), "WindowsClient", StringComparison.OrdinalIgnoreCase)) return null;
            var account = Path.GetDirectoryName(client);
            if (account is null || !string.Equals(Path.GetDirectoryName(account), baseDir, StringComparison.OrdinalIgnoreCase)) return null;
            var name = Path.GetFileName(account);
            if (name.Length == 0 || string.Equals(name, "WindowsClient", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.Combine(baseDir, name, "WindowsClient", "GameUserSettings.ini");
        }
        catch { return null; }
    }

    public static ValorantReading? Read(string? root = null)
    {
        try
        {
            root ??= DefaultRoot;
            if (!Directory.Exists(root)) return null;
            var folders = new List<ValorantAccountFolder>();
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var file = Path.Combine(dir, "WindowsClient", "GameUserSettings.ini");
                if (File.Exists(file)) folders.Add(new ValorantAccountFolder(Path.GetFileName(dir), File.GetLastWriteTimeUtc(file)));
            }
            var machine = ReadText(Path.Combine(root, "WindowsClient", "RiotLocalMachine.ini"));
            var account = PickAccount(folders, Section(machine, "UserInfo").GetValueOrDefault("LastKnownUser"));
            if (account is null) return null;
            var gameFile = Path.Combine(root, account, "WindowsClient", "GameUserSettings.ini");
            var game = ReadText(gameFile);
            if (game is null) return null;
            var readOnly = (File.GetAttributes(gameFile) & FileAttributes.ReadOnly) != 0;
            return Parse(game, ReadText(Path.Combine(root, account, "Windows", "RiotUserSettings.ini")), readOnly, folders.Count);
        }
        catch { return null; }
    }

    private static string? ReadText(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileBytes) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch { return null; }
    }
}
