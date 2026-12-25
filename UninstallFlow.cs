using System.IO;
using System.Text;

namespace ResetExplode;

public enum UninstallVerdict
{
    /// <summary>Tudo voltou ao original; programa, tarefa, restaurador e diário removidos.</summary>
    Removed,
    /// <summary>O programa saiu, mas algo não voltou: diário, restaurador e tarefa de logon ficam para terminar depois.</summary>
    RemovedRestorePending,
    /// <summary>Algo não voltou e não há restaurador pronto fora da pasta do app: nada é removido.</summary>
    KeptForRetry,
}

public sealed record UninstallResult(UninstallVerdict Verdict, SetupResult Result, UninstallRestoreOutcome Restore);

/// <summary>
/// Desinstalação: restaura primeiro, decide pelo resultado e só então remove.
/// Nunca apaga o diário enquanto houver algo a restaurar. Cada passo aceita "já não existe",
/// então rodar de novo depois de uma queda termina o que faltou.
/// </summary>
public static class UninstallFlow
{
    public static UninstallResult Run(SetupEnvironment env)
    {
        var layout = env.Layout;
        var problems = new List<string>();
        var lines = new List<string>();

        int stillOpen;
        try { stillOpen = env.Processes.CloseInstances(layout.InstallDirectory, env.CurrentProcessId); }
        catch (Exception ex) { stillOpen = -1; problems.Add("Não foi possível conferir se o HIDRA Optimizer está aberto: " + ex.Message); }
        if (stillOpen != 0)
        {
            var notRun = new UninstallRestoreOutcome(false, "A restauração não foi iniciada.", -1);
            return new UninstallResult(UninstallVerdict.KeptForRetry, new SetupResult(stillOpen > 0 ? SetupBusy.ExitCode : SetupExitCodes.Failed,
                stillOpen > 0 ? SetupBusy.Message : "Não foi possível conferir se o HIDRA Optimizer está aberto; nada foi removido. Tente de novo.",
                problems.Count > 0 ? problems : new[] { "Instância aberta não fechou." }), notRun);
        }

        // 1. Restaurar antes de qualquer remoção.
        UninstallRestoreOutcome outcome;
        try { outcome = env.Restore.RunRestoreAll(); }
        catch (Exception ex) { outcome = new UninstallRestoreOutcome(false, "A restauração parou com erro: " + ex.Message, -1); }

        var footprint = env.Restore.Footprint;
        var verdict = outcome.Complete ? UninstallVerdict.Removed
            : RecoveryReady(env, footprint) ? UninstallVerdict.RemovedRestorePending
            : UninstallVerdict.KeptForRetry;

        if (verdict != UninstallVerdict.KeptForRetry)
        {
            var deferred = new List<string>();

            // 2. Tarefa de logon: só sai quando não há mais nada a restaurar.
            foreach (var task in footprint.TaskNames)
            {
                if (verdict == UninstallVerdict.Removed)
                    Step(problems, lines, $"Tarefa agendada \"{task}\": removida.", $"Tarefa \"{task}\"", () => env.Tasks.Remove(task));
                else
                    lines.Add($"Tarefa agendada \"{task}\": mantida, para terminar a restauração no próximo login.");
            }

            // 3. Atalhos.
            foreach (var shortcut in layout.Shortcuts.Concat(layout.LegacyShortcuts))
                Step(problems, lines, null, "Atalho " + shortcut, () => env.Files.DeleteFile(shortcut));
            lines.Add("Atalhos do menu Iniciar e da área de trabalho: removidos.");

            // 4. Pastas: a do programa sempre; diário e restaurador só com tudo restaurado.
            RemoveDirectory(env, layout.InstallDirectory, "Arquivos do programa", deferred, problems, lines);
            if (env.Files.DirectoryExists(layout.LegacyInstallDirectory))
                RemoveDirectory(env, layout.LegacyInstallDirectory, "Pasta antiga do programa", deferred, problems, lines);
            if (verdict == UninstallVerdict.Removed)
            {
                if (!SetupPaths.IsSameOrInside(footprint.RestorerDirectory, footprint.DataRoot))
                    RemoveDirectory(env, footprint.RestorerDirectory, "Restaurador", deferred, problems, lines);
                RemoveDirectory(env, footprint.DataRoot, "Diário e restaurador", deferred, problems, lines);
            }
            else
            {
                lines.Add($"Diário de alterações e restaurador: mantidos em {footprint.DataRoot}.");
            }

            // 5. "Adicionar ou remover programas" por último: se algo acima cair, dá para desinstalar de novo pela lista.
            Step(problems, lines, "Entrada em \"Adicionar ou remover programas\": removida.", "Entrada de desinstalação",
                () => env.Registry.DeleteUninstallEntry(SetupPaths.UninstallKeyName));

            if (deferred.Count > 0)
            {
                DeferredDeleteResult scheduled;
                try { scheduled = env.Deferred.Schedule(deferred); }
                catch (Exception ex) { scheduled = new DeferredDeleteResult(DeferredDeleteMethod.Failed, ex.Message); }
                switch (scheduled.Method)
                {
                    case DeferredDeleteMethod.AfterExit:
                        lines.Add("O que ainda estava em uso será apagado assim que esta janela fechar.");
                        break;
                    case DeferredDeleteMethod.AtReboot:
                        lines.Add("O que ainda estava em uso será apagado no próximo reinício do Windows.");
                        break;
                    default:
                        problems.Add("Não foi possível agendar a remoção de: " + string.Join(", ", deferred) + ". " + scheduled.Detail);
                        break;
                }
            }
        }
        else
        {
            lines.Add("Nada foi removido: o HIDRA Optimizer continua instalado para tentar de novo.");
        }

        var message = verdict switch
        {
            UninstallVerdict.Removed => "O HIDRA Optimizer foi desinstalado. Tudo o que ele alterou voltou ao original.",
            UninstallVerdict.RemovedRestorePending =>
                "O HIDRA Optimizer foi desinstalado, mas algumas configurações não puderam voltar agora. " +
                "Um restaurador ficou no PC e tenta de novo no próximo login; quando terminar, ele se apaga.",
            _ => "Algumas configurações não puderam voltar e não há restaurador pronto para terminar depois. " +
                 "Por isso o HIDRA Optimizer continua instalado: tente desinstalar de novo mais tarde.",
        };

        string? reportPath = null;
        var now = env.Now();
        try
        {
            reportPath = env.Files.WriteNewTextFile(env.DocumentsDirectory, ReportFileName(now),
                BuildReport(now, message, outcome, lines, problems));
            message += " O relatório ficou em Documentos.";
        }
        catch (Exception ex)
        {
            problems.Add("Não foi possível salvar o relatório em Documentos: " + ex.Message);
        }

        var exitCode = problems.Count > 0 ? SetupExitCodes.Failed : verdict switch
        {
            UninstallVerdict.Removed => SetupExitCodes.Ok,
            UninstallVerdict.RemovedRestorePending => SetupExitCodes.RestorePending,
            _ => SetupExitCodes.KeptForRetry,
        };
        return new UninstallResult(verdict, new SetupResult(exitCode, message, problems, reportPath), outcome);
    }

    /// <summary>
    /// Só dá para tirar o programa com restauração pendente se o restaurador existir fora da pasta do programa
    /// e uma tarefa de logon estiver registrada para rodá-lo. Sem isso o que faltou nunca seria terminado.
    /// </summary>
    public static bool RecoveryReady(SetupEnvironment env, RecoveryFootprint footprint)
    {
        try
        {
            return SetupPaths.IsLocalAbsolute(footprint.RestorerExecutable) &&
                   !SetupPaths.IsSameOrInside(footprint.RestorerExecutable, env.Layout.InstallDirectory) &&
                   env.Files.FileExists(footprint.RestorerExecutable) &&
                   footprint.TaskNames.Any(env.Tasks.Exists);
        }
        catch
        {
            return false;
        }
    }

    private static void RemoveDirectory(SetupEnvironment env, string directory, string label,
        List<string> deferred, List<string> problems, List<string> lines)
    {
        if (!SetupPaths.IsSafeRemovalTarget(directory, env.RemovableRoots))
        {
            problems.Add($"{label}: pasta recusada por segurança, não foi apagada ({directory}).");
            return;
        }
        var target = SetupPaths.TrimEnd(directory);
        if (SetupPaths.IsSameOrInside(env.CurrentExecutable, target))
        {
            deferred.Add(target);
            return;
        }
        try
        {
            env.Files.DeleteDirectory(target);
            lines.Add($"{label}: removidos.");
        }
        catch
        {
            deferred.Add(target);
        }
    }

    private static void Step(List<string> problems, List<string> lines, string? success, string what, Action action)
    {
        try
        {
            action();
            if (success is not null) lines.Add(success);
        }
        catch (Exception ex)
        {
            problems.Add($"{what}: {ex.Message}");
        }
    }

    private static readonly string[] Months = { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" };

    public static string ShortDateTime(DateTime when) => $"{when.Day} {Months[when.Month - 1]} {when.Year} {when:HH':'mm}";

    public static string ReportFileName(DateTime when) =>
        $"HIDRA Optimizer - relatório de desinstalação {when:yyyy'-'MM'-'dd HH'h'mm}.txt";

    public static string BuildReport(DateTime when, string message, UninstallRestoreOutcome outcome, IReadOnlyList<string> lines, IReadOnlyList<string> problems)
    {
        var text = new StringBuilder();
        text.AppendLine("HIDRA Optimizer — relatório de desinstalação");
        text.AppendLine("Data: " + ShortDateTime(when));
        text.AppendLine();
        text.AppendLine(message);
        text.AppendLine();
        text.AppendLine("== Restauração das configurações ==");
        text.AppendLine(string.IsNullOrWhiteSpace(outcome.ReportText) ? "(sem relatório)" : outcome.ReportText.TrimEnd());
        if (outcome.RemainingEntries > 0) text.AppendLine($"Itens que ainda não voltaram: {outcome.RemainingEntries}.");
        text.AppendLine();
        text.AppendLine("== Remoção ==");
        foreach (var line in lines) text.AppendLine("- " + line);
        if (problems.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("== Problemas ==");
            foreach (var problem in problems) text.AppendLine("- " + problem);
        }
        return text.ToString();
    }
}
