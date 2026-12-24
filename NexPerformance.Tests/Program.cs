using ResetExplode;
using System.Diagnostics;
using System.Text.Json;

var now = DateTimeOffset.Parse("2026-10-29T12:00:00Z");
var count = 0;
void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); count++; }
void Reject(Action action, string name) { try { action(); } catch (InvalidOperationException) { Check(true, name); return; } throw new Exception(name); }
void RejectArgument(Action action, string name) { try { action(); } catch (ArgumentException) { Check(true, name); return; } throw new Exception(name); }
var progressSteps = Enumerable.Range(0, 22).Select(i => new OptimizationProgress(i, 22)).ToArray();
Check(progressSteps[0].Start == 0 && progressSteps[^1].Limit == 99 &&
      progressSteps.Zip(progressSteps.Skip(1)).All(p => p.First.Limit < p.Second.Start),
    "Unified progress never resets between preparation and optimization");
var stalledStep = progressSteps[11];
Check(stalledStep.Observe(stalledStep.Target, TimeSpan.FromSeconds(2)) == stalledStep.Target &&
      stalledStep.Observe(stalledStep.Target, TimeSpan.FromSeconds(31)) == stalledStep.Target &&
      stalledStep.Observe(stalledStep.Target, TimeSpan.FromSeconds(32)) == stalledStep.Target + 1 &&
      stalledStep.Observe(stalledStep.Target, TimeSpan.FromSeconds(62)) == stalledStep.Limit &&
      stalledStep.Observe(stalledStep.Target, TimeSpan.FromMinutes(10)) == stalledStep.Limit,
    "30 seconds with no change advances the estimate one point within the current task");
using var settingsDirectory = new TemporarySettingsDirectory();
var restoreTest = settingsDirectory.CreateSettings();
var restoreSettings = restoreTest.Settings;
restoreSettings.TweakBackup["probe"] = "original";
var restoreNotApplied = new Tweak
{
    Id = "restore-probe",
    Title = "restore probe",
    Restore = _ => { },
    VerifyRestore = _ => false,
};
Reject(() => WindowsTweaks.RestoreAll(new[] { restoreNotApplied }, restoreSettings),
    "RestoreAll rejects a silent restoration mismatch");
Check(restoreSettings.TweakBackup.ContainsKey("probe"),
    "Failed verification preserves the recovery backup");
Check(AppSettings.LoadFrom(restoreTest.Path).TweakBackup.ContainsKey("probe"),
    "Failed restoration journal is persisted for another attempt");
var verifiedRestoreTest = settingsDirectory.CreateSettings();
var verifiedRestoreSettings = verifiedRestoreTest.Settings;
verifiedRestoreSettings.TweakBackup["probe"] = "original";
WindowsTweaks.RestoreAll(new[]
{
    new Tweak { Id = "restore-ok", Title = "verified restore", VerifyRestore = _ => true },
}, verifiedRestoreSettings);
Check(verifiedRestoreSettings.TweakBackup.Count == 0 && AppSettings.LoadFrom(verifiedRestoreTest.Path).TweakBackup.Count == 0,
    "Verified restoration clears and persists its recovery journal");
const string corruptSettingsJson = "{ definitely broken";
var corruptSettingsPath = settingsDirectory.Write("corrupt-settings.json", corruptSettingsJson);
AppSettings faultedSettings;
// Arquivo preso por outro programa: não dá para guardá-lo à parte, então nada grava por cima dele.
using (new FileStream(corruptSettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
    faultedSettings = AppSettings.LoadFrom(corruptSettingsPath);
Check(faultedSettings.LoadFailure is not null,
    "Malformed settings that cannot be set aside enter a fail-closed persistence state");
Reject(() => faultedSettings.Save(),
    "Faulted settings cannot overwrite the recovery source");
Check(File.ReadAllText(corruptSettingsPath) == corruptSettingsJson,
    "Corrupt settings remain byte-for-byte available for recovery");
var restoreVerifier = typeof(Tweak).GetProperty("VerifyRestore", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
Check(restoreVerifier != null && WindowsTweaks.All().All(tweak => restoreVerifier.GetValue(tweak) is not null),
    "Every RESET game tweak has an explicit rollback verifier");
var initial = new OptimizationLifecycle();
Check(!initial.HasGameAccess(now), "First launch locked");
var prepared = initial.Prepare(now, "boot-1", "snapshot-prepare-1");
Check(!initial.CanFinish("boot-2", now), "An unprepared lifecycle cannot finish after reboot");
Check(!(prepared with { PreparationSnapshotId = null }).CanFinish("boot-2", now),
    "A missing preparation snapshot blocks the second phase");
RejectArgument(() => initial.Prepare(now, "boot-1", " "),
    "Preparation rejects a blank snapshot id");
Check(!prepared.CanFinish("boot-1", now), "Reopening app is not reboot");
Check(!prepared.CanFinish(null, now), "Unknown boot blocks completion");
Reject(() => prepared.Complete(now, "boot-1", "report", true), "Same boot rejected");
Reject(() => prepared.Complete(now, "boot-2", "report", false), "Failed verification rejected");
var completed = prepared.Complete(now.AddMinutes(5), "boot-2", "report-1", true);
var completedAt = now.AddMinutes(5);
var preparationSnapshots = new OptimizationRunSnapshotStore(Path.Combine(settingsDirectory.Root, "preparation-snapshots"));
var preparationState = "before";
OptimizationLifecycle? savedPreparation = null;
var preparationResult = OptimizationPreparationService.Execute(initial, now, "boot-1", new[]
{
    new OptimizationTransactionStep("prepare.sample", "advanced::prepare-sample", () => preparationState,
        () => preparationState = "prepared", () => preparationState == "prepared",
        before => preparationState = before, before => preparationState == before),
}, preparationSnapshots, state => savedPreparation = state);
Check(preparationResult.Succeeded && preparationState == "prepared" &&
      preparationResult.Transaction.Snapshot?.Status == OptimizationSnapshotRunStatus.Completed &&
      preparationResult.Transaction.Snapshot.Actions.All(action => action.Status == OptimizationSnapshotActionStatus.Verified),
    "Preparation applies and verifies every action in a completed snapshot");
Check(savedPreparation?.PreparationSnapshotId == preparationResult.Transaction.Snapshot?.Id &&
      savedPreparation?.CanFinish("boot-2", now) == true,
    "Preparation gate persists only after linking its verified snapshot");
Check(OptimizationPreparationService.IsVerifiedPreparationSnapshot(
          preparationResult.Transaction.Snapshot, savedPreparation?.PreparationSnapshotId) &&
      !OptimizationPreparationService.IsVerifiedPreparationSnapshot(
          preparationResult.Transaction.Snapshot, "00000000000000000000000000000000"),
    "Second phase accepts only the exact completed preparation snapshot");
var pendingPreparationSnapshot = preparationResult.Transaction.Snapshot! with
{
    Actions = preparationResult.Transaction.Snapshot.Actions
        .Select(action => action with { Status = OptimizationSnapshotActionStatus.Pending }).ToArray(),
};
var rolledBackPreparationSnapshot = preparationResult.Transaction.Snapshot with
{
    Status = OptimizationSnapshotRunStatus.RollbackFailed,
};
Check(!OptimizationPreparationService.IsVerifiedPreparationSnapshot(null, savedPreparation?.PreparationSnapshotId) &&
      !OptimizationPreparationService.IsVerifiedPreparationSnapshot(pendingPreparationSnapshot, pendingPreparationSnapshot.Id) &&
      !OptimizationPreparationService.IsVerifiedPreparationSnapshot(rolledBackPreparationSnapshot, rolledBackPreparationSnapshot.Id),
    "Missing, pending, and rollback-failed snapshots cannot unlock the second phase");

var partialPreparationState = "before";
var failedPreparationPersistCalls = 0;
var failedPreparation = OptimizationPreparationService.Execute(initial, now, "boot-1", new[]
{
    new OptimizationTransactionStep("prepare.first", "advanced::prepare-first", () => partialPreparationState,
        () => partialPreparationState = "first", () => partialPreparationState == "first",
        before => partialPreparationState = before, before => partialPreparationState == before),
    new OptimizationTransactionStep("prepare.second", "advanced::prepare-second", () => partialPreparationState,
        () => partialPreparationState = "second", () => false,
        before => partialPreparationState = before, before => partialPreparationState == before),
}, preparationSnapshots, _ => failedPreparationPersistCalls++);
Check(!failedPreparation.Succeeded && failedPreparation.Transaction.RollbackCompleted &&
      partialPreparationState == "before" && failedPreparationPersistCalls == 0,
    "A partially failing preparation rolls back and does not persist the gate");

var lockedPreparationActionRan = false;
Reject(() => OptimizationPreparationService.Execute(completed, completedAt.AddDays(1), "boot-3", new[]
{
    new OptimizationTransactionStep("prepare.locked", () => lockedPreparationActionRan = true,
        () => true, () => { }),
}, preparationSnapshots, _ => { }), "Preparation service enforces the seven-day cycle lock");
Check(!lockedPreparationActionRan, "Seven-day preparation lock rejects before system actions");

var compensationState = "before";
var compensationFailure = OptimizationPreparationService.Execute(initial, now, "boot-1", new[]
{
    new OptimizationTransactionStep("prepare.compensate", "advanced::prepare-compensate", () => compensationState,
        () => compensationState = "prepared", () => compensationState == "prepared",
        before => compensationState = before, before => compensationState == before),
}, preparationSnapshots, _ => throw new IOException("simulated gate persistence failure"));
Check(!compensationFailure.Succeeded && compensationFailure.Transaction.Succeeded &&
      compensationFailure.Compensation?.Succeeded == true && compensationState == "before",
    "Gate persistence failure compensates the preparation to its exact captured state");

var uncompensatedState = "before";
var preparationRollbackFailure = OptimizationPreparationService.Execute(initial, now, "boot-1", new[]
{
    new OptimizationTransactionStep("prepare.rollback-failure", "advanced::prepare-rollback-failure", () => uncompensatedState,
        () => uncompensatedState = "prepared", () => uncompensatedState == "prepared",
        _ => throw new IOException("simulated restore failure"), _ => uncompensatedState == "before"),
}, preparationSnapshots, _ => throw new IOException("simulated gate persistence failure"));
Check(!preparationRollbackFailure.Succeeded && preparationRollbackFailure.Compensation?.Succeeded == false &&
      !string.IsNullOrWhiteSpace(preparationRollbackFailure.Failure) && uncompensatedState == "prepared",
    "Compensation failure is surfaced without claiming the original state was restored");

Check(completed.HasGameAccess(completedAt), "Verified completion unlocks");
Check(completed.HasGameAccess(completedAt.AddDays(10).AddTicks(-1)), "Access before expiry");
Check(!completed.HasGameAccess(completedAt.AddDays(10)), "Exact ten-day expiry");
Check(!completed.HasGameAccess(now), "Future completion rejected");
Check(!(completed with { VerificationReportId = null }).HasGameAccess(completedAt), "Missing evidence rejected");
Reject(() => completed.Prepare(completedAt.AddDays(5), "boot-3", "snapshot-prepare-2"),
    "New optimization is blocked during the six-day validity window");
var renewed = completed.Prepare(completedAt.AddDays(10), "boot-3", "snapshot-prepare-2");
Check(!renewed.HasGameAccess(completedAt.AddDays(10)) && renewed.PreparedAtUtc == completedAt.AddDays(10),
    "New optimization is allowed at exact six-day expiry");
var restored = JsonSerializer.Deserialize<OptimizationLifecycle>(JsonSerializer.Serialize(completed))!;
Check(restored.HasGameAccess(completedAt), "JSON roundtrip retains access evidence");
Check(completed.CompletionBootId == "boot-2", "Completion records its boot");
Check(completed.AwaitsSecondRestart("boot-2", completedAt), "Same boot after completion awaits second restart");
Check(!completed.CanActivateGameMode("boot-2", completedAt), "Game Mode locked until second restart");
foreach (var tone in new[] { AudioTest.Tone.Left, AudioTest.Tone.Right })
{
    var pcm = AudioTest.Make(tone);
    int active = tone == AudioTest.Tone.Left ? 0 : 1;
    Check(pcm.Length % 2 == 0 && pcm.Where((_, i) => i % 2 == active).Any(x => x != 0) &&
        pcm.Where((_, i) => i % 2 != active).All(x => x == 0), $"Stereo {tone} leaves every opposite sample silent");
}
Check(FirmwareMatch.CompareDell("Dell Inc.", "1.45.0", "Dell, Inc. Firmware Driver Update (0.1.44.0)") is < 0 &&
      FirmwareMatch.CompareDell("Dell Inc.", "1.45.0", "Dell, Inc. Firmware Driver Update (0.1.46.0)") is > 0 &&
      FirmwareMatch.CompareDell("Other", "1.45.0", "Other (0.1.46.0)") == null, "Do not treat an older Dell package as a BIOS update");
var firmwareId = @"UEFI\RES_{11111111-1111-1111-1111-111111111111}";
Check(FirmwareMatch.SystemIds([@"UEFI\CC_00010001"], [firmwareId, "other"]).Single() == firmwareId &&
    !FirmwareMatch.SystemIds([@"UEFI\CC_00010002"], [firmwareId]).Any(), "BIOS excludes device firmware");
var intelExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Intel", "Intel Graphics Software", "IntelGraphicsSoftware.exe");
Check(StartupAdvisor.IsIntelPanel(intelExe) && !StartupAdvisor.IsIntelPanel(intelExe.Replace(".exe", ".Service.exe")) &&
      !StartupAdvisor.IsIntelPanel(@"C:\Temp\IntelGraphicsSoftware.exe"), "Intel startup toggle matches the panel only");
var afterOptimization = completed with { UnifiedRun = true, OpenAfterRestart = true };
Check(!afterOptimization.ShouldOpenGamePage(completed.CompletionBootId, completedAt) &&
      !afterOptimization.ShouldOpenGamePage(null, completedAt) &&
      afterOptimization.ShouldOpenGamePage("boot-3", completedAt) &&
      !(afterOptimization with { OpenAfterRestart = false }).ShouldOpenGamePage("boot-3", completedAt),
      "Open the game page once, only after a confirmed restart");
Check(!completed.AwaitsSecondRestart("boot-3", completedAt) && completed.CanActivateGameMode("boot-3", completedAt),
    "Second restart unlocks Game Mode");
Check(!completed.CanActivateGameMode(null, completedAt) && !completed.AwaitsSecondRestart(null, completedAt),
    "Unknown boot neither unlocks nor claims a pending restart");
var usedGameMode = completed.UseGameMode("boot-3", completedAt);
Check(usedGameMode.GameModeUsedBootId == "boot-3" && !usedGameMode.CanActivateGameMode("boot-3", completedAt),
    "Game Mode activates once per boot");
Check(usedGameMode.CanActivateGameMode("boot-4", completedAt), "Next boot allows Game Mode again");
Reject(() => usedGameMode.UseGameMode("boot-3", completedAt), "Second activation in the same boot rejected");
Reject(() => completed.UseGameMode("boot-2", completedAt), "Activation before second restart rejected");
Check(!completed.CanActivateGameMode("boot-3", completedAt.AddDays(11)), "Expired access cannot activate Game Mode");
Check(!completed.CanActivateGameMode("boot-3", completedAt.AddMinutes(-1)), "Clock before completion cannot activate Game Mode");
var legacyCompleted = completed with { CompletionBootId = null };
Check(!legacyCompleted.AwaitsSecondRestart("boot-2", completedAt) && legacyCompleted.CanActivateGameMode("boot-2", completedAt),
    "Completion saved by an older version keeps Game Mode access");
var usedRoundtrip = JsonSerializer.Deserialize<OptimizationLifecycle>(JsonSerializer.Serialize(usedGameMode))!;
Check(usedRoundtrip.GameModeUsedBootId == "boot-3" && usedRoundtrip.CompletionBootId == "boot-2",
    "JSON roundtrip retains boot evidence");
var setupPage = OptimizationPageState.From(initial, now);
Check(setupPage.NavigationLabel == "Otimizar" && !setupPage.ShowGameMode,
    "Initial state keeps optimization in the shared page");
var persistenceLockedPage = OptimizationPageState.From(initial, now, canFinish: true, workflowPersistenceAvailable: false);
Check(!persistenceLockedPage.CanPrepare && !persistenceLockedPage.CanFinish,
    "Unreadable workflow persistence fails closed for both real actions");
var persistenceLockedTestPage = OptimizationPageState.From(initial, now, testModeEnabled: true,
    testModeCompleted: false, workflowPersistenceAvailable: false);
Check(persistenceLockedTestPage.CanPrepare,
    "Isolated test mode remains available when real workflow persistence is faulted");
var gamePage = OptimizationPageState.From(completed, completedAt, currentBootId: "boot-3");
Check(gamePage.NavigationLabel == "Modo de Jogo" && gamePage.ShowGameMode,
    "Valid completion transforms the shared optimization page");
var stagePrepare = OptimizationPageState.From(initial, now, currentBootId: "boot-1");
Check(stagePrepare.Stage == OptimizationStage.Prepare && stagePrepare.Buttons == new StageButtons(StageButtonState.Available, StageButtonState.Locked, StageButtonState.Locked) && !stagePrepare.CanFinish,
    "First stage offers only Prepare; Optimize and Game Mode are visible but locked");
Check(OptimizationPageState.From(prepared, now, currentBootId: "boot-1").Buttons.Finish == StageButtonState.WaitingRestart,
    "Optimize stays locked, waiting for the restart, once Prepare has run");
var stageWait1 = OptimizationPageState.From(prepared, now, currentBootId: "boot-1");
Check(stageWait1.Stage == OptimizationStage.AwaitingFirstRestart && stageWait1.RestartPending && !stageWait1.CanPrepare,
    "Prepared in the same boot waits for the first restart");
var stageFinish = OptimizationPageState.From(prepared, now, canFinish: true, currentBootId: "boot-2");
Check(stageFinish.Stage == OptimizationStage.Finish && stageFinish.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Available, StageButtonState.Locked) && stageFinish.CanFinish,
    "After the first restart Prepare is done and locked, only Optimize is available");
var stageWait2 = OptimizationPageState.From(completed, completedAt, currentBootId: "boot-2");
Check(stageWait2.Stage == OptimizationStage.AwaitingSecondRestart && stageWait2.RestartPending
    && stageWait2.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.WaitingRestart) && !stageWait2.ShowGameMode,
    "Completed in the same boot waits for the second restart with every button locked");
var stageGame = OptimizationPageState.From(completed, completedAt, currentBootId: "boot-3");
Check(stageGame.Stage == OptimizationStage.GameMode && stageGame.ShowGameMode && stageGame.CanActivateGameMode
    && stageGame.NavigationLabel == "Modo de Jogo" && stageGame.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.Available),
    "After the second restart both phases are done and locked, only Game Mode is available");
var stageGameUsed = OptimizationPageState.From(usedGameMode, completedAt, currentBootId: "boot-3");
Check(stageGameUsed.Stage == OptimizationStage.GameMode && !stageGameUsed.CanActivateGameMode,
    "Used Game Mode stays visible but locked until restart");
var stageUnknownBoot = OptimizationPageState.From(prepared, now, canFinish: false, currentBootId: null);
Check(stageUnknownBoot.Stage == OptimizationStage.RestartUnconfirmed && !stageUnknownBoot.CanFinish
    && stageUnknownBoot.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.WaitingRestart, StageButtonState.Locked),
    "Unreadable boot id unlocks nothing");
var stageUnknownBootCompleted = OptimizationPageState.From(completed, completedAt, currentBootId: null);
Check(stageUnknownBootCompleted.Stage == OptimizationStage.RestartUnconfirmed && !stageUnknownBootCompleted.ShowGameMode,
    "Unreadable boot id keeps Game Mode hidden");
var stageExpiredWhileWaiting = OptimizationPageState.From(completed, completedAt.AddDays(11), currentBootId: "boot-2");
Check(stageExpiredWhileWaiting.Stage == OptimizationStage.Prepare && stageExpiredWhileWaiting.CanPrepare,
    "Expiry during the second wait returns to Prepare");
var stageClockBack = OptimizationPageState.From(prepared, now.AddHours(-1), currentBootId: "boot-2");
Check(stageClockBack.Stage == OptimizationStage.Prepare && stageClockBack.Buttons.Prepare == StageButtonState.Available && stageClockBack.CanPrepare,
    "A preparation dated in the future offers Prepare again instead of a dead end");
var stageFinishNoPersistence = OptimizationPageState.From(prepared, now, canFinish: true, workflowPersistenceAvailable: false, currentBootId: "boot-2");
Check(stageFinishNoPersistence.Stage == OptimizationStage.Finish && !stageFinishNoPersistence.CanFinish && !stageFinishNoPersistence.CanPrepare,
    "Unreadable persistence keeps Optimize locked and Prepare unavailable in the second stage");
var stageGameBusy = OptimizationPageState.From(completed, completedAt, workflowActionInProgress: true, currentBootId: "boot-3");
Check(stageGameBusy.Stage == OptimizationStage.GameMode && !stageGameBusy.CanActivateGameMode,
    "Game Mode cannot start while another operation runs");
var stageLegacy = OptimizationPageState.From(legacyCompleted, completedAt, currentBootId: "boot-2");
Check(stageLegacy.Stage == OptimizationStage.GameMode && stageLegacy.CanActivateGameMode,
    "Completion saved by an older version opens Game Mode on the page");
var stageTestDone = OptimizationPageState.From(initial, now, testModeEnabled: true, testModeCompleted: true);
Check(stageTestDone.Stage == OptimizationStage.GameMode && stageTestDone.CanActivateGameMode,
    "Test mode reaches Game Mode without a boot id");
var stageTestFinish = OptimizationPageState.From(initial, now, testModeEnabled: true, canFinish: true);
Check(stageTestFinish.Stage == OptimizationStage.Finish && stageTestFinish.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Available, StageButtonState.Locked)
    && stageTestFinish.CanFinish && !stageTestFinish.CanPrepare,
    "Test mode offers only Optimize once preparation was simulated");
// ---- Os três botões sempre visíveis: um disponível por vez (META do dono, 22 Nov 2026) ----
Check(stagePrepare.Buttons.AvailableAction == StageAction.Prepare && stagePrepare.Buttons.AvailableCount == 1,
    "Buttons: at the start only 1 is available");
Check(stageWait1.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.WaitingRestart, StageButtonState.Locked) && stageWait1.Buttons.AvailableCount == 0
    && stageWait1.Buttons.WaitsForRestart,
    "Buttons: after 1, before the restart, nothing is available");
Check(stageFinish.Buttons.AvailableAction == StageAction.Finish && stageFinish.Buttons.AvailableCount == 1,
    "Buttons: after 1 and the restart only 2 is available");
Check(stageWait2.Buttons.AvailableCount == 0 && stageWait2.Buttons.WaitsForRestart,
    "Buttons: after 2, before the restart, nothing is available");
Check(stageGame.Buttons.AvailableAction == StageAction.GameMode && stageGame.Buttons.AvailableCount == 1,
    "Buttons: after 2 and the restart only Game Mode is available");
Check(stageGameUsed.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.WaitingRestart) && stageGameUsed.Buttons.AvailableCount == 0,
    "Buttons: Game Mode used in this boot is locked until the next restart");
Check(OptimizationPageState.From(usedGameMode, completedAt, currentBootId: "boot-4").Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.Available),
    "Buttons: the next boot offers Game Mode again");
var stageReopened = OptimizationPageState.From(usedGameMode, completedAt.AddDays(10), currentBootId: "boot-9");
Check(stageReopened.Buttons == new StageButtons(StageButtonState.Available, StageButtonState.Locked, StageButtonState.Locked) && stageReopened.CanPrepare,
    "Buttons: six days after completion the cycle reopens at 1");
Check(OptimizationPageState.From(completed, completedAt.AddDays(10).AddTicks(-1), currentBootId: "boot-9").Buttons.Prepare == StageButtonState.Done,
    "Buttons: one tick before six days 1 is still locked");
var runningPrepare = OptimizationPageState.From(initial, now, workflowActionInProgress: true, currentBootId: "boot-1");
Check(runningPrepare.Buttons.AvailableCount == 0
    && runningPrepare.ButtonsWhile(StageAction.Prepare) == new StageButtons(StageButtonState.Running, StageButtonState.Locked, StageButtonState.Locked),
    "Buttons: while 1 runs it shows Running and nothing is available");
var runningFinish = OptimizationPageState.From(prepared, now, canFinish: true, workflowActionInProgress: true, currentBootId: "boot-2");
Check(runningFinish.ButtonsWhile(StageAction.Finish) == new StageButtons(StageButtonState.Done, StageButtonState.Running, StageButtonState.Locked),
    "Buttons: while 2 runs it shows Running and nothing is available");
Check(stageGameBusy.Buttons.GameMode == StageButtonState.Locked
    && stageGameBusy.ButtonsWhile(StageAction.GameMode) == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.Running),
    "Buttons: while Game Mode runs it shows Running and nothing is available");
Check(stageFinish.ButtonsWhile(StageAction.None) == stageFinish.Buttons
    && stageFinish.ButtonsWhile(StageAction.Finish).AvailableCount == 0
    && stageFinish.ButtonsWhile(StageAction.Finish).RunningAction == StageAction.Finish,
    "Buttons: a running action never leaves another button available");
Check(stageUnknownBootCompleted.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.WaitingRestart),
    "Buttons: unreadable boot after completion keeps Game Mode locked");
Check(persistenceLockedPage.Buttons == new StageButtons(StageButtonState.Locked, StageButtonState.Locked, StageButtonState.Locked)
    && stageFinishNoPersistence.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Locked, StageButtonState.Locked),
    "Buttons: unreadable persistence leaves every button locked");
Check(new[] { stagePrepare, stageWait1, stageFinish, stageWait2, stageGame, stageGameUsed, stageUnknownBoot,
        stageUnknownBootCompleted, stageExpiredWhileWaiting, stageClockBack, stageLegacy, stageTestDone, stageTestFinish, stageReopened }
    .All(page => page.Buttons.AvailableCount <= 1
        && (page.Buttons.Prepare == StageButtonState.Available) == page.CanPrepare
        && (page.Buttons.Finish == StageButtonState.Available) == page.CanFinish
        && (page.Buttons.GameMode == StageButtonState.Available) == page.CanActivateGameMode),
    "Buttons: never more than one available, and Available always matches the permission flags");
Check(stageTestDone.Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.Available)
    && stageTestDone.WithGameModeUsed().Buttons == new StageButtons(StageButtonState.Done, StageButtonState.Done, StageButtonState.WaitingRestart)
    && !stageTestDone.WithGameModeUsed().CanActivateGameMode
    && stagePrepare.WithGameModeUsed() == stagePrepare,
    "Buttons: simulated Game Mode locks until restart after one use");
var gameTestSession = new OptimizationTestSession().Enable().Prepare().Complete();
Reject(() => new OptimizationTestSession().Enable().Prepare().UseGameMode(), "Simulated Game Mode needs the simulated completion");
Check(gameTestSession.CanUseGameMode && gameTestSession.UseGameMode().IsGameModeUsed && !gameTestSession.UseGameMode().CanUseGameMode,
    "Simulated Game Mode runs once per session");
Reject(() => gameTestSession.UseGameMode().UseGameMode(), "Simulated Game Mode cannot run twice");
Check(OptimizationPageState.AnyOperationInProgress(dnsActionInProgress: true) &&
      OptimizationPageState.AnyOperationInProgress(cleanupActionInProgress: true) &&
      !OptimizationPageState.AnyOperationInProgress(),
    "DNS and cleanup operations participate in the shared Windows-operation gate");
var lockedCyclePage = OptimizationPageState.From(completed, completedAt.AddDays(1));
Check(typeof(OptimizationPageState).GetProperty("CanPrepare")?.GetValue(lockedCyclePage) is false,
    "Completed optimization disables the real prepare action during the seven-day lock");
var restartPrompt = new RestartPrompt();
Check(restartPrompt.ShouldShow(now, restartPending: true, gameRunning: false, testMode: false), "Pending restart shows the prompt");
Check(!restartPrompt.ShouldShow(now, restartPending: false, gameRunning: false, testMode: false), "No pending restart, no prompt");
Check(!restartPrompt.ShouldShow(now, restartPending: true, gameRunning: true, testMode: false), "Prompt never covers a running game");
Check(!restartPrompt.ShouldShow(now, restartPending: true, gameRunning: false, testMode: true), "Test mode never asks for a restart");
var postponedPrompt = restartPrompt.Apply(RestartChoice.Postpone, now);
Check(postponedPrompt.NextShowAtUtc == now.AddMinutes(10), "Postpone waits exactly ten minutes");
Check(!postponedPrompt.ShouldShow(now.AddMinutes(10).AddTicks(-1), true, false, false), "Postponed prompt stays hidden before ten minutes");
Check(postponedPrompt.ShouldShow(now.AddMinutes(10), true, false, false), "Postponed prompt returns at ten minutes");
Check(!postponedPrompt.ShouldShow(now.AddMinutes(10), true, true, false) && postponedPrompt.ShouldShow(now.AddMinutes(25), true, false, false),
    "Postponed prompt waits for the game to close");
var dismissedPrompt = restartPrompt.Apply(RestartChoice.Later, now);
Check(!dismissedPrompt.ShouldShow(now.AddHours(3), true, false, false), "Later silences the prompt for this run");
Check(dismissedPrompt.Apply(RestartChoice.Postpone, now).ShouldShow(now.AddMinutes(10), true, false, false), "Postpone re-arms a dismissed prompt");
Check(restartPrompt.Apply(RestartChoice.RestartNow, now) == restartPrompt, "Restart now leaves the prompt state untouched");
Check(RestartPrompt.FormatCountdown(60) == "1:00" && RestartPrompt.FormatCountdown(59) == "0:59"
      && RestartPrompt.FormatCountdown(5) == "0:05" && RestartPrompt.FormatCountdown(0) == "0:00"
      && RestartPrompt.FormatCountdown(-3) == "0:00", "Countdown shows m:ss and never goes negative");
Check(RestartPrompt.AutoRestartDelay > TimeSpan.Zero && RestartPrompt.AutoRestartDelay < RestartPrompt.PostponeDelay,
      "Auto-restart countdown is positive and shorter than the ten-minute postpone");
var pageStateFactory = typeof(OptimizationPageState).GetMethod(nameof(OptimizationPageState.From));
var preparationInProgressParameter = pageStateFactory?.GetParameters()
    .SingleOrDefault(parameter => parameter.Name == "preparationInProgress");
var preparingPage = preparationInProgressParameter is null
    ? null
    : pageStateFactory!.Invoke(null, new object?[] { initial, now, false, false, true, false, false, true, null }) as OptimizationPageState;
Check(preparingPage?.CanPrepare is false,
    "An in-flight preparation disables the real prepare action against duplicate clicks");
var operationParameters = pageStateFactory?.GetParameters() ?? Array.Empty<System.Reflection.ParameterInfo>();
var operationArguments = operationParameters.Select(parameter => parameter.Name switch
{
    "lifecycle" => (object?)prepared,
    "now" => now,
    "canFinish" => true,
    "workflowActionInProgress" => true,
    _ => parameter.DefaultValue
}).ToArray();
var applyingPage = pageStateFactory?.Invoke(null, operationArguments) as OptimizationPageState;
Check(operationParameters.Any(parameter => parameter.Name == "workflowActionInProgress") &&
      operationParameters.Any(parameter => parameter.Name == "canFinish") &&
      applyingPage?.GetType().GetProperty("CanFinish")?.GetValue(applyingPage) is false,
    "An in-flight apply disables the finish action against duplicate transactions");
var expiredCyclePage = OptimizationPageState.From(completed, completedAt.AddDays(11));
Check(typeof(OptimizationPageState).GetProperty("CanPrepare")?.GetValue(expiredCyclePage) is true,
    "Real prepare action is re-enabled at the exact seven-day expiry");
var expiredPage = OptimizationPageState.From(completed, completedAt.AddDays(11));
Check(expiredPage.NavigationLabel == "Otimizar" && !expiredPage.ShowGameMode,
    "Expired completion returns the shared page to optimization");
var testSession = new OptimizationTestSession();
Reject(() => testSession.Prepare(), "Disabled test session rejects preparation");
testSession = testSession.Enable();
Check(testSession.IsEnabled && !testSession.CanFinish && !testSession.IsCompleted,
    "Enabling test mode starts an isolated empty session");
Check(!testSession.AllowsSystemMutation && new OptimizationTestSession().AllowsSystemMutation,
    "Test preview blocks system-mutating game launcher actions");
Check(testSession.AllowsPageInteraction(isOptimizationPage: true) &&
      !testSession.AllowsPageInteraction(isOptimizationPage: false) &&
      new OptimizationTestSession().AllowsPageInteraction(isOptimizationPage: false),
    "Test preview keeps its workflow interactive while isolating all other RESET pages");
Check(!testSession.CanToggleMode(workflowActionInProgress: true) &&
      testSession.CanToggleMode(workflowActionInProgress: false),
    "Test mode cannot be toggled during a real or simulated workflow operation");
testSession = testSession.Prepare();
Check(testSession.CanFinish && !testSession.IsCompleted,
    "Test preparation unlocks completion without a reboot");
testSession = testSession.Complete();
Check(testSession.IsCompleted && !testSession.CanFinish,
    "Test completion unlocks the simulated game mode");
var simulatedSetupPage = OptimizationPageState.From(completed, completedAt, testModeEnabled: true, testModeCompleted: false);
Check(simulatedSetupPage.NavigationLabel == "Otimizar" && !simulatedSetupPage.ShowGameMode,
    "Enabled test mode starts at setup even when real access is valid");
var simulatedPage = OptimizationPageState.From(initial, now, testModeEnabled: true, testModeCompleted: testSession.IsCompleted);
Check(simulatedPage.NavigationLabel == "Modo de Jogo" && simulatedPage.ShowGameMode,
    "Completed test session previews game mode without real optimization");
testSession = testSession.Disable();
Check(!testSession.IsEnabled && !testSession.IsPrepared && !testSession.IsCompleted,
    "Disabling test mode discards all simulated progress");
Check(OptimizationTestSession.IsRequested(new[] { "--test-mode" }),
    "Test mode launch argument is recognized");
Check(OptimizationTestSession.IsRequested(new[] { "--TEST-MODE" }),
    "Test mode launch argument is case insensitive");
Check(!OptimizationTestSession.IsRequested(Array.Empty<string>()),
    "Normal launch does not enable test mode");
var gamePreferenceStore = new FakeGamePreferenceStore();
var gamePreferenceJournal = new Dictionary<string, GamePreferenceBackup>(StringComparer.OrdinalIgnoreCase);
var journalPersistedBeforeMutation = false;
var gamePreferenceService = new GamePreferenceRestoreService(gamePreferenceStore, gamePreferenceJournal, () =>
{
});
const string valorantExe = "C:\\Games\\Valorant\\VALORANT.exe";
gamePreferenceStore.Write(GamePreferenceRestoreService.GpuPreferenceKey, valorantExe,
    new GamePreferenceRegistryValue(true, "GpuPreference=1;", 1));
gamePreferenceStore.Write(GamePreferenceRestoreService.CompatibilityFlagsKey, valorantExe,
    new GamePreferenceRegistryValue(true, "~ RUNASINVOKER", 1));
gamePreferenceService.ApplyTemporarily(valorantExe, () =>
{
    journalPersistedBeforeMutation = gamePreferenceJournal.ContainsKey(valorantExe);
    gamePreferenceStore.Write(GamePreferenceRestoreService.GpuPreferenceKey, valorantExe,
        new GamePreferenceRegistryValue(true, "GpuPreference=2;", 1));
    gamePreferenceStore.Write(GamePreferenceRestoreService.CompatibilityFlagsKey, valorantExe,
        new GamePreferenceRegistryValue(true, "~ RUNASINVOKER DISABLEDXMAXIMIZEDWINDOWEDMODE", 1));
});
Check(journalPersistedBeforeMutation && gamePreferenceJournal.ContainsKey(valorantExe),
    "Temporary game preference backup is persisted before registry mutation");
Check(gamePreferenceService.RestoreAll().Count == 0 &&
      gamePreferenceStore.Read(GamePreferenceRestoreService.GpuPreferenceKey, valorantExe).Value == "GpuPreference=1;" &&
      gamePreferenceStore.Read(GamePreferenceRestoreService.CompatibilityFlagsKey, valorantExe).Value == "~ RUNASINVOKER" &&
      !gamePreferenceJournal.ContainsKey(valorantExe),
    "Launcher session restores exact existing per-game registry values");

const string absentExe = "C:\\Games\\Example\\Example.exe";
gamePreferenceService.ApplyTemporarily(absentExe, () => gamePreferenceStore.Write(
    GamePreferenceRestoreService.GpuPreferenceKey, absentExe, new GamePreferenceRegistryValue(true, "GpuPreference=2;", 1)));
Check(gamePreferenceService.RestoreAll().Count == 0 &&
      !gamePreferenceStore.Read(GamePreferenceRestoreService.GpuPreferenceKey, absentExe).Exists &&
      !gamePreferenceStore.Read(GamePreferenceRestoreService.CompatibilityFlagsKey, absentExe).Exists,
    "Restoration removes per-game registry values that were originally absent");

gamePreferenceService.ApplyTemporarily(valorantExe, () => gamePreferenceStore.Write(
    GamePreferenceRestoreService.GpuPreferenceKey, valorantExe, new GamePreferenceRegistryValue(true, "GpuPreference=2;", 1)));
var persistedJournal = JsonSerializer.Deserialize<Dictionary<string, GamePreferenceBackup>>(JsonSerializer.Serialize(gamePreferenceJournal))!;
gamePreferenceJournal.Clear();
var restartedService = new GamePreferenceRestoreService(gamePreferenceStore, persistedJournal, () => { });
Check(restartedService.RestoreAll().Count == 0 &&
      gamePreferenceStore.Read(GamePreferenceRestoreService.GpuPreferenceKey, valorantExe).Value == "GpuPreference=1;" &&
      !persistedJournal.ContainsKey(valorantExe),
    "App restart recovers a serialized game preference journal");

try
{
    gamePreferenceService.ApplyTemporarily(valorantExe, () =>
    {
        gamePreferenceStore.Write(GamePreferenceRestoreService.GpuPreferenceKey, valorantExe,
            new GamePreferenceRegistryValue(true, "GpuPreference=2;", 1));
        throw new InvalidOperationException("simulated second write failure");
    });
}
catch (InvalidOperationException) { }
Check(gamePreferenceStore.Read(GamePreferenceRestoreService.GpuPreferenceKey, valorantExe).Value == "GpuPreference=1;" &&
      !gamePreferenceJournal.ContainsKey(valorantExe),
    "Partial launcher preference failure rolls the changed value back");
var mutexNameFactory = typeof(OptimizationTestSession).GetMethod("GetInstanceMutexName");
Check(mutexNameFactory != null &&
      Equals(mutexNameFactory.Invoke(null, new object[] { false }), @"Local\NexPerformance.ResetBase.SingleInstance") &&
      Equals(mutexNameFactory.Invoke(null, new object[] { true }), @"Local\NexPerformance.ResetBase.TestPreview.SingleInstance"),
    "Test preview has an isolated single-instance mutex without changing production launch");
Check(OptimizationPageState.GameModeTweakOrder.SequenceEqual(new[]
{
    "power", "gamemode", "gamedvr", "hags", "windowed", "mouse", "nex-transparency", "nex-animations", "nex-shadows", "nex-startup-delay"
}), "Game mode exposes the optional power profile before its reviewed toggle set");
Check(NexOptimizationCatalog.Actions.Select(action => action.Id).Distinct(StringComparer.Ordinal).Count() == NexOptimizationCatalog.Actions.Count,
    "NEXT migration catalog keeps unique action ids");
Check(NexOptimizationCatalog.Actions.Where(action => action.Disposition == NexMigrationDisposition.Default)
        .All(action => action.Reversible && action.Risk != NexActionRisk.High),
    "Default NEXT migration actions are reversible and never high risk");
var reviewedEngineModules = new[]
{
    "advanced", "advisor", "advisor_ai_engine", "anti_cheat", "benchmark", "clean", "diagnostic",
    "gamer", "gamer_dependencies", "licensing", "optimizer", "performance", "profiles", "restore", "safe_mode", "startup", "system"
};
Check(reviewedEngineModules.All(module => NexOptimizationCatalog.Actions.Any(action =>
        action.SourceId.StartsWith(module + "::", StringComparison.Ordinal))),
    "Migration catalog accounts for every NEXT engine module reviewed for reuse or exclusion");
Check(NexOptimizationCatalog.Actions.Count(action => action.SourceId == "safe_mode::force_dry_run" &&
        action.Disposition == NexMigrationDisposition.ReusedFromReset) == 1,
    "NEXT global dry-run guard is explicitly mapped to RESET test-mode guards for migrated NEX actions");
var nextAdvancedActionIds = new[]
{
    "enable-game-mode", "disable-game-mode", "disable-game-dvr", "disable-xbox-game-bar-deep", "enable-game-dvr",
    "disable-startup-delay", "disable-advertising-id", "disable-tailored-experiences", "disable-consumer-features",
    "disable-activity-history", "disable-location-tracking", "disable-storage-sense-auto-cleanup", "disable-background-apps",
    "disable-notification-toasts", "disable-recall-user", "disable-hibernation", "set-boot-timeout-fast", "flush-dns-cache",
    "dism-analyze-component-store", "dism-start-component-cleanup", "dism-check-netfx3", "dism-check-directplay",
    "dism-enable-directplay", "winsock-reset", "reset-ip-stack", "set-network-autotuning-normal", "disable-network-ecn",
    "enable-network-rss", "set-diagtrack-service-manual", "set-mapsbroker-service-manual", "set-wersvc-service-manual",
    "set-wmpnetworksvc-service-manual", "set-fax-service-manual", "set-retaildemo-service-manual", "set-phonesvc-service-manual",
    "set-walletservice-manual", "set-xbl-auth-manager-manual", "set-xbl-game-save-manual", "set-xbox-net-api-svc-manual",
    "allow-hermes-defender-exclusion", "set-dns-cloudflare", "set-dns-google", "set-dns-opendns", "set-dns-quad9",
    "set-dns-adguard", "list-power-plans", "set-high-performance-power-plan", "set-display-timeout-never",
    "set-windows-dark-mode", "set-balanced-power-plan", "set-power-saver-power-plan", "duplicate-ultimate-performance-power-plan",
    "disable-usb-selective-suspend", "disable-pcie-link-state-power-management", "set-mmcss-gamer-pack",
    "set-fate-trigger-cpu-priority-high", "check-gamer-dependencies", "set-visual-effects-gamer-minimal",
    "disable-transparency", "disable-window-animations", "disable-visual-shadows", "set-visual-effects-custom",
    "open-performance-options"
};
var nextPerformanceActionIds = new[]
{
    "disable-transparency", "disable-window-animations", "disable-visual-shadows", "set-balanced-power-plan",
    "set-power-saver-power-plan", "set-high-performance-power-plan"
};
Check(nextAdvancedActionIds.All(id => NexOptimizationCatalog.Actions.Count(action => action.SourceId == "advanced::" + id) == 1),
    "Migration catalog classifies every allowed NEXT advanced action exactly once");
Check(nextPerformanceActionIds.All(id => NexOptimizationCatalog.Actions.Count(action => action.SourceId == "performance::" + id) == 1),
    "Migration catalog classifies every controlled NEXT performance action exactly once");
var performanceRiskExpectations = new Dictionary<string, NexActionRisk>(StringComparer.Ordinal)
{
    ["performance::disable-transparency"] = NexActionRisk.Low,
    ["performance::disable-window-animations"] = NexActionRisk.Low,
    ["performance::disable-visual-shadows"] = NexActionRisk.Low,
    ["performance::set-balanced-power-plan"] = NexActionRisk.Low,
    ["performance::set-power-saver-power-plan"] = NexActionRisk.Low,
    ["performance::set-high-performance-power-plan"] = NexActionRisk.Medium
};
Check(performanceRiskExpectations.All(expected => NexOptimizationCatalog.Actions.Single(action => action.SourceId == expected.Key).Risk == expected.Value),
    "Performance action risks match the reviewed NEXT classifications");
Check(new[] { "hags", "windowed-optimizations", "disable-mouse-acceleration" }
        .All(id => NexOptimizationCatalog.Actions.Any(action => action.SourceId == "reset::" + id &&
            action.Disposition.ToString() == "ReusedFromReset")) &&
      !NexOptimizationCatalog.Actions.Any(action => action.SourceId is "advanced::hags" or
          "advanced::windowed-optimizations" or "advanced::disable-mouse-acceleration"),
    "RESET-native optional controls are not assigned nonexistent NEXT source IDs");
var flushDnsAction = NexOptimizationCatalog.Actions.Single(action => action.SourceId == "advanced::flush-dns-cache");
Check(flushDnsAction.Disposition == NexMigrationDisposition.ManualOnly && flushDnsAction.Risk == NexActionRisk.Low &&
      !flushDnsAction.Reversible && flushDnsAction.RequiresAdmin,
    "NEXT DNS cache flush is low-risk, admin-only, manual, and not falsely marked reversible");
var dnsCacheBackend = new FakeDnsCacheBackend();
var dnsCacheEngine = new NexDnsCacheEngine(dnsCacheBackend);
var blockedDnsCache = dnsCacheEngine.Execute(confirmed: true, dryRun: false, testModeEnabled: true);
var unconfirmedDnsCache = dnsCacheEngine.Execute(confirmed: false, dryRun: false);
var dryRunDnsCache = dnsCacheEngine.Execute(confirmed: true, dryRun: true);
Check(blockedDnsCache.Status == NexDnsCacheRunStatus.TestModeBlocked &&
      unconfirmedDnsCache.Status == NexDnsCacheRunStatus.ConfirmationRequired &&
      dryRunDnsCache.Status == NexDnsCacheRunStatus.DryRun && dnsCacheBackend.FlushCalls == 0,
    "DNS cache flush is blocked in test mode, requires confirmation, and honors dry-run");
var flushedDnsCache = dnsCacheEngine.Execute(confirmed: true, dryRun: false);
Check(flushedDnsCache.Status == NexDnsCacheRunStatus.Flushed && dnsCacheBackend.FlushCalls == 1 &&
      flushedDnsCache.Message.Contains("reconstruirá", StringComparison.OrdinalIgnoreCase),
    "Confirmed DNS cache flush reports success and explains automatic cache rebuild");
ProcessStartInfo? dnsCacheStartInfo = null;
var windowsCacheBackend = new WindowsNexDnsCacheBackend(startInfo =>
{
    dnsCacheStartInfo = startInfo;
    return 0;
});
Check(windowsCacheBackend.Flush() &&
      Path.GetFileName(dnsCacheStartInfo!.FileName) == "ipconfig.exe" &&
      Path.GetDirectoryName(dnsCacheStartInfo.FileName) == Environment.GetFolderPath(Environment.SpecialFolder.System) &&
      dnsCacheStartInfo.ArgumentList.SequenceEqual(new[] { "/flushdns" }) &&
      !dnsCacheStartInfo.UseShellExecute,
    "Windows DNS flush launches only the fixed ipconfig operation without a shell");
Check(!new WindowsNexDnsCacheBackend(_ => 5).Flush(),
    "Windows DNS flush treats a nonzero command exit code as failure");
var failedDnsCache = new NexDnsCacheEngine(new FakeDnsCacheBackend { Succeeds = false })
    .Execute(confirmed: true, dryRun: false);
Check(failedDnsCache.Status == NexDnsCacheRunStatus.Failed &&
      !failedDnsCache.Message.Contains("limpo", StringComparison.OrdinalIgnoreCase),
    "DNS cache flush failure is not reported as successful");
Check(NexOptimizationCatalog.DefaultWorkflowIds.SequenceEqual(new[]
{
    "gamemode", "gamedvr", "nex-transparency", "nex-animations", "nex-shadows", "nex-startup-delay"
}), "Default workflow follows the reviewed NEXT safe batch");
var transactionState = new List<string>();
var successfulTransaction = OptimizationTransaction.Execute(new[]
{
    new OptimizationTransactionStep("one", () => transactionState.Add("one"), () => transactionState.Contains("one"), () => transactionState.Remove("one")),
    new OptimizationTransactionStep("two", () => transactionState.Add("two"), () => transactionState.Contains("two"), () => transactionState.Remove("two")),
});
Check(successfulTransaction.Succeeded && successfulTransaction.AppliedIds.SequenceEqual(new[] { "one", "two" }) && transactionState.SequenceEqual(new[] { "one", "two" }),
    "Optimization transaction verifies every successful action");
var rollbackOrder = new List<string>();
var failedTransaction = OptimizationTransaction.Execute(new[]
{
    new OptimizationTransactionStep("one", () => { }, () => true, () => rollbackOrder.Add("one")),
    new OptimizationTransactionStep("two", () => { }, () => false, () => rollbackOrder.Add("two")),
    new OptimizationTransactionStep("never", () => throw new Exception("must not run"), () => true, () => { }),
});
Check(!failedTransaction.Succeeded && failedTransaction.FailedActionId == "two" &&
      rollbackOrder.SequenceEqual(new[] { "two", "one" }) && failedTransaction.RollbackCompleted,
    "Optimization transaction rolls back in reverse order after verification failure");
var rollbackFailure = OptimizationTransaction.Execute(new[]
{
    new OptimizationTransactionStep("broken", () => { }, () => false, () => throw new InvalidOperationException("rollback failed")),
});
Check(!rollbackFailure.Succeeded && !rollbackFailure.RollbackCompleted && rollbackFailure.RollbackFailures.Single().Contains("rollback failed"),
    "Optimization transaction reports rollback failures without hiding them");
var missingRollbackVerifierRoot = Path.Combine(Path.GetTempPath(), "nex-missing-rollback-verifier", Guid.NewGuid().ToString("N"));
var missingRollbackVerifierMutation = false;
var missingRollbackVerifier = OptimizationTransaction.Execute(new[]
{
    new OptimizationTransactionStep("unverified", "next-unverified", () => "before",
        () => missingRollbackVerifierMutation = true, () => true, _ => missingRollbackVerifierMutation = false),
}, new OptimizationRunSnapshotStore(missingRollbackVerifierRoot));
Check(!missingRollbackVerifier.Succeeded && missingRollbackVerifier.Snapshot is null && !missingRollbackVerifierMutation,
    "Snapshot transaction rejects actions without rollback verification before mutation");
if (Directory.Exists(missingRollbackVerifierRoot)) Directory.Delete(missingRollbackVerifierRoot, recursive: true);
var snapshotRoot = Path.Combine(Path.GetTempPath(), "nex-run-snapshot-tests", Guid.NewGuid().ToString("N"));
try
{
    var snapshotStore = new OptimizationRunSnapshotStore(snapshotRoot);
    var actionState = "original";
    var captureOrder = new List<string>();
    var observedPreparedSnapshot = false;
    var capturedTransaction = OptimizationTransaction.Execute(new[]
    {
        new OptimizationTransactionStep("one", "next-one", () => { captureOrder.Add("capture-one"); return actionState; },
            () => { observedPreparedSnapshot = snapshotStore.Latest()?.Actions.All(action => (action.Status is OptimizationSnapshotActionStatus.Pending or OptimizationSnapshotActionStatus.Running) && !string.IsNullOrWhiteSpace(action.StateBefore)) == true; actionState = "changed-one"; },
            () => actionState == "changed-one", before => actionState = before, before => actionState == before),
        new OptimizationTransactionStep("two", "next-two", () => { captureOrder.Add("capture-two"); return actionState; },
            () => actionState = "changed-two", () => actionState == "changed-two", before => actionState = before, before => actionState == before),
    }, snapshotStore);
    Check(capturedTransaction.Succeeded && captureOrder.SequenceEqual(new[] { "capture-one", "capture-two" }) && observedPreparedSnapshot,
        "Versioned snapshot is persisted with all prior states before the first mutation");
    Check(capturedTransaction.Snapshot is { } completedSnapshot && completedSnapshot.SchemaVersion == OptimizationRunSnapshot.CurrentSchemaVersion &&
          completedSnapshot.Actions.Select(action => action.SourceId).SequenceEqual(new[] { "next-one", "next-two" }) &&
          completedSnapshot.Actions.All(action => action.Status == OptimizationSnapshotActionStatus.Verified),
        "Snapshot records schema, NEXT source ids, and verified per-action results");

    var firstRunId = capturedTransaction.Snapshot!.Id;
    actionState = "new-original";
    var failedWithSnapshot = OptimizationTransaction.Execute(new[]
    {
        new OptimizationTransactionStep("fail", "next-fail", () => actionState, () => actionState = "bad", () => false,
            before => actionState = before, before => actionState == before),
    }, snapshotStore);
    Check(!failedWithSnapshot.Succeeded && actionState == "new-original" &&
          failedWithSnapshot.Snapshot?.Actions.Single().Status == OptimizationSnapshotActionStatus.RolledBack,
        "Failed verification restores the immediate pre-run state from its snapshot");
    Check(failedWithSnapshot.Snapshot is { } failedSnapshot && firstRunId != failedSnapshot.Id && snapshotStore.Load(firstRunId)?.Status == OptimizationSnapshotRunStatus.Completed,
        "Each execution retains an independent snapshot without replacing earlier evidence");
}
finally
{
    if (Directory.Exists(snapshotRoot)) Directory.Delete(snapshotRoot, recursive: true);
}

var dnsSnapshotRoot = Path.Combine(Path.GetTempPath(), "nex-dns-engine-tests", Guid.NewGuid().ToString("N"));
try
{
    var dnsBackend = new FakeDnsBackend(new[]
    {
        new NexDnsAdapterState("Ethernet", new[] { "192.0.2.53" }),
        new NexDnsAdapterState("Wi-Fi", Array.Empty<string>()),
    });
    var dnsStore = new OptimizationRunSnapshotStore(dnsSnapshotRoot);
    var dnsEngine = new NexDnsOptimizationEngine(dnsBackend, dnsStore);
    var dnsUnconfirmed = dnsEngine.Apply("cloudflare", confirmed: false, dryRun: false);
    Check(dnsUnconfirmed.Status == NexDnsRunStatus.ConfirmationRequired && dnsBackend.SetCalls == 0 && dnsStore.Latest() is null,
        "DNS changes require explicit confirmation before snapshot or mutation");
    var dnsDryRun = dnsEngine.Apply("cloudflare", confirmed: true, dryRun: true);
    Check(dnsDryRun.Status == NexDnsRunStatus.DryRun && dnsBackend.SetCalls == 0 && dnsStore.Latest() is null,
        "DNS dry-run does not mutate adapters or persist a false applied snapshot");
    var invalidDnsProvider = dnsEngine.Apply("custom-provider", confirmed: true, dryRun: false);
    Check(invalidDnsProvider.Status == NexDnsRunStatus.Failed && dnsBackend.SetCalls == 0,
        "DNS engine accepts only reviewed provider IDs");
    Check(NexDnsOptimizationEngine.ProviderIds.SequenceEqual(new[] { "cloudflare", "google", "opendns", "quad9", "adguard" }),
        "DNS provider catalog matches the bounded NEXT provider set");
    // O backend do Windows não usa mais PowerShell (auditoria I2): a conferência dele está em FixSecurityChecks.
    RejectArgument(() => new WindowsNexDnsBackend(new EmptyDnsSource()).SetIpv4Servers("Ethernet", new[] { "fe80::1" }),
        "Windows DNS backend accepts only IPv4 servers, leaving IPv6 DNS untouched");
    var noAdapterEngine = new NexDnsOptimizationEngine(new FakeDnsBackend(Array.Empty<NexDnsAdapterState>()), dnsStore);
    var noAdapterRun = noAdapterEngine.Apply("google", confirmed: true, dryRun: false);
    Check(noAdapterRun.Status == NexDnsRunStatus.Failed && noAdapterRun.Transaction?.Snapshot is null &&
          noAdapterRun.Message.Contains("Nenhum adaptador", StringComparison.Ordinal) &&
          !noAdapterRun.Message.Contains("restaurado", StringComparison.OrdinalIgnoreCase),
        "DNS apply aborts without an active IPv4 gateway adapter");

    var dnsApplied = dnsEngine.Apply("cloudflare", confirmed: true, dryRun: false);
    Check(dnsApplied.Status == NexDnsRunStatus.Applied && dnsApplied.Transaction?.Succeeded == true &&
          dnsBackend.States.All(adapter => adapter.ServerAddresses.SequenceEqual(new[] { "1.1.1.1", "1.0.0.1" })),
        "Confirmed DNS apply changes only captured IPv4 adapters and verifies the result");
    var dnsBeforeRestore = dnsStore.Load(dnsApplied.SnapshotId!)!;
    Check(dnsBeforeRestore.Actions.Single().StateBefore.Contains("192.0.2.53", StringComparison.Ordinal) &&
          dnsBeforeRestore.Actions.Single().StateBefore.Contains("Wi-Fi", StringComparison.Ordinal),
        "DNS snapshot captures exact previous addresses for every active adapter before mutation");
    var dnsRestored = dnsEngine.Restore(dnsApplied.SnapshotId!, confirmed: true, dryRun: false);
    Check(dnsRestored.Status == NexDnsRunStatus.Applied &&
          dnsBackend.States.Single(adapter => adapter.InterfaceAlias == "Ethernet").ServerAddresses.SequenceEqual(new[] { "192.0.2.53" }) &&
          dnsBackend.States.Single(adapter => adapter.InterfaceAlias == "Wi-Fi").ServerAddresses.Count == 0,
        "DNS restore returns static and automatic adapter states to their prior values");
    var foreignSnapshot = dnsStore.Create(new[]
    {
        new OptimizationRunSnapshotAction("dns.ipv4", "set-dns-unreviewed", "[]", OptimizationSnapshotActionStatus.Verified),
    }) with { Status = OptimizationSnapshotRunStatus.Completed };
    dnsStore.Save(foreignSnapshot);
    var setCallsBeforeRejectedRestore = dnsBackend.SetCalls;
    var rejectedRestore = dnsEngine.Restore(foreignSnapshot.Id, confirmed: true, dryRun: false);
    Check(rejectedRestore.Status == NexDnsRunStatus.Failed && rejectedRestore.Transaction is null &&
          dnsBackend.SetCalls == setCallsBeforeRejectedRestore,
        "DNS restore rejects snapshots whose provider source is not allowlisted");

    var rollbackBackend = new FakeDnsBackend(new[]
    {
        new NexDnsAdapterState("Ethernet", new[] { "192.0.2.53" }),
        new NexDnsAdapterState("Wi-Fi", Array.Empty<string>()),
    }) { FailOnCloudflareFor = "Wi-Fi" };
    var rollbackEngine = new NexDnsOptimizationEngine(rollbackBackend,
        new OptimizationRunSnapshotStore(Path.Combine(dnsSnapshotRoot, "rollback")));
    var dnsRollback = rollbackEngine.Apply("cloudflare", confirmed: true, dryRun: false);
    Check(dnsRollback.Status == NexDnsRunStatus.Failed && dnsRollback.Transaction?.RollbackCompleted == true &&
          rollbackBackend.States.Single(adapter => adapter.InterfaceAlias == "Ethernet").ServerAddresses.SequenceEqual(new[] { "192.0.2.53" }),
        "Partial DNS failure rolls earlier adapter changes back and verifies restoration");
}
finally
{
    if (Directory.Exists(dnsSnapshotRoot)) Directory.Delete(dnsSnapshotRoot, recursive: true);
}

var cleanSandbox = Path.Combine(Path.GetTempPath(), "nex-clean-engine-tests", Guid.NewGuid().ToString("N"));
var cleanSource = Path.Combine(cleanSandbox, "source");
var cleanQuarantine = Path.Combine(cleanSandbox, "quarantine");
Directory.CreateDirectory(cleanSource);
var oldCleanFile = Path.Combine(cleanSource, "old-cache.tmp");
var recentCleanFile = Path.Combine(cleanSource, "recent-cache.tmp");
var staleCleanFile = Path.Combine(cleanSource, "changed-after-scan.tmp");
File.WriteAllText(oldCleanFile, "old cache fixture");
File.WriteAllText(recentCleanFile, "recent cache fixture");
File.WriteAllText(staleCleanFile, "cache changed after scan");
File.SetLastWriteTimeUtc(oldCleanFile, now.AddDays(-1).UtcDateTime);
File.SetLastWriteTimeUtc(recentCleanFile, now.AddMinutes(-5).UtcDateTime);
File.SetLastWriteTimeUtc(staleCleanFile, now.AddDays(-1).UtcDateTime);
var originalTemp = Environment.GetEnvironmentVariable("TEMP");
var originalTmp = Environment.GetEnvironmentVariable("TMP");
try
{
    Environment.SetEnvironmentVariable("TEMP", cleanSource);
    Environment.SetEnvironmentVariable("TMP", cleanSource);
    var cleanEngineType = typeof(OptimizationTransaction).Assembly.GetType("ResetExplode.NexCleanQuarantineEngine");
    Check(cleanEngineType is not null, "NEXT clean engine is available for bounded reversible cleanup");
    // Pastas isoladas do teste: o motor varre SÓ este sandbox (não o LocalAppData\Temp real, que tem o teto de 500
    // arquivos e deixaria o teste dependente do que houver na máquina). Temp fica dentro de Profile, como no Windows.
    var cleanFolders = new NexCleanFolders(() => cleanSandbox, () => cleanSource, () => cleanSandbox);
    var cleanEngine = Activator.CreateInstance(cleanEngineType!, cleanQuarantine, null, cleanFolders)!;
    object? ReadCleanProperty(object value, string name) => value.GetType().GetProperty(name)!.GetValue(value);
    var cleanScan = cleanEngineType!.GetMethod("Scan")!.Invoke(cleanEngine, new object[] { now })!;
    var cleanCandidates = ((System.Collections.IEnumerable)ReadCleanProperty(cleanScan, "Candidates")!)
        .Cast<object>().ToArray();
    Check(cleanCandidates.Any(candidate => Equals(ReadCleanProperty(candidate, "Path"), oldCleanFile)) &&
          cleanCandidates.All(candidate => !Equals(ReadCleanProperty(candidate, "Path"), recentCleanFile)),
        "Clean scan only selects eligible aged files in the approved TEMP root");
    var oldCandidate = cleanCandidates.Single(candidate => Equals(ReadCleanProperty(candidate, "Path"), oldCleanFile));
    var oldCandidateId = (string)ReadCleanProperty(oldCandidate, "Id")!;
    var quarantineMethod = cleanEngineType.GetMethod("Quarantine")!;
    var staleCandidate = cleanCandidates.Single(candidate => Equals(ReadCleanProperty(candidate, "Path"), staleCleanFile));
    File.SetLastWriteTimeUtc(staleCleanFile, now.AddMinutes(-1).UtcDateTime);
    var staleRun = quarantineMethod.Invoke(cleanEngine, new object[] { cleanScan, new[] { (string)ReadCleanProperty(staleCandidate, "Id")! }, true, false, now })!;
    Check(File.Exists(staleCleanFile) && ReadCleanProperty(staleRun, "SnapshotId") is null &&
          Equals(ReadCleanProperty(((System.Collections.IEnumerable)ReadCleanProperty(staleRun, "Actions")!).Cast<object>().Single(), "Status")?.ToString(), "Skipped"),
        "Files updated after scanning are not moved and create no empty snapshot");
    var unconfirmedCleanRun = quarantineMethod.Invoke(cleanEngine, new object[] { cleanScan, new[] { oldCandidateId }, false, false, now })!;
    Check(File.Exists(oldCleanFile) && Equals(ReadCleanProperty(((System.Collections.IEnumerable)ReadCleanProperty(unconfirmedCleanRun, "Actions")!).Cast<object>().Single(), "Status")?.ToString(), "ConfirmationRequired"),
        "Unconfirmed cleanup does not move files");
    var dryCleanRun = quarantineMethod.Invoke(cleanEngine, new object[] { cleanScan, new[] { oldCandidateId }, false, true, now })!;
    Check(File.Exists(oldCleanFile) && Equals(ReadCleanProperty(((System.Collections.IEnumerable)ReadCleanProperty(dryCleanRun, "Actions")!).Cast<object>().Single(), "Status")?.ToString(), "DryRun"),
        "Cleanup dry-run keeps the original file in place");
    var cleanRun = quarantineMethod.Invoke(cleanEngine, new object[] { cleanScan, new[] { oldCandidateId }, true, false, now })!;
    var deletedAction = ((System.Collections.IEnumerable)ReadCleanProperty(cleanRun, "Actions")!).Cast<object>().Single();
    // Auditoria I4: a limpeza só apaga (nada é movido como administrador entre pastas do usuário).
    Check(!File.Exists(oldCleanFile) && Equals(ReadCleanProperty(deletedAction, "Status")?.ToString(), "Deleted") &&
          (!Directory.Exists(cleanQuarantine) || !Directory.EnumerateFiles(cleanQuarantine, "*", SearchOption.AllDirectories).Any()),
        "Confirmed cleanup deletes eligible temporary files in place, with no quarantine copy");
    var listCleanSnapshots = cleanEngineType.GetMethod("ListSnapshots");
    Check(listCleanSnapshots is not null && ((System.Collections.IEnumerable)listCleanSnapshots.Invoke(cleanEngine, null)!).Cast<object>().Count() == 0,
        "A delete-only cleanup leaves no quarantine snapshot behind");
    var restoreMethod = cleanEngineType.GetMethod("Restore")!;
    var unknownRestore = restoreMethod.Invoke(cleanEngine, new object[] { Guid.NewGuid().ToString("N"), true, now })!;
    Check(((System.Collections.IEnumerable)ReadCleanProperty(unknownRestore, "Actions")!).Cast<object>().Count() == 0 &&
          ((System.Collections.IEnumerable)ReadCleanProperty(unknownRestore, "Warnings")!).Cast<object>().Any(),
        "Restoring an unknown quarantine snapshot does nothing and says so");
}
finally
{
    Environment.SetEnvironmentVariable("TEMP", originalTemp);
    Environment.SetEnvironmentVariable("TMP", originalTmp);
    if (Directory.Exists(cleanSandbox)) Directory.Delete(cleanSandbox, recursive: true);
}
// ---- Painel CONFIGURAR CONTA: sem servidor, nada inventado ----
var noAccount = new DisconnectedAccount();
var noAccountView = AccountView.From(noAccount);
Check(!noAccount.IsConnected && noAccountView.StatusBadge == "NÃO CONECTADO"
    && new[] { noAccountView.Email, noAccountView.AccountName, noAccountView.Discord, noAccountView.Plan,
        noAccountView.Validity, noAccountView.PaymentMethod, noAccountView.PaymentHistoryEmpty }.All(text => text == AccountView.NotConnected),
    "Account: without a server every field says 'Não conectado'");
Check(!noAccount.CanSignIn && !noAccount.CanManagePayment && !noAccount.CanReenableWindowsUpdate && !noAccount.CanUninstall
    && noAccount.Payments.Count == 0,
    "Account: buttons without a backend stay disabled and there is no payment history");
Check(WindowsUpdateStatus.From(4, null) == WindowsUpdateState.Blocked && WindowsUpdateStatus.From(3, 1) == WindowsUpdateState.Blocked
    && WindowsUpdateStatus.From(3, null) == WindowsUpdateState.Active && WindowsUpdateStatus.From(2, 0) == WindowsUpdateState.Active,
    "Account: Windows Update reads blocked from a disabled service or the no-auto-update policy");
Check(ShortDate.Day(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero)) == "10 Dez"
    && ShortDate.Day(new DateTimeOffset(2027, 1, 5, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero)) == "5 Jan 2027",
    "Short dates: '10 Dez', and the year only when it differs");
GameModeChecks.Run(Check);
DiagnosticsChecks.Run(Check);
ValorantConfigChecks.Run(Check);
MaintenanceChecks.Run(Check);
LocChecks.Run(Check);
ActivationTests.Run(Check);
TrayChecks.Run(Check);
HermesLoginChecks.Run(Check);
ThemeChecks.Run(Check);
QuickFixChecks.Run(Check);
BenchmarkChecks.Run(Check);
ReportTextChecks.Run(Check);
PeripheralsChecks.Run(Check);
var restoreRoot = Path.Combine(settingsDirectory.Root, "restore");
ChangeJournalTests.Run(Check, restoreRoot);
SetupChecks.Run(Check);
AppUpdateChecks.Run(Check);
StageReportChecks.Run(Check);
BaselineTests.Run(Check, restoreRoot);
RestoreEngineTests.Run(Check, restoreRoot);
ChangeRecorderTests.Run(Check, restoreRoot);
JournalWiringTests.Run(Check, restoreRoot);
AllowListTests.Run(Check, restoreRoot);
SecurityTests.Run(Check, restoreRoot);
SubscriptionTests.Run(Check);
HeadlessTests.Run(Check);
RestoreTaskTests.Run(Check, restoreRoot);
WiringChecks.Run(Check);
TweakAccessorChecks.Run(Check, restoreRoot);
PlayChecks.Run(Check, restoreRoot);
TweakCatalogChecks.Run(Check, restoreRoot);
FixFlowChecks.Run(Check, Path.Combine(settingsDirectory.Root, "fix-flow"));
FixSecurityChecks.Run(Check, restoreRoot);
FixTweakChecks.Run(Check, restoreRoot);
Fix2Checks.Run(Check, restoreRoot);
LauncherChecks.Run(Check);
StartupAdvisorChecks.Run(Check);
GameConfigRestoreChecks.Run(Check);
RuntimeDetectionChecks.Run(Check);
SecHermesAppChecks.Run(Check);
TelemetryChecks.Run(Check);
Console.WriteLine($"{count} checks passed");

sealed class FakeDnsBackend : INexDnsBackend
{
    public IReadOnlyList<NexDnsAdapterState> States { get; private set; }
    public int SetCalls { get; private set; }
    public string? FailOnCloudflareFor { get; init; }

    public FakeDnsBackend(IEnumerable<NexDnsAdapterState> states) => States = states.ToArray();

    public IReadOnlyList<NexDnsAdapterState> CaptureIpv4Adapters() => States.ToArray();

    public void SetIpv4Servers(string interfaceAlias, IReadOnlyList<string> serverAddresses)
    {
        SetCalls++;
        if (interfaceAlias == FailOnCloudflareFor && serverAddresses.SequenceEqual(new[] { "1.1.1.1", "1.0.0.1" }))
            throw new InvalidOperationException("simulated adapter failure");
        States = States.Select(adapter => adapter.InterfaceAlias == interfaceAlias
            ? adapter with { ServerAddresses = serverAddresses.ToArray() }
            : adapter).ToArray();
    }
}

sealed class FakeDnsCacheBackend : INexDnsCacheBackend
{
    public bool Succeeds { get; init; } = true;
    public int FlushCalls { get; private set; }

    public bool Flush()
    {
        FlushCalls++;
        return Succeeds;
    }
}

sealed class FakeGamePreferenceStore : IGamePreferenceStore
{
    private readonly Dictionary<(string Key, string Exe), GamePreferenceRegistryValue> _values = new();

    public GamePreferenceRegistryValue Read(string key, string executablePath) =>
        _values.TryGetValue((key, executablePath), out var value) ? value : GamePreferenceRegistryValue.Missing;

    public void Write(string key, string executablePath, GamePreferenceRegistryValue value)
    {
        if (value.Exists) _values[(key, executablePath)] = value;
        else _values.Remove((key, executablePath));
    }
}

sealed class TemporarySettingsDirectory : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "NexPerformance.Tests", Guid.NewGuid().ToString("N"));

    public (string Path, AppSettings Settings) CreateSettings()
    {
        var path = Write(Guid.NewGuid().ToString("N") + ".json", "{}");
        return (path, AppSettings.LoadFrom(path));
    }

    public string Write(string fileName, string contents)
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, fileName);
        File.WriteAllText(path, contents);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }
}

sealed class EmptyDnsSource : IDnsAdapterSource
{
    public IReadOnlyList<DnsAdapterInfo> Adapters() => Array.Empty<DnsAdapterInfo>();
    public void SetStaticServers(DnsAdapterInfo adapter, IReadOnlyList<string> servers) => throw new InvalidOperationException("não deveria gravar");
}
