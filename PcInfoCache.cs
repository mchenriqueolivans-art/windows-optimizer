using System.IO;
using System.Text.Json;

namespace ResetExplode;

public sealed record CachedGpu(string Name, string Vendor, ulong VramBytes);

/// <summary>
/// Pedido do dono (3 Dez 2026): guardar as leituras que quase não mudam (Windows, CPU, placa-mãe, tipo de RAM, disco,
/// GPU) para o Dashboard abrir já preenchido, sem consultar o WMI toda vez. Vale enquanto o PC é o mesmo (nome, build
/// e revisão do Windows, nº de threads) e por no máximo 7 dias; depois disso, ou se algo mudou, lê de novo e regrava.
/// O que muda a toda hora (uso de CPU/RAM, espaço livre, rede, ping, temperatura) continua lido ao vivo.
/// Arquivo: pc-info.json na pasta de configurações (%AppData%\NexPerformance).
/// </summary>
public sealed record PcInfoCache
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public DateTimeOffset SavedAt { get; init; }
    public string Key { get; init; } = "";
    public DashboardFacts Facts { get; init; } = new();
    public List<CachedGpu> Gpus { get; init; } = new();

    public static string DefaultFile => Path.Combine(AppSettings.Folder, "pc-info.json");

    /// <summary>Identidade do PC para o cache: muda quando o Windows é atualizado, o PC é renomeado ou a CPU troca.</summary>
    public static string MakeKey(string machine, string build, int revision, int threads) =>
        $"{machine.Trim().ToUpperInvariant()}|{build.Trim()}|{revision}|{threads}";

    /// <summary>Leitura rápida (registro), sem WMI.</summary>
    public static string ReadCurrentKey()
    {
        string build = "";
        int revision = 0;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            build = key?.GetValue("CurrentBuild") as string ?? "";
            revision = key?.GetValue("UBR") is int ubr ? ubr : 0;
        }
        catch { }
        return MakeKey(Environment.MachineName, build, revision, Environment.ProcessorCount);
    }

    /// <summary>Serve para preencher a tela: mesmo PC (a idade não importa aqui).</summary>
    public bool Matches(string key) => Version == CurrentVersion && Key == key;

    /// <summary>Pode dispensar a nova leitura: mesmo PC, salvo há menos de 7 dias e não "no futuro" (relógio voltou).</summary>
    public bool IsFresh(string key, DateTimeOffset now) =>
        Matches(key) && now >= SavedAt && now - SavedAt < MaxAge;

    public static PcInfoCache? Load(string? file = null)
    {
        try
        {
            // App elevado numa pasta do perfil: lê pelo handle da pasta, sem seguir junção nem link (auditoria R2).
            var path = Path.GetFullPath(file ?? DefaultFile);
            using var folder = SafeUserFiles.OpenFolder(Path.GetDirectoryName(path)!, create: false);
            var name = Path.GetFileName(path);
            return folder.Exists(name) ? JsonSerializer.Deserialize<PcInfoCache>(folder.ReadAllBytes(name, 4 * 1024 * 1024)) : null;
        }
        catch { return null; } // cache corrompido: só lê de novo
    }

    public static void Save(PcInfoCache cache, string? file = null)
    {
        try
        {
            // Gravação atômica pelo handle da pasta, temporário de nome aleatório, sem seguir redirecionamento (R2).
            SafeUserFiles.WriteAllText(file ?? DefaultFile, JsonSerializer.Serialize(cache));
        }
        catch { } // sem cache, o app só lê de novo na próxima abertura
    }
}
