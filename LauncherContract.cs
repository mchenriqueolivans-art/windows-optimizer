using System.IO;

namespace ResetExplode;

public enum LaunchDecision
{
    /// <summary>Segue normalmente.</summary>
    Continue,
    /// <summary>App publicado aberto direto, sem administrador: abre o lançador (que pede administrador) e sai.</summary>
    RelaunchThroughLauncher,
    /// <summary>Administrador sem o lançador (ou com variável perigosa no ambiente): nada é feito.</summary>
    Refuse,
}

/// <summary>
/// Contrato com o lançador nativo <c>BlackHole.exe</c> (auditoria R5, <c>Launcher\launcher.c</c>). O lançador pede
/// administrador, confere os arquivos, apaga do ambiente toda variável que o runtime .NET lê antes do Main
/// (<see cref="DangerousPrefixes"/>) e abre <c>BlackHole.Core.exe</c> (manifesto asInvoker) marcando
/// <see cref="MarkerVariable"/>. A tarefa de logon roda o núcleo direto como SYSTEM: o ambiente dela vem do perfil do
/// SYSTEM (HKLM e HKU\.DEFAULT\Environment, que só administrador grava), nunca do HKCU da pessoa.
/// </summary>
public static class LauncherContract
{
    public const string MarkerVariable = "BLACKHOLE_LAUNCHER";

    /// <summary>Os mesmos prefixos que o lançador apaga (sem diferenciar maiúsculas).</summary>
    public static readonly IReadOnlyList<string> DangerousPrefixes = new[] { "CORECLR_", "COREHOST_", "DOTNET_", "COMPLUS_" };

    public static bool IsDangerous(string? name) =>
        !string.IsNullOrEmpty(name) && DangerousPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Nomes perigosos presentes num ambiente.</summary>
    public static IReadOnlyList<string> DangerousIn(System.Collections.IDictionary environment) =>
        environment.Keys.Cast<object>().Select(key => key?.ToString() ?? "").Where(IsDangerous).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Verdadeiro para o exe .NET publicado (<see cref="SetupPaths.CoreExecutableName"/>); o build de desenvolvimento não usa o lançador.</summary>
    public static bool IsPublishedCore(string? processPath) =>
        !string.IsNullOrEmpty(processPath) && string.Equals(Path.GetFileName(processPath), SetupPaths.CoreExecutableName, StringComparison.OrdinalIgnoreCase);

    /// <param name="launcherExists">Há um <c>BlackHole.exe</c> ao lado do núcleo.</param>
    public static LaunchDecision Decide(string? processPath, bool elevated, bool isSystem, bool launchedByLauncher,
        IReadOnlyList<string> dangerous, bool launcherExists)
    {
        if (!IsPublishedCore(processPath) || isSystem) return LaunchDecision.Continue;
        // Elevado sem passar pelo lançador, ou com uma variável que o lançador teria apagado: recusa (o profiler,
        // se havia, já carregou — mas o app não faz nada como administrador com esse ambiente).
        if (elevated && (!launchedByLauncher || dangerous.Count > 0)) return LaunchDecision.Refuse;
        if (!elevated && !launchedByLauncher && launcherExists) return LaunchDecision.RelaunchThroughLauncher;
        return LaunchDecision.Continue;
    }

    public const string RefusedMessage =
        "Abra o Hermes Optimizer pelo BlackHole.exe (o atalho da área de trabalho ou do menu Iniciar). " +
        "Aberto direto como administrador, ou com variáveis do .NET plantadas no ambiente, ele não faz nada.";
}

public static class LauncherProcesses
{
    /// <summary>
    /// Um lançador (BlackHole.exe ao lado de um BlackHole.Core.exe) não tem janela e sai sozinho quando o núcleo dele
    /// fecha: quem fecha as instâncias abertas (instalar, desinstalar) conta só os núcleos, senão o próprio lançador do
    /// desinstalador contaria como "app aberto" para sempre. Uma instalação antiga (BlackHole.exe era o app .NET, sem
    /// núcleo ao lado) continua contando.
    /// </summary>
    public static bool IsLauncher(string imagePath, Func<string, bool> fileExists) =>
        string.Equals(Path.GetFileName(imagePath), SetupPaths.ExecutableName, StringComparison.OrdinalIgnoreCase) &&
        Path.GetDirectoryName(imagePath) is { } directory && fileExists(Path.Combine(directory, SetupPaths.CoreExecutableName));
}
