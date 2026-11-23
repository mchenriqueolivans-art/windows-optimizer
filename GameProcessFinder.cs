namespace ResetExplode;

/// <summary>
/// Reconhece o processo de um jogo pelo caminho: o executável exato ou qualquer executável dentro da pasta do jogo.
/// Puro (sem acesso ao Windows), usado pelo <see cref="GameLauncher"/> e pelo Modo de Jogo.
/// </summary>
public static class GameProcessFinder
{
    /// <summary>
    /// Verdadeiro quando <paramref name="processPath"/> é o <paramref name="gameExe"/> ou fica dentro de <paramref name="installDir"/>.
    /// Com <paramref name="requireSpecificDir"/>, uma pasta genérica demais ("C:\Jogos", "C:\Program Files") não vale.
    /// </summary>
    public static bool Matches(string? processPath, string? installDir, string? gameExe, bool requireSpecificDir = true)
    {
        if (string.IsNullOrWhiteSpace(processPath)) return false;
        if (!string.IsNullOrWhiteSpace(gameExe) && GameModeCatalog.SamePath(processPath, gameExe)) return true;
        if (requireSpecificDir && !GameModeCatalog.IsSpecificGameDirectory(installDir)) return false;
        return GameModeCatalog.IsUnder(processPath, installDir);
    }

    /// <summary>
    /// Melhor processo do jogo numa fotografia: o executável exato vence; depois, o que tem janela; depois, o que usa mais memória.
    /// Ajudantes conhecidos (anti-cheat, relatório de erro) nunca são escolhidos.
    /// </summary>
    public static ProcessSnapshot? Find(IReadOnlyList<ProcessSnapshot>? processes, string? installDir, string? gameExe)
    {
        if (processes == null) return null;
        return processes
            .Where(p => p != null && p.Pid > 4 && Matches(p.ExePath, installDir, gameExe))
            .Where(p => GameModeCatalog.ProtectedGroupOf(GameModeCatalog.Normalize(p.Name), p.ExePath) == null)
            .OrderByDescending(p => !string.IsNullOrWhiteSpace(gameExe) && GameModeCatalog.SamePath(p.ExePath, gameExe))
            .ThenByDescending(p => p.HasVisibleWindow)
            .ThenByDescending(p => p.MemoryBytes)
            .ThenBy(p => p.Pid)
            .FirstOrDefault();
    }
}
