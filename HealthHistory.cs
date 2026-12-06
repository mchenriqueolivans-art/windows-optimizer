using System.IO;
using System.Text.Json;

namespace ResetExplode;

/// <summary>
/// Histórico da nota de Saúde geral, só com notas MEDIDAS neste PC (nunca inventadas). Guarda um ponto quando a nota
/// muda ou, se ficou igual, no máximo um a cada 6 horas; mantém os últimos 30. Fica em %LOCALAPPDATA%\BlackHole.
/// </summary>
public static class HealthHistory
{
    public sealed record Sample(DateTime At, int Score);

    public const int MaxSamples = 30;
    private const long MaxFileBytes = 256 * 1024;
    public static readonly TimeSpan SameScoreGap = TimeSpan.FromHours(6);

    public static string DefaultFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BlackHole", "saude.json");

    /// <summary>Devolve a lista com a nota nova (ou a mesma lista, se não precisa guardar). Nota fora de 0–100 é ignorada.</summary>
    public static IReadOnlyList<Sample> Add(IReadOnlyList<Sample> history, DateTime at, int score)
    {
        if (score is < 0 or > 100) return history;
        var last = history.Count > 0 ? history[^1] : null;
        if (last is not null && last.Score == score && at - last.At < SameScoreGap) return history;
        var list = history.ToList();
        list.Add(new Sample(at, score));
        return list.Count > MaxSamples ? list.Skip(list.Count - MaxSamples).ToList() : list;
    }

    public static IReadOnlyList<Sample> Load(string? file = null)
    {
        try
        {
            // App elevado numa pasta do perfil: lê pelo handle da pasta, sem seguir junção nem link (auditoria R2).
            var path = Path.GetFullPath(file ?? DefaultFile);
            using var folder = SafeUserFiles.OpenFolder(Path.GetDirectoryName(path)!, create: false);
            var name = Path.GetFileName(path);
            if (!folder.Exists(name)) return Array.Empty<Sample>();
            var list = JsonSerializer.Deserialize<List<Sample>>(folder.ReadAllBytes(name, MaxFileBytes)) ?? new List<Sample>();
            return list.Where(s => s.Score is >= 0 and <= 100).OrderBy(s => s.At).TakeLast(MaxSamples).ToList();
        }
        catch { return Array.Empty<Sample>(); } // arquivo estragado: começa de novo, sem travar o app
    }

    public static void Save(IReadOnlyList<Sample> history, string? file = null)
    {
        try
        {
            // Gravação atômica pelo handle da pasta, temporário de nome aleatório, sem seguir redirecionamento (R2).
            SafeUserFiles.WriteAllText(file ?? DefaultFile, JsonSerializer.Serialize(history));
        }
        catch { /* sem disco gravável: o gráfico só não guarda o ponto */ }
    }
}
