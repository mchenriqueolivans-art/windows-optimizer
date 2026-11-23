namespace ResetExplode;

public enum HeadlessCommand { None, RestoreAll, SubscriptionCheck, Invalid }

public enum AppPresence { Present, Removed, Unknown }

public sealed record AutomaticRestoreDecision(bool Restore, string Reason);

/// <summary>Quando a tarefa de logon restaura sozinha.</summary>
public static class RestoreTrigger
{
    /// <param name="armed">
    /// Falso enquanto a chave pública do recibo for a PROVISÓRIA: a assinatura não decide nada. O app apagado restaura
    /// mesmo assim (BUGS 2 / M4): esse gatilho é sobre o app ter sumido, não sobre a assinatura.
    /// </param>
    public static AutomaticRestoreDecision Decide(SubscriptionDecision? subscription, AppPresence presence, bool armed)
    {
        if (presence == AppPresence.Removed) return new(true, "O aplicativo foi removido deste PC.");
        if (!armed) return new(false, "Assinatura não conferida: o app ainda usa a chave pública provisória (o app continua instalado).");
        if (subscription is null) return new(false, "Assinatura não conferida; nada foi restaurado.");
        if (subscription.ShouldRestore) return new(true, subscription.Reason);
        return new(false, subscription.Verdict switch
        {
            SubscriptionVerdict.Missing or SubscriptionVerdict.Invalid => subscription.Reason + " (por segurança, nada é desfeito sem um recibo válido vencido)",
            _ => subscription.Reason,
        });
    }
}

public static class HeadlessExitCodes
{
    public const int Ok = 0;
    public const int RestoreIncomplete = 1;
    public const int InvalidArguments = 2;
    public const int AlreadyRunning = 3;
    public const int NotElevated = 4;
    public const int Failed = 5;
}

/// <summary>Tudo que os comandos sem janela usam; no app é montado por RestoreRuntime, nos testes por fakes.</summary>
public sealed class HeadlessEnvironment
{
    public required bool IsElevated { get; init; }
    /// <summary>Trava de instância única do restaurador; nulo quando outro restaurador já está rodando.</summary>
    public required Func<IDisposable?> TryAcquireSingleInstance { get; init; }
    public required Func<string, RestoreResult> RunRestore { get; init; }
    public required Func<SubscriptionDecision> CheckSubscription { get; init; }
    public required Func<AppPresence> DetectAppPresence { get; init; }
    public required bool Armed { get; init; }
    /// <summary>Depois de cada restauração: grava o relatório e remove a tarefa se tudo voltou.</summary>
    public Action<RestoreResult>? AfterRestore { get; init; }
    public Action<string>? Log { get; init; }
    /// <summary>
    /// <c>--uninstall --quiet</c> no próprio restaurador, quando ele terminou de restaurar com o app já apagado
    /// (<see cref="AppGoneCleanup.ShouldUninstall"/>). Roda depois de soltar a trava; devolve o código do desinstalador.
    /// </summary>
    public Func<int>? FinishUninstall { get; init; }
    /// <summary>Verdadeiro quando a cÃ³pia instalada (Arquivos de Programas) existe; sem resposta, nada Ã© desinstalado.</summary>
    public Func<bool>? InstalledCopyExists { get; init; }
}

/// <summary><c>--restore-all</c> e <c>--subscription-check</c>: sem janela, rápidos, uma instância por vez.</summary>
public static class HeadlessCommands
{
    public const string RestoreAllArgument = "--restore-all";
    public const string SubscriptionCheckArgument = "--subscription-check";

    public static HeadlessCommand Parse(IEnumerable<string> arguments)
    {
        var args = (arguments ?? Array.Empty<string>()).ToArray();
        var restore = args.Count(arg => string.Equals(arg, RestoreAllArgument, StringComparison.OrdinalIgnoreCase));
        var check = args.Count(arg => string.Equals(arg, SubscriptionCheckArgument, StringComparison.OrdinalIgnoreCase));
        if (restore + check == 0) return HeadlessCommand.None;
        // Um comando sem janela por vez e nada misturado com ele.
        if (restore + check > 1 || args.Length > 1) return HeadlessCommand.Invalid;
        return restore == 1 ? HeadlessCommand.RestoreAll : HeadlessCommand.SubscriptionCheck;
    }

    public static int Run(HeadlessCommand command, HeadlessEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var log = environment.Log ?? (_ => { });
        if (command is HeadlessCommand.None or HeadlessCommand.Invalid)
        {
            log("Argumentos inválidos. Use --restore-all ou --subscription-check, sozinhos.");
            return HeadlessExitCodes.InvalidArguments;
        }
        if (!environment.IsElevated)
        {
            log("A restauração precisa rodar como administrador; nada foi alterado.");
            return HeadlessExitCodes.NotElevated;
        }

        bool finishUninstall;
        int exitCode;
        try
        {
            using var instance = environment.TryAcquireSingleInstance();
            if (instance is null)
            {
                log("Outra restauração já está em andamento; nada foi feito.");
                return HeadlessExitCodes.AlreadyRunning;
            }

            string reason;
            var presence = AppPresence.Unknown;
            if (command == HeadlessCommand.RestoreAll) reason = "Pedido explícito (--restore-all).";
            else
            {
                presence = environment.DetectAppPresence();
                // App apagado: o recibo nem é lido (um recibo ilegível não pode impedir essa restauração).
                var subscription = presence == AppPresence.Removed || !environment.Armed ? null : environment.CheckSubscription();
                var decision = RestoreTrigger.Decide(subscription, presence, environment.Armed);
                log(decision.Reason);
                if (!decision.Restore) return HeadlessExitCodes.Ok;
                reason = decision.Reason;
            }

            var result = environment.RunRestore(reason);
            environment.AfterRestore?.Invoke(result);
            log(result.Succeeded ? "Restauração completa." : "Restauração incompleta; será tentada de novo no próximo logon.");
            exitCode = result.Succeeded ? HeadlessExitCodes.Ok : HeadlessExitCodes.RestoreIncomplete;
            finishUninstall = AppGoneCleanup.ShouldUninstall(presence, result, environment.InstalledCopyExists?.Invoke() ?? true);
        }
        catch (Exception ex)
        {
            log("A restauração não pôde rodar: " + ex.Message);
            return HeadlessExitCodes.Failed;
        }

        // Fora da trava: o desinstalador roda a própria restauração (que encontra o diário vazio) e pega a trava de novo.
        if (finishUninstall && environment.FinishUninstall is { } uninstall)
        {
            try
            {
                var code = uninstall();
                log($"Limpeza final do app removido (--uninstall --quiet): código {code}.");
            }
            catch (Exception ex)
            {
                log("A limpeza final do app removido não pôde rodar: " + ex.Message);
            }
        }
        return exitCode;
    }
}
