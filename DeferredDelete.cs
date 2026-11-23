namespace ResetExplode;

public sealed record ProcessLaunch(string FileName, string Arguments, string WorkingDirectory);

/// <summary>
/// Monta o comando que apaga a pasta do programa depois que o desinstalador fecha (um exe em execução não se apaga).
///
/// Escolha: cmd.exe de System32 com os comandos inteiros na própria linha de comando, sem arquivo .cmd.
/// Um script em %TEMP% poderia ser trocado por um processo sem administrador entre a escrita e a execução
/// elevada; sem arquivo, não há o que trocar. <c>/d</c> ignora o AutoRun do cmd (HKCU, que o usuário comum edita).
/// A pasta de trabalho é System32, para o próprio cmd não segurar a pasta que vai apagar.
/// O laço tenta até <c>attempts</c> vezes, uma por segundo (PING de System32 como espera), e sai assim que tudo sumiu.
/// Se o cmd não puder ser usado, a implementação real cai no MoveFileEx "apagar no próximo reinício".
/// </summary>
public static class DeferredDelete
{
    public const int DefaultAttempts = 60;

    public static ProcessLaunch BuildCommand(string systemDirectory, IReadOnlyList<string> directories, int attempts = DefaultAttempts)
    {
        var system = SetupPaths.RequireLocalAbsolute(systemDirectory, "Pasta do sistema");
        if (directories.Count == 0) throw new ArgumentException("Nenhuma pasta para apagar.", nameof(directories));
        if (attempts is < 1 or > 600) throw new ArgumentOutOfRangeException(nameof(attempts));
        var targets = directories.Select(directory =>
        {
            if (!SetupPaths.IsCmdSafe(directory))
                throw new ArgumentException($"Pasta não pode ir para a linha do cmd: '{directory}'.", nameof(directories));
            return SetupPaths.Quote(directory);
        }).ToArray();

        var cmd = SetupPaths.SystemExecutable(system, "cmd.exe");
        var ping = SetupPaths.SystemExecutable(system, "PING.EXE");
        var removals = targets.Select(target => $"(if exist {target} rmdir /s /q {target} >nul 2>&1)");
        var allGone = "(" + string.Concat(targets.Select(target => $"if not exist {target} ")) + "exit /b 0)";
        var wait = $"{SetupPaths.Quote(ping)} -n 2 127.0.0.1 >nul";
        var body = string.Join(" & ", removals.Append(allGone).Append(wait));
        var script = $"for /l %i in (1,1,{attempts}) do ({body})";
        return new ProcessLaunch(cmd, "/d /q /s /c \"" + script + "\"", system);
    }
}
