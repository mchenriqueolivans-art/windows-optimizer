using System.IO;
using System.Text;

namespace ResetExplode;

/// <summary>Registro de erros inesperados em <c>%LocalAppData%\BlackHole\erros</c>, um arquivo por erro.</summary>
public static class CrashLog
{
    public static string DefaultFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BlackHole", "erros");

    /// <summary>
    /// Grava o erro e devolve o caminho; nulo se nem isso foi possível. A pasta é do usuário e o app roda como
    /// administrador: o arquivo é criado NOVO pelo handle da pasta, sem seguir redirecionamento (auditoria R2).
    /// </summary>
    public static string? Write(string folder, Exception error, string source, DateTimeOffset now)
    {
        try
        {
            using var directory = SafeUserFiles.OpenFolder(folder, create: true);
            var name = "erro-" + now.UtcDateTime.ToString("yyyyMMdd-HHmmss");
            var text = new StringBuilder()
                .AppendLine("Hermes Optimizer · erro inesperado")
                .AppendLine("Data (UTC): " + now.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss"))
                .AppendLine("Origem: " + source)
                .AppendLine("Versão: " + (typeof(CrashLog).Assembly.GetName().Version?.ToString() ?? "?"))
                .AppendLine()
                .AppendLine(error.ToString());
            var bytes = new UTF8Encoding(true).GetPreamble().Concat(new UTF8Encoding(false).GetBytes(text.ToString())).ToArray();
            for (var suffix = 1; suffix <= 100; suffix++)
            {
                var file = suffix == 1 ? name + ".txt" : $"{name}-{suffix}.txt";
                try
                {
                    directory.CreateNew(file, bytes);
                    return Path.Combine(directory.FinalPath, file);
                }
                catch (IOException) when (directory.Exists(file)) { }
            }
            return null;
        }
        catch (Exception) { return null; }
    }
}
