using System.IO;

namespace ResetExplode;

public enum SetupAction { None, Install, Uninstall, Invalid }

public sealed record SetupCommand(SetupAction Action, bool Quiet, string? Error = null, bool Update = false);

/// <summary>Códigos de saída de --install e --uninstall (os de uso e cancelamento seguem os do Windows Installer).</summary>
public static class SetupExitCodes
{
    public const int Ok = 0;
    public const int Failed = 1;
    /// <summary>Programa removido; algumas configurações ainda vão voltar pelo restaurador no próximo login.</summary>
    public const int RestorePending = 2;
    /// <summary>Nada removido: algo não voltou e não havia restaurador pronto.</summary>
    public const int KeptForRetry = 3;
    /// <summary>ERROR_INVALID_PARAMETER.</summary>
    public const int InvalidArguments = 87;
    /// <summary>ERROR_INSTALL_USEREXIT: a pessoa respondeu "Não".</summary>
    public const int Cancelled = 1602;
}

/// <summary>
/// Linha de comando do instalador: <c>--install</c>, <c>--uninstall</c>, <c>--uninstall --quiet</c> (e <c>--install --quiet</c>).
/// Sem <c>--install</c>/<c>--uninstall</c> devolve <see cref="SetupAction.None"/>: os outros argumentos (ex. <c>--restore-all</c>)
/// são de outras partes do app.
/// </summary>
public static class SetupCommands
{
    public const string InstallFlag = "--install";
    public const string UninstallFlag = UninstallEntry.UninstallFlag;
    public const string QuietFlag = UninstallEntry.QuietFlag;
    /// <summary>Só com --install: veio da atualização automática (apaga as sobras e abre o app no fim).</summary>
    public const string UpdateFlag = AppUpdate.UpdateFlag;
    public const string Usage = "Uso: BlackHole.exe --install | --uninstall [--quiet]";

    public static SetupCommand Parse(IReadOnlyList<string> arguments)
    {
        static bool Is(string argument, string flag) => string.Equals(argument?.Trim(), flag, StringComparison.OrdinalIgnoreCase);
        var install = arguments.Any(argument => Is(argument, InstallFlag));
        var uninstall = arguments.Any(argument => Is(argument, UninstallFlag));
        if (!install && !uninstall) return new SetupCommand(SetupAction.None, false);

        var quiet = arguments.Any(argument => Is(argument, QuietFlag));
        var update = arguments.Any(argument => Is(argument, UpdateFlag));
        if (update && !install) return new SetupCommand(SetupAction.Invalid, quiet, "--update só vale com --install.");
        if (install && uninstall)
            return new SetupCommand(SetupAction.Invalid, quiet, "Use --install ou --uninstall, não os dois.");
        var unknown = arguments.FirstOrDefault(argument =>
            !Is(argument, InstallFlag) && !Is(argument, UninstallFlag) && !Is(argument, QuietFlag) && !Is(argument, UpdateFlag));
        if (unknown is not null)
            return new SetupCommand(SetupAction.Invalid, quiet, $"Opção desconhecida: {unknown}");
        return new SetupCommand(install ? SetupAction.Install : SetupAction.Uninstall, quiet, Update: update);
    }

    public static int Run(SetupCommand command, SetupEnvironment env)
    {
        switch (command.Action)
        {
            case SetupAction.None:
                return SetupExitCodes.Ok;

            case SetupAction.Invalid:
                if (!command.Quiet) TryInform(env, (command.Error is null ? "" : command.Error + "\n\n") + Usage, true);
                return SetupExitCodes.InvalidArguments;

            case SetupAction.Install:
            {
                var result = InstallExecutor.Run(env);
                if (command.Update)
                {
                    // A atualização roda sem janela; se falhar, avisa e reabre o que estiver instalado.
                    if (result.ExitCode == SetupExitCodes.Ok) FinishUpdate(env, cleanStale: true);
                    else
                    {
                        TryInform(env, "A atualização não terminou.\n\n" + WithProblems(result), true);
                        FinishUpdate(env, cleanStale: false);
                    }
                    return result.ExitCode;
                }
                if (!command.Quiet) TryInform(env, WithProblems(result), result.ExitCode != SetupExitCodes.Ok);
                return result.ExitCode;
            }

            case SetupAction.Uninstall:
            {
                if (!command.Quiet && !SafeConfirm(env,
                        "Desinstalar o Hermes Optimizer?\n\nAntes de remover, tudo o que ele alterou no Windows volta ao original."))
                    return SetupExitCodes.Cancelled;
                var result = UninstallFlow.Run(env).Result;
                if (!command.Quiet)
                    TryInform(env, WithProblems(result), result.ExitCode is SetupExitCodes.Failed or SetupExitCodes.KeptForRetry);
                return result.ExitCode;
            }

            default:
                return SetupExitCodes.InvalidArguments;
        }
    }

    /// <summary>
    /// Para o App perguntar "Instalar neste PC?" ao abrir a cópia publicada (BlackHole.exe) fora de Arquivos de Programas.
    /// O build de desenvolvimento (ResetExplode.exe) nunca pergunta.
    /// </summary>
    public static bool ShouldOfferInstall(string? currentExecutable, SetupLayout layout) =>
        SetupPaths.IsLocalAbsolute(currentExecutable) &&
        Path.GetFileName(currentExecutable!).StartsWith("BlackHole", StringComparison.OrdinalIgnoreCase) &&
        Path.GetExtension(currentExecutable!).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
        !SetupPaths.IsSameOrInside(currentExecutable!, layout.InstallDirectory);

    /// <summary>
    /// Fim da atualização automática: apaga da pasta de instalação o que não é da versão nova (sobras de versões
    /// antigas) e abre o app instalado. O app novo apaga o pacote baixado (a pasta de onde este instalador rodou).
    /// </summary>
    private static void FinishUpdate(SetupEnvironment env, bool cleanStale)
    {
        var folder = env.Layout.InstallDirectory;
        if (!File.Exists(env.Layout.InstalledExecutable)) return;
        if (cleanStale) try
        {
            var names = Directory.EnumerateFiles(folder).Select(path => Path.GetFileName(path)).ToArray();
            foreach (var stale in AppUpdate.StaleInstallFiles(names))
                try { File.Delete(Path.Combine(folder, stale)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* em uso: fica para a próxima */ }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(env.Layout.InstalledExecutable)
            {
                UseShellExecute = !Elevation.IsElevated, WorkingDirectory = folder, Arguments = cleanStale ? AppUpdate.UpdatedFlag : "",
            })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private static string WithProblems(SetupResult result) =>
        result.Problems.Count == 0 ? result.Message : result.Message + "\n\n" + string.Join("\n", result.Problems.Take(5));

    private static bool SafeConfirm(SetupEnvironment env, string message)
    {
        try { return env.Prompt.Confirm(message); }
        catch { return false; }
    }

    private static void TryInform(SetupEnvironment env, string message, bool isError)
    {
        try { env.Prompt.Inform(message, isError); }
        catch { /* sem janela (sessão sem interface): o código de saída e o relatório bastam */ }
    }
}
