using System.IO;
using System.Text.Json;

namespace ResetExplode;

/// <summary>
/// Pedido do dono (3 Dez 2026): "o otimizador tem que deixar o PC leve". O diagnóstico completo (WMI, log de eventos,
/// drivers) é lido uma vez e guardado por 24 h para o mesmo PC; abrir a página ou o Dashboard reaproveita. O botão
/// "Analisar de novo" lê na hora. Só a contagem da inicialização é refeita sempre (é barata e muda quando a pessoa
/// desliga itens). Arquivo: diagnostics.json na pasta de configurações.
/// </summary>
public sealed record DiagnosticsCache
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    /// <summary>2 (3 Dez 2026): correções de um clique e achados novos (gravação em segundo plano, plano de energia).</summary>
    public const int CurrentVersion = 2;

    public int Version { get; init; } = CurrentVersion;
    public DateTimeOffset SavedAt { get; init; }
    public string Key { get; init; } = "";
    public List<DiagnosticFinding> Findings { get; init; } = new();

    public static string DefaultFile => Path.Combine(AppSettings.Folder, "diagnostics.json");

    /// <summary>Vale para o mesmo PC (mesma chave do <see cref="PcInfoCache"/>), por 24 h, e nunca "no futuro".</summary>
    public bool IsFresh(string key, DateTimeOffset now) =>
        Version == CurrentVersion && Key == key && now >= SavedAt && now - SavedAt < MaxAge;

    /// <summary>Os achados guardados com a inicialização trocada pela contagem de agora.</summary>
    public IReadOnlyList<DiagnosticFinding> WithStartup(int enabledStartupCount) =>
        Findings.Where(f => f.Id != "startup-heavy")
            .Concat(PcDiagnostics.AnalyzeStartup(enabledStartupCount))
            .OrderByDescending(f => f.Severity).ToList();

    public static DiagnosticsCache? Load(string? file = null)
    {
        try
        {
            var path = file ?? DefaultFile;
            return File.Exists(path) ? JsonSerializer.Deserialize<DiagnosticsCache>(File.ReadAllText(path)) : null;
        }
        catch { return null; } // corrompido: só lê de novo
    }

    public static void Save(DiagnosticsCache cache, string? file = null)
    {
        try
        {
            var path = file ?? DefaultFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(cache));
            File.Move(temp, path, overwrite: true);
        }
        catch { } // sem cache, só lê de novo na próxima vez
    }
}
