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
            var path = file ?? DefaultFile;
            if (!File.Exists(path)) return Array.Empty<Sample>();
            var list = JsonSerializer.Deserialize<List<Sample>>(File.ReadAllText(path)) ?? new List<Sample>();
            return list.Where(s => s.Score is >= 0 and <= 100).OrderBy(s => s.At).TakeLast(MaxSamples).ToList();
        }
        catch { return Array.Empty<Sample>(); } // arquivo estragado: começa de novo, sem travar o app
    }

    public static void Save(IReadOnlyList<Sample> history, string? file = null)
    {
        try
        {
            var path = file ?? DefaultFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(history));
            File.Move(tmp, path, overwrite: true);
        }
        catch { /* sem disco gravável: o gráfico só não guarda o ponto */ }
    }
}
