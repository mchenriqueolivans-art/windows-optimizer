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

    [System.Text.Json.Serialization.JsonIgnore]
    public string? RecoveryNote { get; private set; }

    /// <summary>Avisos de uma restauração dos backups antigos, mostrados uma vez (ex.: plano de energia inválido descartado, R16).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<string> PendingRestoreNotes { get; } = new();

    public static string BackupPathFor(string path) => Path.GetFullPath(path) + ".copia";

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

    /// <summary>Tema: "hermes" (branco e azul) ou "singularity" (preto, roxo e neon). Troca no clique da logo do topo.</summary>
    public string Theme { get; set; } = ThemeColors.HermesId;

    /// <summary>Idioma da interface (Configurações > Aplicativo): pt, en, es, hi, ja ou ko.</summary>
    public string Language { get; set; } = "pt";

    /// <summary>Ligado pela Etapa 2 (Otimizar): o app segura o timer do sistema em 0,5 ms enquanto roda. Desligado no Desfazer.</summary>
    public bool HighTimerResolution { get; set; }

    /// <summary>DNS escolhido no cartão da página Otimizar (cloudflare, google…). Nulo = automático: a etapa 1 mede e usa o mais rápido.</summary>
    public string? DnsProvider { get; set; }

    /// <summary>Manutenção Programada: quando roda, o que faz e o histórico das últimas rodadas.</summary>
    public MaintenanceSettings Maintenance { get; set; } = new();

    /// <summary>Valores de antes das correções de um clique do Diagnóstico (para "Desfazer correções").</summary>
    public List<QuickFixBackup> QuickFixBackups { get; set; } = new();

    public static AppSettings Load() => LoadFrom(FilePath);

    public static AppSettings LoadFrom(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath)) return new AppSettings { _storagePath = fullPath };
        try
        {
            var settings = Parse(fullPath);
            settings._storagePath = fullPath;
            settings._mainKnownGood = true;
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Recover(fullPath, ex);
        }
    }

    private static AppSettings Parse(string path) =>
        JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path))
        ?? throw new JsonException("O arquivo não contém configurações válidas.");

    /// <summary>
    /// Arquivo corrompido: ele é guardado à parte (<c>.corrompido-data</c>), e as configurações voltam da cópia da última
    /// gravação boa; sem cópia válida, recomeçam (ciclo no botão 1). Só fica travado se nem guardar à parte for possível.
    /// </summary>
    private static readonly object RecoverGate = new();

    private static AppSettings Recover(string fullPath, Exception error)
    {
        // A janela e a leitura inicial (em segundo plano) podem abrir o arquivo ao mesmo tempo: só uma recupera.
        lock (RecoverGate)
        {
            try
            {
                var again = Parse(fullPath);
                again._storagePath = fullPath;
                again._mainKnownGood = true;
                return again;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { }
            return RecoverLocked(fullPath, error);
        }
    }

    private static AppSettings RecoverLocked(string fullPath, Exception error)
    {
        var aside = fullPath + ".corrompido-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        for (var suffix = 2; File.Exists(aside); suffix++) aside = fullPath + ".corrompido-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + suffix;
        // Renomeia pelo handle da pasta (R2): uma junção no caminho nunca faz o administrador renomear outro arquivo.
        try { if (File.Exists(fullPath)) SafeUserFiles.RenameWithinFolder(fullPath, Path.GetFileName(aside)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AppSettings
            {
                _storagePath = fullPath,
                LoadFailure = "O arquivo de configurações está danificado e não pôde ser guardado à parte; feche o que estiver usando " +
                              "a pasta e abra o Hermes Optimizer de novo. " + error.Message,
            };
        }

        var backup = BackupPathFor(fullPath);
        AppSettings settings;
        try
        {
            settings = File.Exists(backup) ? Parse(backup) : throw new FileNotFoundException();
            settings.RecoveryNote = "Configurações recuperadas da última cópia.";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            settings = new AppSettings { RecoveryNote = "Configurações recomeçadas." };
        }
        settings._storagePath = fullPath;
        try { settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* grava na próxima vez */ }
        return settings;
    }

    /// <summary>Verdadeiro quando o arquivo principal tem uma gravação válida, que vira a cópia antes da próxima.</summary>
    private bool _mainKnownGood;

    public void Save() => SaveTo(_storagePath ?? FilePath);

    /// <summary>
    /// Grava as configurações. O app roda como administrador e a pasta é do usuário (%AppData%): tudo passa pelo
    /// handle da pasta aberta sem seguir redirecionamento e conferida dentro do perfil (auditoria R2,
    /// <see cref="SafeUserFiles"/>). Uma junção plantada no caminho faz a gravação falhar, nunca ir para outro lugar.
    /// </summary>
    public void SaveTo(string path)
    {
        if (LoadFailure is not null)
            throw new InvalidOperationException("As configurações estão em estado de recuperação; nada é gravado por cima do arquivo original.");

        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (directory is null) throw new InvalidOperationException("O caminho das configurações é inválido.");
        var name = Path.GetFileName(fullPath);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true });
        using var folder = SafeUserFiles.OpenFolder(directory, create: true);
        // A gravação boa anterior vira a cópia de recuperação.
        if (_mainKnownGood && folder.Exists(name))
        {
            try { folder.WriteAtomic(Path.GetFileName(BackupPathFor(fullPath)), folder.ReadAllBytes(name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* sem cópia nova; a anterior fica */ }
        }
        folder.WriteAtomic(name, bytes);
        _mainKnownGood = true;
    }
}
