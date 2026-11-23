using System.IO;
using System.Text.Json;

namespace ResetExplode;

public sealed record BenchRun(DateTime Date, double? Multi, double? Single, bool Sustained, string Cpu);

/// <summary>Resultado dos benchmarks de jogo (Test = "gpu", "sim" ou "mem"). Score é usado para a barra do histórico.</summary>
public sealed record BenchRecord(DateTime Date, string Test, double Score, string Summary);

/// <summary>Programa extra que abre antes do jogo (ex.: ferramenta de comando/monitoramento) e pode fechar junto com ele.</summary>
public sealed class HelperProgram
{
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public bool CloseWithGame { get; set; } = true;
    public string Display => System.IO.Path.GetFileName(Path) + (string.IsNullOrWhiteSpace(Args) ? "" : " " + Args);
}

/// <summary>Perfil de um jogo na aba RESET JOGOS: desempenho, argumentos de gráficos e programas auxiliares.</summary>
public sealed class GameProfile
{
    public string Priority { get; set; } = "normal";   // normal | above | high
    public bool HighPerfPlan { get; set; }
    public bool GpuHigh { get; set; }
    public bool DisableFso { get; set; }
    public string? ExePath { get; set; }
    public string WinMode { get; set; } = "default";   // default | full | borderless | window
    public string Res { get; set; } = "default";       // default | 1280x720 | 1920x1080 | 2560x1440 | 3840x2160
    public int Hz { get; set; }                        // 0 = não definir
    public string Style { get; set; } = "source";      // source | unity | unreal
    public string Extra { get; set; } = "";
    public List<HelperProgram> Helpers { get; set; } = new();
}

/// <summary>Jogo adicionado à mão (qualquer .exe).</summary>
public sealed class CustomGame
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string Args { get; set; } = "";
}

/// <summary>Configurações em %AppData%\NexPerformance.</summary>
public sealed class AppSettings
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NexPerformance");
    private static string FilePath => Path.Combine(Folder, "settings.json");
    private string? _storagePath;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? LoadFailure { get; private set; }

    public OptimizationLifecycle OptimizationWorkflow { get; set; } = new();

    // RESET BENCH: últimos resultados (mais recente primeiro)
    public List<BenchRun> BenchRuns { get; set; } = new();
    public List<BenchRecord> BenchRecords { get; set; } = new();

    // OTIMIZAR: valores originais dos ajustes do Windows antes da primeira alteração ("<ausente>" = não existia)
    public Dictionary<string, string?> TweakBackup { get; set; } = new();
    /// <summary>ComDB original (reservas de números COM) guardado pelo antigo RESET MAKER. A tela foi removida; o valor continua aqui só para não se perder do settings.json de quem já tinha usado.</summary>
    public byte[]? ComDbBackup { get; set; }
    /// <summary>Programas de inicialização removidos, para "Restaurar removidos".</summary>
    public List<StartupBackup> StartupRemoved { get; set; } = new();

    // RESET JOGOS
    public Dictionary<string, GameProfile> GameProfiles { get; set; } = new();
    /// <summary>Valores anteriores de preferências temporárias do launcher, restaurados no fim da sessão ou na próxima abertura.</summary>
    public Dictionary<string, GamePreferenceBackup> GamePreferenceBackups { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<CustomGame> CustomGames { get; set; } = new();
    /// <summary>Jogo do Modo de Jogo: chave da biblioteca ("Loja:id") ou "exe:caminho" de um jogo aberto fora dela.</summary>
    public string? GameModeGameKey { get; set; }

    // Aparência
    public bool LightTheme { get; set; }

    public static AppSettings Load() => LoadFrom(FilePath);

    public static AppSettings LoadFrom(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath)) return new AppSettings { _storagePath = fullPath };
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(fullPath))
                ?? throw new JsonException("O arquivo não contém configurações válidas.");
            settings._storagePath = fullPath;
            return settings;
        }
        catch (Exception ex)
        {
            return new AppSettings
            {
                _storagePath = fullPath,
                LoadFailure = "O arquivo de configurações não pôde ser lido; o original foi preservado. " + ex.Message,
            };
        }
    }

    public void Save() => SaveTo(_storagePath ?? FilePath);

    public void SaveTo(string path)
    {
        if (LoadFailure is not null)
            throw new InvalidOperationException("As configurações estão em estado de recuperação; restaure um backup antes de salvar.");

        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (directory is null) throw new InvalidOperationException("O caminho das configurações é inválido.");
        Directory.CreateDirectory(directory);
        string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
