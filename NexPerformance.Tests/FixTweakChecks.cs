using ResetExplode;
using static RestoreTestData;

/// <summary>
/// Correções da auditoria (AJUSTES/BUGS/SEGURANCA) nos ajustes do Windows e no Modo de Jogo. Só simulações:
/// nada aqui altera o Windows, fecha processos ou executa programas.
/// </summary>
static class FixTweakChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        Memory(check);
    }

    /// <summary>Pasta do código (onde está o ResetExplode.csproj), para conferir o que não dá para exercitar sem o Windows.</summary>
    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ResetExplode.csproj"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Pasta do código não encontrada.");
    }

    private static string Source(string file) => File.ReadAllText(Path.Combine(SourceRoot(), file));

    // --- C1 / BUGS 8: liberar memória sem abrir processo nenhum ------------------------------------
    private sealed class FakeMemory : IMemoryBackend
    {
        public long Available { get; set; } = 1000;
        public int Purges { get; private set; }
        public int Status { get; set; }
        public long AvailableBytes() => Available;
        public int PurgeStandbyList() { Purges++; Available += 500; return Status; }
        public void Settle() { }
    }

    private static void Memory(Action<bool, string> check)
    {
        var memory = new FakeMemory();
        var result = Optimizer.CleanMemory(memory);
        var refused = Optimizer.CleanMemory(new FakeMemory { Status = unchecked((int)0xC0000061) });
        check(memory.Purges == 1 && result.StandbyPurged && result.Trimmed == 0 && result.FreedBytes == 500 &&
              !refused.StandbyPurged && refused.StandbyError!.Contains("C0000061"),
            "Fix C1: freeing memory only purges the standby list and reports a refused purge");
        var optimizer = Source("Optimizer.cs");
        check(!optimizer.Contains("EmptyWorkingSet", StringComparison.Ordinal) && !optimizer.Contains("GetProcesses", StringComparison.Ordinal) &&
              !optimizer.Contains("OpenProcess(", StringComparison.Ordinal) && !optimizer.Contains("p.Handle", StringComparison.Ordinal),
            "Fix C1: the memory step never opens another process (no working-set trim of the game, anti-cheat or audio)");
    }
}
