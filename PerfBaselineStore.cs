using System.IO;

namespace ResetExplode;

/// <summary>
/// Guarda o "antes" do teste de desempenho de forma durável — na mesma pasta do diário (fora do app e do perfil),
/// então ele sobrevive ao reinício que a otimização pode pedir. Medir depois, já reiniciado, acha o antes aqui.
/// </summary>
public static class PerfBaselineStore
{
    private const string FileName = "benchmark-antes.bhse";
    private static string FilePath => Path.Combine(RestoreRuntime.Root, FileName);

    public static void Save(PerfSnapshot snapshot) => DurableFile.WriteAllText(FilePath, snapshot.Serialize());

    public static PerfSnapshot? Load()
    {
        try { return File.Exists(FilePath) ? PerfSnapshot.Parse(File.ReadAllText(FilePath)) : null; }
        catch (Exception) { return null; }
    }

    public static void Clear()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (Exception) { /* já não existe ou sem acesso: tudo bem */ }
    }
}
