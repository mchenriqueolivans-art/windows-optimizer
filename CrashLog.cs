using System.IO;
using System.Text;

namespace ResetExplode;

/// <summary>Registro de erros inesperados em <c>%LocalAppData%\BlackHole\erros</c>, um arquivo por erro.</summary>
public static class CrashLog
{
    public static string DefaultFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BlackHole", "erros");

    /// <summary>Grava o erro e devolve o caminho; nulo se nem isso foi possível.</summary>
    public static string? Write(string folder, Exception error, string source, DateTimeOffset now)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var name = "erro-" + now.UtcDateTime.ToString("yyyyMMdd-HHmmss");
            var path = Path.Combine(folder, name + ".txt");
            for (var suffix = 2; File.Exists(path); suffix++) path = Path.Combine(folder, $"{name}-{suffix}.txt");
            var text = new StringBuilder()
                .AppendLine("BLACK HOLE · erro inesperado")
                .AppendLine("Data (UTC): " + now.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss"))
                .AppendLine("Origem: " + source)
                .AppendLine("Versão: " + (typeof(CrashLog).Assembly.GetName().Version?.ToString() ?? "?"))
                .AppendLine()
                .AppendLine(error.ToString());
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(true)))
                writer.Write(text.ToString());
            return path;
        }
        catch (Exception) { return null; }
    }
}
