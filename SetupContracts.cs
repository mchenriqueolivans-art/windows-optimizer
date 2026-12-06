using System.IO;

namespace ResetExplode;

// Tudo o que o instalador e o desinstalador fazem no Windows passa por estas interfaces.
// As implementações reais estão em SetupWindows.cs (só no app); os testes usam falsos em memória.

/// <summary>Arquivos e pastas. Apagar o que não existe é sucesso (o desinstalador pode rodar de novo depois de uma queda).</summary>
public interface IFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    long FileSize(string path);
    void CreateDirectory(string path);
    /// <summary>Copia sobrescrevendo, com troca atômica no destino (nunca deixa meio arquivo).</summary>
    void CopyFile(string source, string destination);
    void DeleteFile(string path);
    /// <summary>Apaga a pasta e tudo dentro. Lança se algo ficou (arquivo em uso).</summary>
    void DeleteDirectory(string path);
    /// <summary>Cria um arquivo de texto novo, sem nunca sobrescrever nem seguir um atalho já existente; devolve o caminho usado.</summary>
    string WriteNewTextFile(string directory, string fileName, string text);
}

/// <summary>Só a chave do programa em "Adicionar ou remover programas" (HKLM, visão 64 bits). Nada além dela.</summary>
public interface IRegistryWriter
{
    bool UninstallEntryExists(string keyName);
    void WriteUninstallEntry(string keyName, IReadOnlyList<RegistryValueSpec> values);
    void DeleteUninstallEntry(string keyName);
}

public interface IShortcutCreator
{
    void Create(ShortcutSpec shortcut);
}

public interface IProcessControl
{
    /// <summary>Fecha os processos cujo executável está dentro de <paramref name="directory"/>, menos o atual. Devolve quantos continuam abertos.</summary>
    int CloseInstances(string directory, int exceptProcessId);
}

public interface IScheduledTasks
{
    bool Exists(string taskName);
    /// <summary>Remover tarefa que não existe é sucesso.</summary>
    void Remove(string taskName);
}

public enum DeferredDeleteMethod { None, AfterExit, AtReboot, Failed }

public sealed record DeferredDeleteResult(DeferredDeleteMethod Method, string Detail);

/// <summary>Apaga pastas que o próprio processo ainda segura (o exe em execução) depois que ele sair.</summary>
public interface IDeferredDeleter
{
    DeferredDeleteResult Schedule(IReadOnlyList<string> directories);
}

public interface ISetupPrompt
{
    bool Confirm(string message);
    void Inform(string message, bool isError);
}

/// <summary>
/// Onde a camada de restauração guarda o que precisa sobreviver ao app: diário, restaurador copiado fora
/// da pasta do app e a tarefa de logon que termina uma restauração parcial.
/// </summary>
public sealed record RecoveryFootprint(string DataRoot, string RestorerExecutable, IReadOnlyList<string> TaskNames)
{
    public string RestorerDirectory => Path.GetDirectoryName(RestorerExecutable) ?? RestorerExecutable;
}

/// <summary>
/// Resultado de "restaurar tudo". <see cref="RemainingEntries"/> é quantos itens ainda estão como o app deixou
/// (-1 = não se sabe). Completo só com sucesso e nada restante: é a única condição em que o diário pode ir embora.
/// </summary>
public sealed record UninstallRestoreOutcome(bool Succeeded, string ReportText, int RemainingEntries)
{
    public bool Complete => Succeeded && RemainingEntries == 0;
}

/// <summary>O que a camada de restauração (ChangeJournal + RestoreEngine) precisa oferecer ao desinstalador.</summary>
public interface IRestoreAll
{
    RecoveryFootprint Footprint { get; }
    UninstallRestoreOutcome RunRestoreAll();
}

/// <summary>Tudo de que o instalador precisa, montado uma vez. Os testes montam com falsos.</summary>
public sealed class SetupEnvironment
{
    public required SetupLayout Layout { get; init; }
    public required IFileSystem Files { get; init; }
    public required IRegistryWriter Registry { get; init; }
    public required IShortcutCreator Shortcuts { get; init; }
    public required IProcessControl Processes { get; init; }
    public required IScheduledTasks Tasks { get; init; }
    public required IDeferredDeleter Deferred { get; init; }
    public required ISetupPrompt Prompt { get; init; }
    public required IRestoreAll Restore { get; init; }
    public required string CurrentExecutable { get; init; }
    public required int CurrentProcessId { get; init; }
    public required Version Version { get; init; }
    public required string DocumentsDirectory { get; init; }
    /// <summary>Raízes dentro das quais o desinstalador pode apagar uma pasta nossa: Arquivos de Programas e ProgramData.</summary>
    public required IReadOnlyList<string> RemovableRoots { get; init; }
    public Func<DateTime> Now { get; init; } = () => DateTime.Now;
}

public sealed record SetupResult(int ExitCode, string Message, IReadOnlyList<string> Problems, string? ReportPath = null);

/// <summary>Código de saída do instalador/desinstalador quando o Hermes Optimizer continua aberto rodando uma etapa.</summary>
public static class SetupBusy
{
    public const int ExitCode = 4;
    public const string Message =
        "O Hermes Optimizer está aberto rodando uma etapa e não fechou em 2 minutos; nada foi alterado. " +
        "Espere a etapa terminar, feche o programa e tente de novo.";
}

/// <summary>
/// Como o instalador fecha o app aberto: pede para fechar (WM_CLOSE), repete o pedido enquanto espera, e desiste depois
/// de <see cref="GracePeriod"/>. Nunca encerra o processo à força: o app recusa fechar no meio de uma etapa, e
/// matá-lo deixaria o Windows meio alterado, sem diário confirmado nem relatório (BUGS 7).
/// </summary>
public static class InstanceClosePolicy
{
    public static readonly TimeSpan GracePeriod = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan RepeatCloseEvery = TimeSpan.FromSeconds(10);

    /// <summary>Devolve quantas instâncias continuam abertas (0 = todas fecharam).</summary>
    public static int CloseAndWait(Action requestClose, Func<int> countOpen, Func<TimeSpan> elapsed, Action<TimeSpan> wait)
    {
        requestClose();
        var lastRequest = elapsed();
        while (true)
        {
            var open = countOpen();
            if (open == 0) return 0;
            var now = elapsed();
            if (now >= GracePeriod) return open;
            if (now - lastRequest >= RepeatCloseEvery)
            {
                requestClose();
                lastRequest = now;
            }
            wait(PollInterval);
        }
    }
}
