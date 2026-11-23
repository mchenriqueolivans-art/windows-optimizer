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
        WindowsUpdate(check, root);
        Privacy(check, root);
    }

    private static IReadOnlyList<ChangeTarget> AllTargets(MachineProfile profile) =>
        TweakCatalog.All(profile).SelectMany(step => step.PlannedChanges()).Select(change => change.Target).ToArray();

    private static ItemOutcome RunItem(MachineProfile profile, string stepId, string itemId, FakeMachine machine, string root, string name)
    {
        var step = TweakCatalog.All(profile).Single(s => s.Id == stepId);
        var journal = new ChangeJournal(Path.Combine(root, name));
        var context = new TweakContext(machine.Accessor, new ChangeRecorder(journal, machine.Accessor, () => T0, UserSid), profile, new FakeTweakSystem(), () => T0);
        return TweakRunner.RunStep(step, context).Single(o => o.ItemId == itemId);
    }

    // --- I4, I5, telemetria, Copilot/Bing, tarefas do 24H2 ------------------------------------------------
    private static void Privacy(Action<bool, string> check, string root)
    {
        var w11 = TweakTestData.Desktop();
        var targets = AllTargets(w11);
        check(!targets.Any(t => t.Name == "LetAppsRunInBackground") &&
              targets.Any(t => t.Name == "GlobalUserDisabled" && t.Location.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.Ordinal)),
            "Fix I4: background apps are turned off only in the user's own preference, never by the machine-wide Force Deny policy");
        check(!targets.Any(t => t.Location.Contains("FirewallPolicy", StringComparison.OrdinalIgnoreCase)) &&
              TweakCatalog.Prepare(w11).Single(s => s.Id == "1.7").Items.All(i => i.Id != "firewall-avisos"),
            "Fix I5: firewall notifications stay on (a new program that listens still gets the 'Allow' prompt)");
        check(TweakSafety.Forbidden(new ChangeTarget(ChangeKind.RegistryValue,
                  @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile", "DisableNotifications")) is not null &&
              TweakSafety.Forbidden(new ChangeTarget(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground")) is not null,
            "Fix I4/I5: the safety guard now refuses firewall-notification and machine-wide background-app targets");

        var telemetry = new ChangeTarget(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
        var enterprise = TweakTestData.Machine(w11);
        enterprise.State[telemetry] = ChangeValue.Of("0", ChangeDataKinds.DWord);
        var kept = RunItem(w11, "1.6", "telemetria", enterprise, root, "fix-telemetry-0");
        var full = TweakTestData.Machine(w11);
        full.State[telemetry] = ChangeValue.Of("3", ChangeDataKinds.DWord);
        var lowered = RunItem(w11, "1.6", "telemetria", full, root, "fix-telemetry-3");
        var missing = RunItem(w11, "1.6", "telemetria", TweakTestData.Machine(w11), root, "fix-telemetry-missing");
        check(kept.Kind == ItemOutcomeKind.AlreadySet && enterprise.State[telemetry].Data == "0" &&
              lowered.Kind == ItemOutcomeKind.Applied && full.State[telemetry].Data == "1" && missing.Kind == ItemOutcomeKind.Applied,
            "Fix telemetry: a stricter value (0) is never raised; only a higher or missing value becomes 1");

        var w10 = w11 with { WindowsBuild = 19045 };
        var w11Prepare = TweakCatalog.Prepare(w11).Single(s => s.Id == "1.6");
        check(w11Prepare.Items.Single(i => i.Id == "copilot").Precondition(w11) is not null &&
              w11Prepare.Items.Single(i => i.Id == "bing").Precondition(w11) is not null &&
              w11Prepare.Items.Single(i => i.Id == "bing").Precondition(w10) is null &&
              w11Prepare.Items.Single(i => i.Id == "copilot").Precondition(w11 with { WindowsBuild = 22631 }) is null &&
              w11Prepare.Items.Single(i => i.Id == "busca").Targets.Select(t => t.Name).SequenceEqual(new[] { "DisableSearchBoxSuggestions" }),
            "Fix Copilot/Bing: values that do nothing on 24H2 are skipped there; Bing only on Windows 10, Copilot only before 24H2");

        check(CatalogTargets.ScheduledTasks.Contains(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp") &&
              TweakCatalog.Prepare(w11).Single(s => s.Id == "1.6").Items.Count(i => i.Targets.Any(t => t.Kind == ChangeKind.ScheduledTaskState)) == CatalogTargets.ScheduledTasks.Count,
            "Fix tasks: the 24H2 'Compatibility Appraiser Exp' task is in the list (missing tasks are skipped)");
        var noUpdater = TweakTestData.Machine(w11);
        noUpdater.Tools.Tasks.Remove(@"\Microsoft\Windows\Application Experience\ProgramDataUpdater");
        var skipped = RunItem(w11, "1.6", "tarefa-programdataupdater", noUpdater, root, "fix-task-missing");
        check(skipped.Kind == ItemOutcomeKind.Skipped,
            "Fix tasks: a task that does not exist on this Windows (ProgramDataUpdater on 24H2) is skipped, not failed");
    }

    private const string WuPolicies = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";

    /// <summary>Serviços em memória com o atraso do início automático (o FakeTools não guarda o "delayed").</summary>
    private sealed class FakeServices
    {
        public Dictionary<string, ServiceStartConfig> Configs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ServiceStartTypeAccessor Accessor() => new(name => Configs.GetValueOrDefault(name), info =>
        {
            var args = info.ArgumentList.ToArray();
            if (Refused.Contains(args[1])) return 5;
            Configs[args[1]] = args[3] switch
            {
                "auto" => new ServiceStartConfig(2, false), "delayed-auto" => new ServiceStartConfig(2, true),
                "demand" => new ServiceStartConfig(3, false), "disabled" => new ServiceStartConfig(4, false),
                _ => throw new InvalidOperationException(),
            };
            return 0;
        });
    }

    private static (CompositeStateAccessor Accessor, FakeSystemState State, FakeServices Services) WuMachine()
    {
        var state = new FakeSystemState();
        var services = new FakeServices();
        var accessor = new CompositeStateAccessor()
            .Register(ChangeKind.RegistryValue, state).Register(ChangeKind.PolicyValue, state)
            .Register(ChangeKind.ServiceStartType, services.Accessor());
        return (accessor, state, services);
    }

    // --- I2 / I3: Windows Update sem quebrar Store, Xbox, Game Pass e Defender; Religar volta ao padrão --------
    private static void WindowsUpdate(Action<bool, string> check, string root)
    {
        var desktop = TweakTestData.Desktop();
        var step = TweakCatalog.Prepare(desktop).Single(s => s.Id == "1.11");
        var targets = step.PlannedChanges().Select(change => change.Target).ToArray();
        check(targets.Where(t => t.Kind == ChangeKind.ServiceStartType).Select(t => t.Location).SequenceEqual(new[] { "wuauserv" }) &&
              targets.Where(t => t.Kind == ChangeKind.PolicyValue).Select(t => t.Name).OrderBy(n => n).SequenceEqual(new[] { "AUOptions", "NoAutoUpdate" }) &&
              TweakCatalog.All(desktop).SelectMany(s => s.PlannedChanges()).All(change =>
                  change.Target.Name is not ("DoNotConnectToWindowsUpdateInternetLocations" or "SetDisableUXWUAccess") &&
                  !(change.Target.Kind == ChangeKind.ServiceStartType && change.Target.Location is "UsoSvc" or "WaaSMedicSvc")),
            "Fix I2: step 1.11 blocks automatic updates only by policy (NoAutoUpdate, AUOptions) and never disables UsoSvc or WaaSMedicSvc");

        var (accessor, state, services) = WuMachine();
        services.Configs["wuauserv"] = new ServiceStartConfig(4, false); // desligado por outro otimizador
        var journal = new ChangeJournal(Path.Combine(root, "fix-wu-block"));
        var context = new TweakContext(accessor, new ChangeRecorder(journal, accessor, () => T0, UserSid), desktop, new FakeTweakSystem(), () => T0);
        var outcomes = TweakRunner.RunStep(step, context);
        check(outcomes.All(o => o.Kind == ItemOutcomeKind.Applied) && services.Configs["wuauserv"].Start == 3 &&
              state[new ChangeTarget(ChangeKind.PolicyValue, WuPolicies + @"\AU", "NoAutoUpdate")].Data == "1" &&
              state[new ChangeTarget(ChangeKind.PolicyValue, WuPolicies + @"\AU", "AUOptions")].Data == "1",
            "Fix I2: the update service stays (or goes back to) Manual so the Store, Xbox app, Game Pass and Defender definitions keep working");
        var allow = RestoreAllowList.ForApp(Path.Combine(root, "fix-wu-quarantine"));
        check(allow.Reject(new ChangeTarget(ChangeKind.PolicyValue, WuPolicies, "DoNotConnectToWindowsUpdateInternetLocations"), ChangeValue.Missing) is null &&
              allow.Reject(new ChangeTarget(ChangeKind.ServiceStartType, "UsoSvc"), ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart)) is null,
            "Fix I2: journals written by older versions (UsoSvc, extra policies) can still be restored");

        // Religar num PC que outro otimizador já tinha travado.
        var (machine, values, configs) = WuMachine();
        configs.Configs["wuauserv"] = new ServiceStartConfig(4, false);
        configs.Configs["UsoSvc"] = new ServiceStartConfig(4, false);
        configs.Configs["WaaSMedicSvc"] = new ServiceStartConfig(4, false);
        var pause = new ChangeTarget(ChangeKind.RegistryValue, WindowsUpdateReenable.UxSettings, "PauseUpdatesExpiryTime");
        var pauseQuality = new ChangeTarget(ChangeKind.RegistryValue, WindowsUpdateReenable.UxSettings, "PauseQualityUpdatesStartTime");
        values[pause] = ChangeValue.Of("2036-01-01T00:00:00Z", ChangeDataKinds.String);
        values[pauseQuality] = ChangeValue.Of("2026-11-01T00:00:00Z", ChangeDataKinds.String);
        var noAuto = new ChangeTarget(ChangeKind.PolicyValue, WuPolicies + @"\AU", "NoAutoUpdate");
        var foreign = new ChangeTarget(ChangeKind.PolicyValue, WuPolicies, "ExcludeWUDriversInQualityUpdate");
        values[noAuto] = ChangeValue.Of("1", ChangeDataKinds.DWord);
        values[foreign] = ChangeValue.Of("1", ChangeDataKinds.DWord);
        IReadOnlyList<string> Names(string location) => location.Equals(WuPolicies, StringComparison.OrdinalIgnoreCase)
            ? new[] { "ExcludeWUDriversInQualityUpdate" }
            : location.Equals(WuPolicies + @"\AU", StringComparison.OrdinalIgnoreCase) ? new[] { "NoAutoUpdate" } : Array.Empty<string>();
        var religarJournal = new ChangeJournal(Path.Combine(root, "fix-wu-religar"));
        var reenabled = WindowsUpdateReenable.Run(machine, new ChangeRecorder(religarJournal, machine, () => T0, UserSid), Names);
        check(configs.Configs["wuauserv"] is { Start: 3 } && configs.Configs["UsoSvc"] is { Start: 2, DelayedAutoStart: true } &&
              configs.Configs["WaaSMedicSvc"] is { Start: 3 } && !values[pause].Exists && !values[pauseQuality].Exists && !values[noAuto].Exists &&
              values[foreign].Exists && reenabled.Failed.Count == 0,
            "Fix I3: Religar sets Windows defaults (wuauserv Manual, UsoSvc delayed-auto, WaaSMedicSvc Manual), clears the pause and removes the app's policies");
        check(reenabled.ForeignPolicies.SequenceEqual(new[] { WuPolicies + @"\ExcludeWUDriversInQualityUpdate" }),
            "Fix I3: Religar reports, and leaves alone, an update policy the app did not set");
        var religarEntries = religarJournal.Load().Entries;
        check(religarEntries.Count == 6 && religarEntries.All(e => e.ActionId == WindowsUpdateReenable.ActionId && e.Status == ChangeStatus.Applied),
            "Fix I3: every change Religar makes is journaled before it is written");
        var undo = new RestoreEngine(religarJournal, machine, () => T0, allow).Run("teste");
        check(undo.Succeeded && undo.Rejected.Count == 0 && configs.Configs["UsoSvc"].Start == 4 && values[pause].Data == "2036-01-01T00:00:00Z" && values[noAuto].Exists,
            "Fix I3: Religar is reversible through the journal (uninstall returns the PC exactly as it was)");

        var (refusing, _, refusedServices) = WuMachine();
        refusedServices.Configs["wuauserv"] = new ServiceStartConfig(4, false);
        refusedServices.Configs["WaaSMedicSvc"] = new ServiceStartConfig(4, false);
        refusedServices.Refused.Add("WaaSMedicSvc");
        var partial = WindowsUpdateReenable.Run(refusing, new ChangeRecorder(new ChangeJournal(Path.Combine(root, "fix-wu-refused")), refusing, () => T0, UserSid),
            _ => Array.Empty<string>());
        check(partial.Failed.Count == 1 && partial.Failed[0].Contains("WaaSMedicSvc") && refusedServices.Configs["wuauserv"].Start == 3,
            "Fix I3: a protected service that refuses is reported and does not stop the rest of Religar");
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
