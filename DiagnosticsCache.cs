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
    public const int CurrentVersion = 3;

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
        WithLive(enabledStartupCount, null);

    /// <summary>
    /// Os achados guardados com o que muda entre aberturas lido agora: a inicialização e, quando informados, os achados
    /// do VALORANT (os guardados com o prefixo <see cref="PcDiagnostics.ValorantPrefix"/> saem; nulo = mantém os guardados).
    /// </summary>
    public IReadOnlyList<DiagnosticFinding> WithLive(int enabledStartupCount, IReadOnlyList<DiagnosticFinding>? games) =>
        Findings.Where(f => f.Id != "startup-heavy" &&
                            (games is null || (!f.Id.StartsWith(PcDiagnostics.ValorantPrefix, StringComparison.Ordinal) && f.Id != PcDiagnostics.BitLockerId)))
            .Concat(PcDiagnostics.AnalyzeStartup(enabledStartupCount))
            .Concat(games ?? System.Array.Empty<DiagnosticFinding>())
            .OrderByDescending(f => f.Severity).ThenByDescending(f => f.Id == PcDiagnostics.BitLockerId).ToList();

    public static DiagnosticsCache? Load(string? file = null)
    {
        try
        {
            // App elevado numa pasta do perfil: lê pelo handle da pasta, sem seguir junção nem link (auditoria R2).
            var path = Path.GetFullPath(file ?? DefaultFile);
            using var folder = SafeUserFiles.OpenFolder(Path.GetDirectoryName(path)!, create: false);
            var name = Path.GetFileName(path);
            return folder.Exists(name) ? JsonSerializer.Deserialize<DiagnosticsCache>(folder.ReadAllBytes(name, 4 * 1024 * 1024)) : null;
        }
        catch { return null; } // corrompido: só lê de novo
    }

    public static void Save(DiagnosticsCache cache, string? file = null)
    {
        try
        {
            // Gravação atômica pelo handle da pasta, temporário de nome aleatório, sem seguir redirecionamento (R2).
            SafeUserFiles.WriteAllText(file ?? DefaultFile, JsonSerializer.Serialize(cache));
        }
        catch { } // sem cache, só lê de novo na próxima vez
    }
}
