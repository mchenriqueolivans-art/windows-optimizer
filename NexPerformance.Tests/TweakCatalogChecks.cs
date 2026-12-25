using ResetExplode;
using static RestoreTestData;

/// <summary>Conteúdo dos botões 1 e 2: alvos, condições, isolamento de falhas, diário, restauração e guardas.</summary>
static class TweakCatalogChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        var quarantineRoot = Path.Combine(root, "tweaks-quarantine");
        var allow = RestoreAllowList.ForApp(quarantineRoot);

        (TweakContext Context, FakeMachine Machine, FakeTweakSystem System, ChangeJournal Journal) Arrange(string name, MachineProfile profile)
        {
            var machine = TweakTestData.Machine(profile);
            // O gravador do BCD consulta o BitLocker do próprio PC antes de gravar (auditoria BUGS 9).
            machine.Accessor.Register(ChangeKind.BootSetting, new BootSettingAccessor(machine.Tools.Run, FakeMachine.SystemDirectory, () => profile.BitLockerOn));
            var journal = new ChangeJournal(Path.Combine(root, name));
            var recorder = new ChangeRecorder(journal, machine.Accessor, () => T0, UserSid);
            var system = new FakeTweakSystem();
            return (new TweakContext(machine.Accessor, recorder, profile, system, () => T0), machine, system, journal);
        }

        List<ItemOutcome> RunAll(TweakContext context, IEnumerable<TweakStep> steps) =>
            steps.SelectMany(step => TweakRunner.RunStep(step, context)).ToList();

        ItemOutcome Item(IEnumerable<ItemOutcome> outcomes, string itemId) => outcomes.Single(outcome => outcome.ItemId == itemId);

        // --- as etapas são as do catálogo ---------------------------------------------------------
        var desktop = TweakTestData.Desktop("NVIDIA") with { SteamInstalled = true, HasSsd = true };
        var review = Arrange("review", desktop);
        var bar = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AllowAutoGameMode");
        var auto = bar with { Name = "AutoGameModeEnabled" };
        var on = ChangeValue.Of("1",ChangeDataKinds.DWord);
        var off = ChangeValue.Of("0",ChangeDataKinds.DWord);
        review.Machine.State[auto] = on;
        review.Machine.State[bar] = off;
        var detected = OptimizationReview.Inspect(review.Machine.Accessor, [], UserSid);
        check(detected.Single().Target == bar && !detected.Single().Drift, "Contradictory game mode values produce a targeted repair");
        OptimizationReview.Apply(detected, review.Machine.Accessor,new ChangeRecorder(review.Journal,review.Machine.Accessor,()=>T0,UserSid));
        check(review.Machine.State[bar] == on && review.Journal.Load().Entries.Single().Before == off, "Repair checks and saves original");
        review.Machine.State[bar] = ChangeValue.Missing;
        check(OptimizationReview.Inspect(review.Machine.Accessor,review.Journal.Load().Entries,UserSid).Single().Drift &&
            OptimizationReview.Inspect(review.Machine.Accessor,review.Journal.Load().Entries,"S-1-5-21-11").Count == 0,
            "Recovery follows applied values for the exact user only");
        check(CatalogTargets.ValidOption(new(ChangeKind.DeviceOption,"compression")) &&
            !CatalogTargets.ValidOption(new(ChangeKind.DeviceOption, "other")) &&
            !CatalogTargets.ValidOption(new(ChangeKind.DeviceOption, Guid.NewGuid().ToString(), "arbitrary")), "Only exact hardware options accepted");
        var mpo = Arrange("mpo-only", desktop);
        var mpoState = mpo.Machine.Accessor;
        var mpoRecorder = new ChangeRecorder(mpo.Journal, mpoState, () => T0, UserSid);
        check(!TweakCatalog.All(desktop).SelectMany(step => step.PlannedChanges()).Any(c => c.Target == AdvancedVideoSetting.Mpo.Target),
            "MPO stays outside automatic optimization");
        AdvancedVideoSetting.Mpo.Toggle(mpoState, mpoRecorder, ChangeValue.Missing);
        check(mpoState.Read(AdvancedVideoSetting.Mpo.Target) == AdvancedVideoSetting.Mpo.Disabled &&
            mpo.Journal.Load().Entries.Single().Before == ChangeValue.Missing, "MPO records absent value before disabling");
        AdvancedVideoSetting.Mpo.Toggle(mpoState, mpoRecorder, AdvancedVideoSetting.Mpo.Disabled);
        check(mpoState.Read(AdvancedVideoSetting.Mpo.Target) == ChangeValue.Missing && mpo.Journal.Load().Entries.Count == 0,
            "MPO default removes override and clears its journal entry");
        mpoState.Write(AdvancedVideoSetting.Mpo.Target, AdvancedVideoSetting.Mpo.Disabled);
        AdvancedVideoSetting.Mpo.Toggle(mpoState, mpoRecorder, AdvancedVideoSetting.Mpo.Disabled);
        check(new RestoreEngine(mpo.Journal, mpoState, () => T0, allow).Run("teste").Succeeded &&
            mpoState.Read(AdvancedVideoSetting.Mpo.Target) == AdvancedVideoSetting.Mpo.Disabled, "Profile undo restores pre-existing MPO override");
        var customMpo = ChangeValue.Of("7", ChangeDataKinds.DWord);
        mpoState.Write(AdvancedVideoSetting.Mpo.Target, customMpo);
        bool keptMpo = false;
        try { AdvancedVideoSetting.Mpo.Toggle(mpoState, mpoRecorder, AdvancedVideoSetting.Mpo.Disabled); }
        catch (InvalidOperationException) { keptMpo = true; }
        check(keptMpo && !AdvancedVideoSetting.Mpo.Known(customMpo) && mpoState.Read(AdvancedVideoSetting.Mpo.Target) == customMpo &&
            allow.Reject(AdvancedVideoSetting.Mpo.Target, customMpo) != null, "Keep unknown or externally changed MPO settings");
        var wpf = AdvancedVideoSetting.Wpf;
        check(!TweakCatalog.All(desktop).SelectMany(step => step.PlannedChanges()).Any(c => c.Target == wpf.Target) &&
            allow.Reject(wpf.Target.ForUser(UserSid), wpf.Disabled) == null, "WPF is manual only and restorable for the user");
        wpf.Toggle(mpoState, mpoRecorder, ChangeValue.Missing);
        check(mpoState.Read(wpf.Target) == wpf.Disabled && mpoState.Read(AdvancedVideoSetting.Mpo.Target) == customMpo,
            "Disable WPF independently of MPO");
        wpf.Toggle(mpoState, mpoRecorder, wpf.Disabled);
        check(mpoState.Read(wpf.Target) == ChangeValue.Missing, "Enable WPF by returning to the default");
        var prepare = TweakCatalog.Prepare(desktop);
        var finish = TweakCatalog.Finish(desktop);
        check(prepare.Select(step => step.Id).SequenceEqual(Enumerable.Range(1, 12).Select(n => "1." + n)) &&
              finish.Select(step => step.Id).SequenceEqual(Enumerable.Range(1, 10).Select(n => "2." + n)) &&
              prepare.Select(step => step.Name).SequenceEqual(TweakCatalog.PrepareNames) &&
              finish.Select(step => step.Name).SequenceEqual(TweakCatalog.FinishNames) &&
              prepare.Concat(finish).All(step => step.Items.Count > 0),
            "Button 1 runs steps 1.1-1.12 and button 2 runs 2.1-2.10 with the catalog's short names");

        IReadOnlyList<ChangeTarget> Targets(IEnumerable<TweakStep> steps, string id) =>
            steps.Single(step => step.Id == id).PlannedChanges().Select(change => change.Target).ToArray();
        var updateStep = prepare.Single(step => step.Id == "1.11");
        check(Targets(prepare, "1.11").Where(target => target.Kind == ChangeKind.ServiceStartType).Select(target => target.Location)
                  .SequenceEqual(new[] { "wuauserv" }) &&
              Targets(prepare, "1.11").Where(target => target.Kind == ChangeKind.PolicyValue).Select(target => target.Name).OrderBy(name => name)
                  .SequenceEqual(new[] { "AUOptions", "NoAutoUpdate" }) &&
              updateStep.Items.All(item => item.ActionId == TweakCatalog.WindowsUpdateActionId) &&
              prepare.Concat(finish).Where(step => step.Id != "1.11").SelectMany(step => step.Items).All(item => item.ActionId != TweakCatalog.WindowsUpdateActionId),
            "Step 1.11 declares exactly the update service and two policies, and only they carry the Windows Update action id");
        check(Targets(prepare, "1.6").Count(target => target.Kind == ChangeKind.ScheduledTaskState) == 5 &&
              Targets(prepare, "1.6").Where(target => target.Kind == ChangeKind.ServiceStartType).Select(target => target.Location).SequenceEqual(new[] { "IntelTelemetryAgent", "AUEPLauncher", "CoworkVMService", "DiagTrack", "dmwappushservice" }) &&
              Targets(prepare, "1.3").Where(target => target.Kind == ChangeKind.WindowsFeature).Select(target => target.Location).SequenceEqual(new[] { "NetFx3", "LegacyComponents", "DirectPlay" }) &&
              Targets(prepare, "1.9").SequenceEqual(new[] { TrimAccessor.Target, PagefileAccessor.Target }) &&
              Targets(finish, "2.8").Where(target => target.Kind == ChangeKind.BootSetting).Select(target => target.Name)
                  .SequenceEqual(new[] { "useplatformclock", "disabledynamictick" }) &&
              Targets(finish, "2.8").Any(target => target.Kind == ChangeKind.RegistryValue && target.Name == "GlobalTimerResolutionRequests" &&
                  target.Location.EndsWith(@"Session Manager\kernel", StringComparison.OrdinalIgnoreCase)),
            "Privacy, components, pagefile and boot steps declare their exact targets (2.8 inclui o timer global)");
        var priorityTargets = Targets(finish, "2.3");
        check(priorityTargets.Select(target => target.Location[(CatalogTargets.IfeoRoot.Length + 1)..^@"\PerfOptions".Length])
                  .SequenceEqual(new[] { "cs2.exe", "FortniteClient-Win64-Shipping.exe", "VALORANT-Win64-Shipping.exe" }) &&
              priorityTargets.All(target => target.Kind == ChangeKind.IfeoPerfOptions && target.Name == "CpuPriorityClass"),
            "Game priority targets only found games (Riot games included), never Java or generic launcher names");

        check(TweakSafety.Forbidden(new ChangeTarget(ChangeKind.RegistryValue, TweakSafety.HvciScenario, "Enabled")) is null &&
              TweakSafety.Forbidden(new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity")) is not null &&
              TweakCatalog.All(TweakTestData.Desktop("NVIDIA")).SelectMany(step => step.Items).Any(item => item.ActionId == "1.6.integridade-memoria"),
            "Memory Integrity (HVCI) Enabled is the only DeviceGuard value the catalog may change (step 1.6, undoable); VBS stays blocked");

        // --- regra do VALORANT (dono, 15 Dez 2026): quem joga fica com a HVCI ligada ---------------
        {
            var now = new DateTime(2026, 12, 15, 22, 0, 0);
            var play = ValorantPlaytime.Summarize(new[]
            {
                new ValorantPlaytime.Session(now.AddDays(-1).AddHours(-3), now.AddDays(-1)),       // 3 h ontem
                new ValorantPlaytime.Session(now.AddDays(-2).AddHours(-2), now.AddDays(-2)),       // 2 h anteontem
                new ValorantPlaytime.Session(now.AddDays(-10).AddHours(-5), now.AddDays(-10)),     // fora da semana
            }, now);
            var none = ValorantPlaytime.Summarize(new[] { new ValorantPlaytime.Session(now.AddDays(-30), now.AddDays(-30).AddHours(2)) }, now);
            check(play.HoursLast7Days == 5 && play.DaysLast7Days == 2 && play.SessionsLast7Days == 2 && play.KeepsMemoryIntegrity &&
                  !none.KeepsMemoryIntegrity && none.HoursLast7Days == 0 &&
                  !ValorantPlaytime.Summarize(new[] { new ValorantPlaytime.Session(now.AddDays(-10).AddHours(-5), now.AddDays(-10)) }, now).KeepsMemoryIntegrity &&
                  ValorantPlaytime.ParseStart("\uFEFFLog file open, 12/13/26 17:12:31") == new DateTime(2026, 12, 13, 17, 12, 31) &&
                  ValorantPlaytime.ParseStart("RiotClient started") is null,
                "VALORANT playtime: hours and days of the last 7 days from the game's own logs; 7-day window decides the rule (a match 10 days ago no longer counts)");
            var player = TweakTestData.Desktop("NVIDIA") with { Valorant = play };
            var nonPlayer = TweakTestData.Desktop("NVIDIA") with { Valorant = none };
            TweakItem ValItem(MachineProfile profile, string action) => TweakCatalog.All(profile).SelectMany(step => step.Items).Single(item => item.ActionId == action);
            check(ValItem(player, "1.6.integridade-memoria").Precondition(player) is { } why && why.Contains("VALORANT") &&
                  ValItem(nonPlayer, "1.6.integridade-memoria").Precondition(nonPlayer) is null &&
                  ValItem(TweakTestData.Desktop("NVIDIA"), "1.6.integridade-memoria").Precondition(TweakTestData.Desktop("NVIDIA")) is null,
                "Step 1.6 skips turning Memory Integrity off for VALORANT players; everyone else still gets it");
            check(ValItem(player, "2.1.valorant-hvci").Precondition(player) is null &&
                  ValItem(nonPlayer, "2.1.valorant-hvci").Precondition(nonPlayer) is not null &&
                  ValItem(player, "2.1.valorant-hvci").Targets.Single() is var t && t.Location == TweakSafety.HvciScenario && t.Name == "Enabled" &&
                  TweakSafety.Forbidden(t) is null,
                "Button 2 turns Memory Integrity back on only for VALORANT players (same allowed DeviceGuard value, undoable)");
        }

        // --- guarda: nada proibido no catálogo inteiro --------------------------------------------
        var rich = TweakTestData.Desktop("NVIDIA", "AMD", "Intel") with
        {
            GameExecutables = new[] { "cs2.exe", "VALORANT.exe", "RiotClientServices.exe", "EasyAntiCheat_launcher.exe", "BEService.exe",
                "java.exe", "javaw.exe", "FACEIT.exe", "vgc.exe", "eldenring.exe", "start_protected_game.exe" },
        };
        var everyTarget = TweakCatalog.All(rich).SelectMany(step => step.PlannedChanges()).Select(change => change.Target).ToArray();
        var forbidden = everyTarget.Select(target => (target, reason: TweakSafety.Forbidden(target))).Where(pair => pair.reason is not null).ToArray();
        check(forbidden.Length == 0 && everyTarget.Length > 80,
            "Guard: no target in the whole step catalog touches VBS/HVCI, Defender, firewall rules, UAC, SmartScreen, CPU mitigations or anti-cheat" +
            (forbidden.Length == 0 ? "" : " — " + forbidden[0].target.Describe()));
        check(everyTarget.Where(target => target.Kind == ChangeKind.IfeoPerfOptions).Select(target => target.Location)
                  .SequenceEqual(new[] { "cs2.exe", "eldenring.exe", "VALORANT.exe" }.Select(exe => CatalogTargets.IfeoCpuPriority(exe).Location)),
            "Guard: Riot Client, Vanguard, EasyAntiCheat, BattlEye, FACEIT and Java never get forced priority (the Riot game itself does)");
        var knownBad = new (ChangeTarget Target, ChangeValue? Value)[]
        {
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity"), null),
            // Só o "Enabled" do HVCI é liberado (item 1.6, pedido do dono 11 Dez 2026); o resto da chave segue barrado.
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Locked"), null),
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverride"), null),
            // A exceção do timer global é só para GlobalTimerResolutionRequests: qualquer outro valor no kernel segue barrado.
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "ObCaseInsensitive"), null),
            (new(ChangeKind.PolicyValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring"), null),
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA"), null),
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled"), null),
            (new(ChangeKind.RegistryValue, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile", "EnableFirewall"), null),
            (new(ChangeKind.ServiceStartType, "WinDefend"), null),
            (new(ChangeKind.ServiceStartType, "vgc"), null),
            (new(ChangeKind.BootSetting, "{current}", "hypervisorlaunchtype"), null),
            (new(ChangeKind.BootSetting, "{current}", "testsigning"), null),
            (new(ChangeKind.WindowsFeature, "Microsoft-Hyper-V-All"), null),
            (CatalogTargets.IfeoCpuPriority("RiotClientServices.exe"), null),
            (CatalogTargets.IfeoCpuPriority("vgc.exe"), null),
            (CatalogTargets.IfeoCpuPriority("javaw.exe"), null),
            (new(ChangeKind.RegistryValue, CatalogTargets.IfeoRoot + @"\cs2.exe", "Debugger"), null),
            (PagefileAccessor.Target, ChangeValue.Of("manual")),
        };
        check(knownBad.All(bad => TweakSafety.Forbidden(bad.Target, bad.Value) is not null),
            "Guard self-test: VBS, HVCI, CPU mitigations, Defender, UAC, SmartScreen, firewall, hypervisor, test signing, Hyper-V, IFEO on anti-cheat/Java and pagefile removal are all caught");

        // --- leitura inicial cobre tudo ----------------------------------------------------------
        var baselineTargets = TweakCatalog.BaselineTargets(rich);
        var baselineKeys = baselineTargets.Select(change => change.Target.Key).ToHashSet(StringComparer.Ordinal);
        check(everyTarget.All(target => baselineKeys.Contains(target.Key)) &&
              baselineTargets.Select(change => change.Target.Key).Distinct().Count() == baselineTargets.Count,
            "The first-run baseline is driven by the target list: every target of every step is in it, once");
        var baselineMachine = TweakTestData.Machine(rich);
        var baselineStore = new MachineBaselineStore(Path.Combine(root, "tweaks-baseline"));
        var captured = baselineStore.CaptureIfMissing(baselineTargets, baselineMachine.Accessor, () => new Dictionary<string, string>(), T0, UserSid);
        var capturedKeys = captured.Baseline.Entries.Select(entry => entry.Target.Key).ToHashSet(StringComparer.Ordinal);
        check(captured.Created && everyTarget.All(target => capturedKeys.Contains(target.ForUser(UserSid).Key)) &&
              captured.Baseline.Entries.Where(entry => entry.Target.Kind is ChangeKind.BootSetting or ChangeKind.PagefileSetting or
                  ChangeKind.WindowsFeature or ChangeKind.ScheduledTaskState).All(entry => entry.Original is not null),
            "The baseline stores an original for every new target, including BCD, pagefile, features and tasks");

        // --- execução completa num PC de mesa ----------------------------------------------------
        var full = Arrange("tweaks-full", desktop);
        var original = TweakTestData.Machine(desktop);
        var first = RunAll(full.Context, prepare.Concat(finish));
        check(Item(first, "ntfs-trim").Kind == ItemOutcomeKind.Applied &&
            full.Machine.Accessor.Read(TrimAccessor.Target) == TrimAccessor.Enabled &&
            Item(first, "steam-web").Kind == ItemOutcomeKind.Applied &&
            full.Machine.Accessor.Read(Targets(finish, "2.1").Single(t => t.Name == "GPUAccelWebViewsV3")).Data == "0",
            "NTFS TRIM and Steam GPU web rendering are applied by the unified catalog");
        bool rejectedTrim = false;
        try { new TrimAccessor(_ => new ProcessResult(0, "ReFS DisableDeleteNotify = 1")).Read(TrimAccessor.Target); }
        catch (InvalidOperationException) { rejectedTrim = true; }
        check(rejectedTrim, "Never derive NTFS TRIM from ReFS");
        var failed = first.Where(outcome => outcome.Kind == ItemOutcomeKind.Failed).ToArray();
        check(failed.Length == 0 && prepare.Concat(finish).All(step => step.Items.All(item => first.Any(outcome => outcome.StepId == step.Id && (outcome.ItemId == item.Id || item.Id == "logs" && outcome.ItemId.StartsWith("log-"))))) &&
              first.Count(outcome => outcome.Kind == ItemOutcomeKind.Applied) > 50,
            "A full run on a desktop applies the catalog with an outcome for every item" + (failed.Length == 0 ? "" : " — " + failed[0].Title + ": " + failed[0].Detail));
        check(full.System.BaselineRequest is { } request && TweakCatalog.All(desktop).SelectMany(step => step.PlannedChanges()).Select(change => change.Target)
                  .All(target => request.Any(change => change.Target.Key == target.Key)),
            "Step 1.1 hands the full target list to the baseline");
        check(full.Machine.State[WindowsTweaks.ActivePowerSchemeTarget].Data == CatalogTargets.UltimatePerformanceScheme &&
              full.Machine.Pagefile.Value.Serialize() == @"manual|C:\pagefile.sys=16384-49152" &&
              !full.Machine.Tools.Bcd.ContainsKey("useplatformclock") && full.Machine.Tools.Bcd["disabledynamictick"] == "Sim" &&
              full.Machine.Tools.Services["wuauserv"] == 3 && full.Machine.Tools.Services["WaaSMedicSvc"] == 3 && full.Machine.Tools.Services["XblGameSave"] == 3 &&
              full.Machine.Tools.Features["DirectPlay"] == "Enable Pending" && full.Machine.Tools.Tasks.Values.All(enabled => !enabled) &&
              full.Machine.State[DnsStateAccessor.TargetFor("Ethernet")].Data == "1.1.1.1,1.0.0.1",
            "Desktop run: Ultimate Performance plan, fixed pagefile, BCD values, services, features, tasks and the fastest DNS");
        check(Item(first, "timer-global") is { Kind: ItemOutcomeKind.Applied } timerGlobal &&
              timerGlobal.AppliedValues.Single() is { } timerValue &&
              timerValue.Target.Location.EndsWith(@"Session Manager\kernel", StringComparison.OrdinalIgnoreCase) &&
              timerValue.Target.Name == "GlobalTimerResolutionRequests" &&
              timerValue.Value.DataKind == ChangeDataKinds.DWord && timerValue.Value.Data == "1",
            "Timer global: step 2.8 sets GlobalTimerResolutionRequests=1 so the fine timer applies system-wide (reversible)");
        var journal = full.Journal.Load().Entries;
        check(journal.Where(entry => entry.ActionId == TweakCatalog.WindowsUpdateActionId).Select(entry => entry.Target.Kind).OrderBy(kind => kind)
                  .SequenceEqual(new[] { ChangeKind.ServiceStartType, ChangeKind.PolicyValue, ChangeKind.PolicyValue }.OrderBy(kind => kind)),
            "Windows Update block is journaled as its own entries, so 'Religar' can restore exactly those");
        check(journal.Where(entry => entry.Target.Kind == ChangeKind.NonRestorable).Select(entry => entry.ActionId)
                  .Any(id => id.StartsWith("componente-vcredist-x64", StringComparison.Ordinal)) &&
              journal.Any(entry => entry.Target.Kind == ChangeKind.NonRestorable && entry.ActionId.StartsWith("limpeza-cache-windows-update-", StringComparison.Ordinal)) &&
              journal.Any(entry => entry.Target.Kind == ChangeKind.NonRestorable && entry.ActionId.StartsWith("verificacao-integridade-", StringComparison.Ordinal)) &&
              journal.Single(entry => entry.ActionId.StartsWith("logs-de-eventos-", StringComparison.Ordinal)).Applied!.Data!.Contains(@"Application.evtx"),
            "Installed runtimes, the Windows Update cache, sfc and cleared logs are journaled as not restorable, with the exported files listed");
        var appliedValues = first.SelectMany(outcome => outcome.AppliedValues).ToArray();
        check(appliedValues.All(value => TweakSafety.Forbidden(value.Target, value.Value) is null && allow.Reject(value.Target.ForUser(UserSid), value.Value) is null),
            "Every value the catalog writes passes the safety guard and the restorer's allow-list format");
        check(Item(first, "conferencia").Kind == ItemOutcomeKind.Applied,
            "Step 2.10 re-reads every applied value and confirms it");

        // --- idempotência: segunda execução só confere --------------------------------------------
        var beforeSecond = full.Journal.Load().Entries.Where(entry => entry.Target.Kind != ChangeKind.NonRestorable)
            .ToDictionary(entry => entry.Target.Key, entry => entry.Before, StringComparer.Ordinal);
        var second = RunAll(full.Context, prepare.Concat(finish).Where(step => step.Items.Any(item => item.Restorable)));
        var afterSecond = full.Journal.Load().Entries.Where(entry => entry.Target.Kind != ChangeKind.NonRestorable)
            .ToDictionary(entry => entry.Target.Key, entry => entry.Before, StringComparer.Ordinal);
        var secondSet = second.Where(outcome => prepare.Concat(finish).SelectMany(step => step.Items)
            .Any(item => item.Id == outcome.ItemId && item.Restorable && item.Precondition(desktop) is null)).ToArray();
        check(secondSet.Length > 40 && secondSet.All(outcome => outcome.Kind == ItemOutcomeKind.AlreadySet) &&
              afterSecond.Count == beforeSecond.Count && beforeSecond.All(pair => afterSecond[pair.Key].SameAs(pair.Value)),
            "Running the steps twice journals only the first 'before'; the second run reports 'já estava'");

        // --- restauração de cada tipo novo pelo motor de restauração -----------------------------
        var restore = new RestoreEngine(full.Journal, full.Machine.Accessor, () => T0, allow).Run("teste");
        var mismatched = prepare.Concat(finish).SelectMany(step => step.PlannedChanges()).Select(change => change.Target)
            .Where(target => !full.Machine.Accessor.Read(target).SameAs(original.Accessor.Read(target))).ToArray();
        check(restore.Succeeded && restore.Failed.Count == 0 && restore.Rejected.Count == 0 && mismatched.Length == 0 &&
              restore.Restored.Select(item => item.Entry.Target.Kind).ToHashSet().IsSupersetOf(new[]
              {
                  ChangeKind.NtfsTrim, ChangeKind.BootSetting, ChangeKind.PagefileSetting, ChangeKind.WindowsFeature, ChangeKind.ScheduledTaskState,
                  ChangeKind.ServiceStartType, ChangeKind.PowerSetting, ChangeKind.PowerScheme, ChangeKind.Dns, ChangeKind.IfeoPerfOptions,
                  ChangeKind.PolicyValue, ChangeKind.RegistryValue,
              }) && restore.NotRestorable.Count >= 4,
            "Restore round-trip: BCD, pagefile, features, tasks, services, power, DNS, IFEO and policies all return through RestoreEngine" +
            (mismatched.Length == 0 ? "" : " — " + mismatched[0].Describe()) + (restore.Failed.Count == 0 ? "" : " — " + restore.Failed[0].Detail) +
            (restore.Rejected.Count == 0 ? "" : " — recusado " + restore.Rejected[0].Entry.Target.Describe() + ": " + restore.Rejected[0].Detail));
        check(full.Machine.Tools.Bcd["useplatformclock"] == "Sim" && !full.Machine.Tools.Bcd.ContainsKey("disabledynamictick") &&
              full.Machine.Pagefile.Value.Automatic && full.Machine.Tools.Features["DirectPlay"] == "Disabled" &&
              full.Machine.Tools.Tasks.Values.All(enabled => enabled) && full.Machine.Tools.Services["WaaSMedicSvc"] == 3,
            "After restore: useplatformclock is back, dynamic tick unset, pagefile automatic, features off, tasks on, services original");

        // --- notebook e fabricante ---------------------------------------------------------------
        var laptop = TweakTestData.Notebook();
        var portable = Arrange("tweaks-notebook", laptop);
        var laptopRun = RunAll(portable.Context, TweakCatalog.All(laptop));
        // Notebook recebe Alto desempenho + o "pacote de desempenho" (limitação de energia, PCIe, placa de rede e tick
        // dinâmico — pedido do dono, 23 Nov 2026, notebook gamer precisa de FPS mesmo esquentando). Só continuam só
        // desktop os que não dão FPS e são a segurança/bateria do note: hibernação e tela/suspensão "nunca".
        check(new[] { "hibernacao", "tela-nunca", "suspensao-nunca" }
                  .All(id => Item(laptopRun, id) is { Kind: ItemOutcomeKind.Skipped } skipped && skipped.Detail.Contains("Notebook")) &&
              new[] { "plano-desempenho", "usb-seletiva", "limitacao-energia", "pcie-aspm", "placa-de-rede", "disabledynamictick" }
                  .All(id => Item(laptopRun, id).Kind == ItemOutcomeKind.Applied) &&
              portable.Machine.State[WindowsTweaks.ActivePowerSchemeTarget].Data == CatalogTargets.HighPerformanceScheme &&
              Item(laptopRun, "usb-seletiva").AppliedValues.Single().Target.Location.StartsWith(CatalogTargets.HighPerformanceScheme, StringComparison.Ordinal) &&
              Item(laptopRun, "pcie-aspm").AppliedValues.Single().Target.Location.StartsWith(CatalogTargets.HighPerformanceScheme, StringComparison.Ordinal) &&
              !portable.System.Calls.Any(call => call.StartsWith("create-scheme", StringComparison.Ordinal)),
            "Notebook: Alto desempenho + the performance pack (power throttling, PCIe, NIC, dynamic tick) apply; only hibernation and screen/sleep 'never' stay desktop-only; AC changes land on the activated plan");
        check(TweakCatalog.All(laptop).Concat(TweakCatalog.All(desktop)).SelectMany(step => step.PlannedChanges())
                  .Where(change => change.Target.Kind == ChangeKind.PowerSetting && change.Target.Location != CatalogTargets.HibernateLocation)
                  .All(change => change.Target.Name == "AC"),
            "Battery (DC) power settings are never targeted");
        check(new[] { "hibernacao", "plano-desempenho", "limitacao-energia", "pcie-aspm", "placa-de-rede", "disabledynamictick" }
                  .All(id => Item(first, id).Kind == ItemOutcomeKind.Applied),
            "Desktop: the desktop-only items run");
        // ULPS só com duas ou mais placas AMD (auditoria I7).
        var amd = TweakTestData.Desktop("AMD") with { AmdDisplayIndexes = new[] { "0000", "0001" } };
        var amdRun = RunAll(Arrange("tweaks-amd", amd).Context, TweakCatalog.Finish(amd).Where(step => step.Id == "2.4"));
        var nvidiaRun = first.Where(outcome => outcome.StepId == "2.4").ToArray();
        check(Item(amdRun, "amd-ulps").Kind == ItemOutcomeKind.Applied && Item(amdRun, "servico-nvtelemetrycontainer").Kind == ItemOutcomeKind.Skipped &&
              Item(nvidiaRun, "amd-ulps").Kind == ItemOutcomeKind.Skipped && Item(nvidiaRun, "servico-nvtelemetrycontainer").Kind == ItemOutcomeKind.Applied,
            "Vendor items: AMD ULPS only with AMD, NVIDIA telemetry only with NVIDIA");

        var limited = desktop with { HagsSupported = false, BitLockerOn = null, SystemProtectionOn = false, WindowsBuild = 19045 };
        var limitedRun = Arrange("tweaks-limited", limited);
        limitedRun.System.Winget = null;
        var limitedOutcomes = RunAll(limitedRun.Context, TweakCatalog.All(limited));
        check(Item(limitedOutcomes, "hags").Kind == ItemOutcomeKind.Skipped && Item(limitedOutcomes, "jogos-em-janela").Kind == ItemOutcomeKind.Skipped &&
              Item(limitedOutcomes, "useplatformclock").Detail.Contains("BitLocker") && Item(limitedOutcomes, "disabledynamictick").Kind == ItemOutcomeKind.Skipped &&
              !limitedRun.Machine.Tools.Calls.Any(call => call.File.EndsWith("bcdedit.exe", StringComparison.Ordinal)) &&
              Item(limitedOutcomes, "ponto").Kind == ItemOutcomeKind.Skipped && !limitedRun.System.Calls.Any(call => call.StartsWith("restore-point", StringComparison.Ordinal)) &&
              Item(limitedOutcomes, "vcredist-x64") is { Kind: ItemOutcomeKind.Skipped } noWinget && noWinget.Detail.Contains("winget"),
            "Preconditions: HAGS support, Windows 11, BitLocker (BCD untouched when unknown), System Protection off and missing winget are skipped with a reason");

        // Visual C++ antigos no 1.3 (dono, 5 Dez 2026): só o que falta vai para o winget; o que já existe fica como está.
        var runtimeIds = TweakCatalog.RuntimePackages.Select(package => package.Id).ToHashSet(StringComparer.Ordinal);
        var vcPartial = Arrange("tweaks-runtimes-partial", desktop);
        foreach (var id in runtimeIds.Where(id => id != "vcredist-2005-x86")) vcPartial.System.Installed.Add(id);
        var vcPartialOutcomes = RunAll(vcPartial.Context, prepare.Where(step => step.Id == "1.3"));
        check(vcPartial.System.Calls.Where(call => call.StartsWith("winget:", StringComparison.Ordinal)).SequenceEqual(new[] { "winget:Microsoft.VCRedist.2005.x86" }) &&
              Item(vcPartialOutcomes, "vcredist-2005-x86").Kind == ItemOutcomeKind.Applied &&
              vcPartialOutcomes.Count(outcome => runtimeIds.Contains(outcome.ItemId)) == runtimeIds.Count &&
              vcPartialOutcomes.Where(outcome => runtimeIds.Contains(outcome.ItemId) && outcome.ItemId != "vcredist-2005-x86").All(outcome => outcome.Kind == ItemOutcomeKind.AlreadySet) &&
              vcPartial.Journal.Load().Entries.Count(entry => entry.Target.Kind == ChangeKind.NonRestorable && entry.ActionId.StartsWith("componente-", StringComparison.Ordinal)) == 1,
            "Step 1.3 sends only the missing runtime to winget (old Visual C++ included); installed ones are left alone and only the new one is journaled");
        var vcRefused = Arrange("tweaks-runtimes-refused", desktop);
        vcRefused.System.InstallSucceeds = false;
        var vcRefusedOutcomes = RunAll(vcRefused.Context, prepare.Where(step => step.Id == "1.3"));
        check(vcRefusedOutcomes.Where(outcome => runtimeIds.Contains(outcome.ItemId)).All(outcome => outcome.Kind == ItemOutcomeKind.Failed && outcome.Detail.Contains("código 1")) &&
              vcRefused.System.Calls.Count(call => call.StartsWith("winget:", StringComparison.Ordinal)) == runtimeIds.Count &&
              Item(vcRefusedOutcomes, "netfx3").Kind == ItemOutcomeKind.Applied && Item(vcRefusedOutcomes, "directplay").Kind == ItemOutcomeKind.Applied &&
              !vcRefused.Journal.Load().Entries.Any(entry => entry.ActionId.StartsWith("componente-", StringComparison.Ordinal)),
            "Step 1.3: a runtime winget could not install is reported as not applied with the exit code, never journaled, and .NET 3.5/DirectPlay still run");
        // Rede de segurança: se uma instalação tirar um componente que já estava (o 2005 x86 do winget já "conheceu" o x64),
        // o item que sumiu vira falha com o motivo, e o relatório não o conta mais como "já estava".
        var vcLost = Arrange("tweaks-runtimes-lost", desktop);
        foreach (var id in runtimeIds.Where(id => id != "vcredist-2005-x86")) vcLost.System.Installed.Add(id);
        vcLost.System.RemovesOnInstall["Microsoft.VCRedist.2005.x86"] = "vcredist-2005-x64";
        var vcLostOutcomes = RunAll(vcLost.Context, prepare.Where(step => step.Id == "1.3"));
        var vcLostReport = StageReport.Build(prepare: true, vcLostOutcomes, TimeSpan.FromSeconds(30), simulated: false);
        var vcLostRows = vcLostReport.Rows.Select(row => row.Text).ToArray();
        check(Item(vcLostOutcomes, "vcredist-2005-x86").Kind == ItemOutcomeKind.Applied &&
              vcLostOutcomes.Where(outcome => outcome.ItemId == "vcredist-2005-x64").Select(outcome => outcome.Kind)
                  .SequenceEqual(new[] { ItemOutcomeKind.AlreadySet, ItemOutcomeKind.Failed }) &&
              vcLostOutcomes.Last(outcome => outcome.ItemId == "vcredist-2005-x64").Detail
                  .StartsWith("Sumiu depois que o winget instalou Visual C++ 2005 x86", StringComparison.Ordinal) &&
              vcLostOutcomes.Count(outcome => outcome.Kind == ItemOutcomeKind.Failed) == 1 &&
              vcLostRows.Contains("1 componente instalado (fica no PC; o Desfazer não remove).") &&
              vcLostRows.Contains("11 já estavam no ponto certo (não foram mexidos).") &&
              vcLostReport.Rows.Any(row => row.Warn && row.Text == "1 item não aplicado." &&
                  row.Detail == "Visual C++ 2005 x64: Sumiu depois que o winget instalou Visual C++ 2005 x86; para reinstalar, desfaça no Perfil e rode a etapa 1 de novo."),
            "Step 1.3 safety net: a component that vanished after another install is shown on screen with why and how to get it back, and no longer counted as already there");
        // winget preso atrás de outra instalação: o primeiro passa do tempo e vira falha; os outros nem chamam o winget.
        var vcStuck = Arrange("tweaks-runtimes-stuck", desktop);
        vcStuck.System.InstallTimesOut = true;
        var vcStuckOutcomes = RunAll(vcStuck.Context, prepare.Where(step => step.Id == "1.3"));
        var vcStuckRuntimes = vcStuckOutcomes.Where(outcome => runtimeIds.Contains(outcome.ItemId)).ToArray();
        check(vcStuck.System.Calls.Count(call => call.StartsWith("winget:", StringComparison.Ordinal)) == 1 &&
              vcStuckRuntimes[0].Kind == ItemOutcomeKind.Failed &&
              vcStuckRuntimes.Skip(1).All(outcome => outcome.Kind == ItemOutcomeKind.Skipped &&
                  outcome.Detail == "O winget não respondeu a tempo; o componente não foi instalado.") &&
              vcStuckRuntimes.Length == runtimeIds.Count && Item(vcStuckOutcomes, "netfx3").Kind == ItemOutcomeKind.Applied,
            "Step 1.3: after one winget timeout the other components skip winget (no 15 min wait per package) and say why");

        var tightDisk = desktop with { SystemDriveTotalBytes = 100L << 30, SystemDriveFreeBytes = 10L << 30, SystemPagefileAllocatedBytes = 1L << 30 };
        var tight = Arrange("tweaks-pagefile-tight", tightDisk);
        var tightOutcome = RunAll(tight.Context, TweakCatalog.Prepare(tightDisk).Where(step => step.Id == "1.9")).Single(x => x.ItemId == "pagefile");
        check(tightOutcome.Kind == ItemOutcomeKind.Skipped && tight.Machine.Pagefile.Writes == 0 && tight.Machine.Pagefile.Value.Automatic,
            "Pagefile step keeps automatic when the 15% free-space guard trips");

        // --- falha de um item não derruba os outros ------------------------------------------------
        var isolation = Arrange("tweaks-isolation", desktop);
        // (Antes era o Copilot; no 24H2 ele é pulado, então o item com dois valores usado aqui é o histórico.)
        const string activity = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\System";
        var publishPolicy = new ChangeTarget(ChangeKind.PolicyValue, activity, "UploadUserActivities");
        var feedPolicy = new ChangeTarget(ChangeKind.PolicyValue, activity, "EnableActivityFeed");
        var unified = new OptimizationLifecycle().Prepare(T0, "boot", "snapshot") with { UnifiedRun = true };
        check(unified.CanFinish("boot", T0) && !unified.CanFinish(null, T0) &&
              OptimizationPageState.From(unified, T0, canFinish: true, currentBootId: "boot").CanFinish,
            "Unified preparation continues in the same known boot");
        var done = unified.Complete(T0, "boot", "report", true);
        check(!done.CanActivateGameMode("boot", T0) && done.CanActivateGameMode("next", T0),
            "Unified cycle needs one final restart");
        var retry = Arrange("unified-retry", desktop);
        var pauses = new List<int>();
        retry.Machine.State.IgnoreWritesFor.Add(publishPolicy.Key);
        var paced = new TweakContext(retry.Context.Accessor, retry.Context.Recorder, desktop, retry.System)
        {
            Pause = ms => { pauses.Add(ms); if (ms == 600) retry.Machine.State.IgnoreWritesFor.Clear(); }
        };
        var stepRetry = prepare.Single(s => s.Id == "1.6");
        var retried = TweakRunner.RunStep(stepRetry, paced);
        check(Item(retried, "historico") is { Retries: 1, Kind: ItemOutcomeKind.Applied } &&
              pauses.Count(ms => ms == 600) == 1 && pauses.Contains(120), "One retry after unconfirmed write");
        var writes = retry.Machine.State.Writes.Count;
        TweakRunner.RunStep(stepRetry, paced);
        check(writes == retry.Machine.State.Writes.Count, "No duplicate writes on repeated verification");
        isolation.Machine.State.FailWritesFor.Add(publishPolicy.Key);
        var privacy = RunAll(isolation.Context, TweakCatalog.Prepare(desktop).Where(step => step.Id == "1.6"));
        check(Item(privacy, "historico").Kind == ItemOutcomeKind.Failed && isolation.Machine.State[feedPolicy] is { Exists: false } &&
              !isolation.Journal.Load().Entries.Any(entry => entry.Target.Name is "EnableActivityFeed" or "PublishUserActivities" or "UploadUserActivities") &&
              Item(privacy, "busca").Kind == ItemOutcomeKind.Applied && Item(privacy, "telemetria").Kind == ItemOutcomeKind.Applied &&
              privacy.Count(outcome => outcome.Kind == ItemOutcomeKind.Applied) == privacy.Count(outcome => outcome.Kind != ItemOutcomeKind.Skipped) - 1,
            "A failed item is undone (its other value goes back) and reported; every other item still runs");

        var refused = Arrange("tweaks-wu-refused", desktop);
        refused.Machine.Tools.RefusedServices.Add("wuauserv");
        var block = RunAll(refused.Context, TweakCatalog.Prepare(desktop).Where(step => step.Id == "1.11"));
        var refusedEntries = refused.Journal.Load().Entries;
        check(Item(block, "servico-wuauserv") is { Kind: ItemOutcomeKind.Failed } medic && medic.Detail.Contains("Não aplicado") && medic.Detail.Contains("recusou") &&
              Item(block, "politicas").Kind == ItemOutcomeKind.Applied &&
              refused.Machine.Tools.Services["wuauserv"] == 2 && !refusedEntries.Any(entry => entry.Target.Location == "wuauserv") &&
              refusedEntries.All(entry => entry.ActionId == TweakCatalog.WindowsUpdateActionId) &&
              !refused.Machine.Tools.Calls.Any(call => call.Args.Any(arg => arg.Contains("takeown", StringComparison.OrdinalIgnoreCase) || arg.Contains("icacls", StringComparison.OrdinalIgnoreCase))),
            "Windows Update: a protected service that refuses is reported as not applied, without hacks; the rest of the block applies");

        // --- logs de eventos: copia antes de limpar, limite de 300 MB -----------------------------
        var logs = Arrange("tweaks-logs", desktop);
        RunAll(logs.Context, TweakCatalog.Finish(desktop).Where(step => step.Id == "2.9"));
        check(logs.System.Calls.Where(call => call.StartsWith("export:") || call.StartsWith("clear:") || call == "log-folder")
                  .SequenceEqual(new[] { "log-folder", "export:Application", "clear:Application", "export:System", "clear:System", "export:Setup", "clear:Setup" }),
            "Each event log is exported to the admin-only folder before it is cleared");
        var partial = Arrange("tweaks-logs-partial", desktop);
        partial.System.FailExport.Add("System");
        var partialOutcomes = RunAll(partial.Context, TweakCatalog.Finish(desktop).Where(step => step.Id == "2.9"));
        check(!partial.System.Calls.Contains("clear:System") && partial.System.Calls.Contains("clear:Application") &&
              Item(partialOutcomes, "log-system").Kind == ItemOutcomeKind.Skipped && Item(partialOutcomes, "log-setup").Kind == ItemOutcomeKind.Applied &&
              !partial.Journal.Load().Entries.Single(entry => entry.Target.Kind == ChangeKind.NonRestorable).Applied!.Data!.Contains("System.evtx"),
            "A log whose export failed is not cleared, and is not listed as exported");
        var huge = Arrange("tweaks-logs-huge", desktop);
        huge.System.LogSizes["Application"] = 400L * 1024 * 1024;
        var hugeOutcomes = RunAll(huge.Context, TweakCatalog.Finish(desktop).Where(step => step.Id == "2.9"));
        check(!huge.System.Calls.Any(call => call.StartsWith("export:") || call.StartsWith("clear:")) &&
              hugeOutcomes.Count == 3 && hugeOutcomes.All(outcome => outcome.Kind == ItemOutcomeKind.Skipped && outcome.Detail.Contains("300 MB")) &&
              huge.Journal.Load().Entries.Count == 0,
            "If the exports would exceed 300 MB, no log is exported or cleared");

        // --- diário indisponível no meio: a transação desfaz o que já mudou -------------------------
        var broken = Arrange("tweaks-journal-broken", desktop);
        var brokenSteps = TweakCatalog.Finish(desktop).Take(3).ToArray();
        var transaction = OptimizationTransaction.Execute(TweakRunner.AsTransactionSteps(brokenSteps, broken.Context, index =>
        {
            if (index != 2) return;
            File.WriteAllText(broken.Journal.MainPath, "x");
            File.WriteAllText(broken.Journal.BackupPath, "y");
        }), new OptimizationRunSnapshotStore(Path.Combine(root, "tweaks-journal-broken-snapshots")), recorder: null);
        var brokenOriginal = TweakTestData.Machine(desktop);
        var touched = brokenSteps.Take(2).SelectMany(step => step.PlannedChanges()).Select(change => change.Target).ToArray();
        check(!transaction.Succeeded && transaction.FailedActionId == "etapa-2.3" && transaction.RollbackCompleted &&
              transaction.Failure!.Contains("nada foi alterado", StringComparison.Ordinal) &&
              touched.All(target => broken.Machine.Accessor.Read(target).SameAs(brokenOriginal.Accessor.Read(target))) &&
              broken.Context.Changed.Count > 10,
            "If the journal refuses mid-run, the transaction stops and every value this run wrote goes back");

        var preparedSnapshots = new OptimizationRunSnapshotStore(Path.Combine(root, "tweaks-prepare-snapshots"));
        var preparing = Arrange("tweaks-prepare-service", desktop);
        var lifecycle = OptimizationPreparationService.Execute(new OptimizationLifecycle(), T0, "boot-1",
            TweakRunner.AsTransactionSteps(TweakCatalog.Prepare(desktop), preparing.Context), preparedSnapshots, _ => { });
        check(lifecycle.Succeeded && lifecycle.Lifecycle.PreparedAtUtc is not null &&
              OptimizationPreparationService.IsVerifiedPreparationSnapshot(preparedSnapshots.Load(lifecycle.Lifecycle.PreparationSnapshotId!), lifecycle.Lifecycle.PreparationSnapshotId),
            "Button 1 through the preparation service produces a verified snapshot and the prepared lifecycle gate");
        var compensating = Arrange("tweaks-prepare-compensation", desktop);
        var compensated = OptimizationPreparationService.Execute(new OptimizationLifecycle(), T0, "boot-1",
            TweakRunner.AsTransactionSteps(TweakCatalog.Prepare(desktop), compensating.Context),
            new OptimizationRunSnapshotStore(Path.Combine(root, "tweaks-compensation-snapshots")), _ => throw new IOException("disco cheio"));
        var prepareOriginal = TweakTestData.Machine(desktop);
        check(!compensated.Succeeded && compensated.Compensation?.Succeeded == true &&
              TweakCatalog.Prepare(desktop).SelectMany(step => step.PlannedChanges()).Select(change => change.Target)
                  .All(target => compensating.Machine.Accessor.Read(target).SameAs(prepareOriginal.Accessor.Read(target))),
            "If the lifecycle gate cannot be saved, the preparation compensates every restorable value");

        // --- modo de teste nunca toca o Windows --------------------------------------------------
        var tripwire = new TripwireAccessor();
        var tripJournal = new ChangeJournal(Path.Combine(root, "tweaks-tripwire"));
        var previousAmbient = ChangeRecorder.Ambient;
        var tripwireTouched = false;
        tripwire.Touched = () => tripwireTouched = true;
        ChangeRecorder.Ambient = new ChangeRecorder(tripJournal, tripwire, () => T0, UserSid);
        try
        {
            var simulation = TweakSimulation.Context();
            var simulated = RunAll(simulation, TweakCatalog.All(simulation.Profile));
            check(simulation.Accessor is SimulatedStateAccessor && simulation.System is SimulatedTweakSystem && !simulation.Recorder.IsEnabled &&
                  simulated.Count > 60 && simulated.All(outcome => outcome.Kind != ItemOutcomeKind.Failed) &&
                  !tripwireTouched && !File.Exists(tripJournal.MainPath),
                "Test mode runs every step against the in-memory simulation and never reaches a real accessor or the journal");
        }
        finally { ChangeRecorder.Ambient = previousAmbient; }

        check(TweakCatalog.MergeDirectXSettings("VRROptimizeEnable=0;SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable", "1") ==
              "VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;" &&
              TweakCatalog.MergeDirectXSettings(null, "SwapEffectUpgradeEnable", "1") == "SwapEffectUpgradeEnable=1;",
            "Windowed-game optimisation keeps the user's other DirectX preferences");

        var reportText = TweakReport.ToText("ETAPA 2 · OTIMIZAR", finish, first.Where(outcome => outcome.StepId.StartsWith("2.")).ToArray(), T0);
        check(reportText.Contains("Data: 23 Nov 2026") && reportText.Contains("2.9 Logs de eventos") && reportText.Contains(": aplicado — ") &&
              reportText.Contains(": pulado — ") && !reportText.Contains("1.1 "),
            "The run report lists every item of the button with its result and a short date");
    }
}

/// <summary>Leitor que acusa qualquer uso: o modo de teste nunca pode chegar a ele.</summary>
sealed class TripwireAccessor : ISystemStateAccessor
{
    public Action? Touched { get; set; }
    public ChangeValue Read(ChangeTarget target) { Touched?.Invoke(); return ChangeValue.Missing; }
    public void Write(ChangeTarget target, ChangeValue value) => Touched?.Invoke();
}
