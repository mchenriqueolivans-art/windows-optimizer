using ResetExplode;
using static RestoreTestData;

/// <summary>Comandos sem janela: argumentos, decisões e códigos de saída. Nada é executado de verdade.</summary>
static class HeadlessTests
{
    public static void Run(Action<bool, string> check)
    {
        check(HeadlessCommands.Parse(Array.Empty<string>()) == HeadlessCommand.None &&
              HeadlessCommands.Parse(new[] { "--modo-teste" }) == HeadlessCommand.None &&
              HeadlessCommands.Parse(new[] { "--restore-all" }) == HeadlessCommand.RestoreAll &&
              HeadlessCommands.Parse(new[] { "--RESTORE-ALL" }) == HeadlessCommand.RestoreAll &&
              HeadlessCommands.Parse(new[] { "--subscription-check" }) == HeadlessCommand.SubscriptionCheck &&
              HeadlessCommands.Parse(new[] { "--restore-all", "--subscription-check" }) == HeadlessCommand.Invalid &&
              HeadlessCommands.Parse(new[] { "--restore-all", "--restore-all" }) == HeadlessCommand.Invalid &&
              HeadlessCommands.Parse(new[] { "--subscription-check", "extra" }) == HeadlessCommand.Invalid,
            "Headless arguments are recognised alone; anything mixed with them is invalid");

        var subscriptionExpired = new SubscriptionDecision(SubscriptionVerdict.Expired, "Assinatura vencida há mais de 3 dias.");
        var subscriptionValid = new SubscriptionDecision(SubscriptionVerdict.Valid, "Assinatura válida.");
        var subscriptionMissing = new SubscriptionDecision(SubscriptionVerdict.Missing, "Recibo da assinatura não encontrado.");
        var subscriptionInvalid = new SubscriptionDecision(SubscriptionVerdict.Invalid, "Assinatura do recibo não confere.");
        check(RestoreTrigger.Decide(subscriptionExpired, AppPresence.Present, armed: true).Restore &&
              RestoreTrigger.Decide(subscriptionValid, AppPresence.Removed, armed: true).Restore &&
              !RestoreTrigger.Decide(subscriptionValid, AppPresence.Present, armed: true).Restore &&
              !RestoreTrigger.Decide(subscriptionMissing, AppPresence.Present, armed: true).Restore &&
              !RestoreTrigger.Decide(subscriptionInvalid, AppPresence.Unknown, armed: true).Restore &&
              // BUGS 2: app apagado restaura mesmo com a chave provisória; a assinatura vencida não.
              RestoreTrigger.Decide(subscriptionExpired, AppPresence.Removed, armed: false).Restore &&
              !RestoreTrigger.Decide(subscriptionExpired, AppPresence.Present, armed: false).Restore,
            "Automatic restore runs for a removed app (even with the placeholder key) or a proven expiry (only with the real key)");

        var restores = new List<string>();
        var after = 0;
        var lockFree = true;
        var held = 0;
        var log = new List<string>();
        HeadlessEnvironment Environment(bool elevated = true, SubscriptionDecision? subscription = null, AppPresence presence = AppPresence.Present,
            bool armed = true, bool restoreSucceeds = true, bool throws = false) => new()
        {
            IsElevated = elevated,
            TryAcquireSingleInstance = () =>
            {
                if (!lockFree) return null;
                held++;
                return new Release(() => held--);
            },
            RunRestore = reason =>
            {
                if (throws) throw new IOException("disco indisponível");
                restores.Add(reason);
                var entry = Applied("x", Reg("Valor"), Dword(0), Dword(1));
                return new RestoreResult(T0, reason,
                    new[] { new RestoreItem(entry, restoreSucceeds ? RestoreOutcome.Restored : RestoreOutcome.Failed, "teste") },
                    false, null, restoreSucceeds ? "arquivo" : null);
            },
            CheckSubscription = () => subscription ?? subscriptionValid,
            DetectAppPresence = () => presence,
            Armed = armed,
            AfterRestore = _ => after++,
            Log = log.Add,
        };

        check(HeadlessCommands.Run(HeadlessCommand.RestoreAll, Environment()) == HeadlessExitCodes.Ok &&
              restores.Single().Contains("--restore-all", StringComparison.Ordinal) && after == 1 && held == 0,
            "--restore-all restores, writes the report step and releases the single-instance lock");
        check(HeadlessCommands.Run(HeadlessCommand.RestoreAll, Environment(restoreSucceeds: false)) == HeadlessExitCodes.RestoreIncomplete,
            "An incomplete restore exits with code 1 so the next logon retries");

        restores.Clear();
        check(HeadlessCommands.Run(HeadlessCommand.SubscriptionCheck, Environment()) == HeadlessExitCodes.Ok && restores.Count == 0 &&
              HeadlessCommands.Run(HeadlessCommand.SubscriptionCheck, Environment(subscription: subscriptionMissing)) == HeadlessExitCodes.Ok && restores.Count == 0 &&
              HeadlessCommands.Run(HeadlessCommand.SubscriptionCheck, Environment(subscription: subscriptionExpired, armed: false)) == HeadlessExitCodes.Ok && restores.Count == 0,
            "--subscription-check does nothing for a valid, missing or not-yet-armed subscription");
        check(HeadlessCommands.Run(HeadlessCommand.SubscriptionCheck, Environment(subscription: subscriptionExpired)) == HeadlessExitCodes.Ok &&
              HeadlessCommands.Run(HeadlessCommand.SubscriptionCheck, Environment(presence: AppPresence.Removed)) == HeadlessExitCodes.Ok &&
              restores.Count == 2 && restores[1].Contains("removido", StringComparison.Ordinal),
            "--subscription-check restores after a proven expiry or when the app folder is gone");

        restores.Clear();
        lockFree = false;
        var busy = HeadlessCommands.Run(HeadlessCommand.RestoreAll, Environment());
        lockFree = true;
        check(busy == HeadlessExitCodes.AlreadyRunning && restores.Count == 0 &&
              HeadlessCommands.Run(HeadlessCommand.RestoreAll, Environment(elevated: false)) == HeadlessExitCodes.NotElevated && restores.Count == 0 &&
              HeadlessCommands.Run(HeadlessCommand.Invalid, Environment()) == HeadlessExitCodes.InvalidArguments &&
              HeadlessCommands.Run(HeadlessCommand.RestoreAll, Environment(throws: true)) == HeadlessExitCodes.Failed && held == 0 &&
              log.Any(line => line.Contains("disco indisponível", StringComparison.Ordinal)),
            "A second instance, a non-elevated run, bad arguments and a crash each get their own exit code and change nothing");
    }

    private sealed class Release(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
