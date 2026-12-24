using System.IO;

using System.Text.Json;
using System.Windows;

namespace ResetExplode;

public partial class MainWindow
{
    private async Task CheckOptimizedBootAsync()
    {
        if (App.StartInOptimizationTestMode || IsOptimizationTestMode || AnySystemOperationInProgress ||
            _settings.LoadFailure != null || _settings.OptimizationWorkflow is not { UnifiedRun: true } state ||
            !state.CanActivateGameMode(ReadWorkflowBoot(), DateTimeOffset.UtcNow)) return;
        try
        {
            var issues = await Task.Run(() =>
            {
                var entries = RestoreRuntime.OpenStorage().Journal().Load().Entries;
                var reader = WindowsStateAccessors.Create(_dnsBackend);
                var problems = new List<string>();
                foreach (var entry in entries.Where(x => x.Status == ChangeStatus.Applied && x.Applied != null &&
                    x.TimestampUtc >= state.PreparedAtUtc && x.Target.Kind is not (ChangeKind.NonRestorable or ChangeKind.FileQuarantine or ChangeKind.StartupItem)))
                {
                    try { if (!reader.Read(entry.Target).SameAs(entry.Applied!)) problems.Add(entry.ActionId + " divergente"); }
                    catch (Exception ex) { problems.Add(entry.ActionId + " " + ex.GetType().Name); }
                }
                return problems;
            });
            if (issues.Count > 0 && _settings.OptimizationWorkflow == state)
            {
                LogWorkflowError("Conferência após reinício", new InvalidOperationException(string.Join(Environment.NewLine, issues)));
                Toast("Otimização", $"{issues.Count} ajuste(s) sem confirmação após reiniciar.", "");
            }
        }
        catch (Exception ex) { LogWorkflowError("Conferência após reinício", ex); }
    }

    private string? _workflowBootId;
    private bool _workflowOperationRunning;
    private readonly IJournalStateQuery _journalQuery = new RestoreJournalQuery(RestoreRuntime.Root);

    /// <summary>
    /// A inicialização atual (instante do boot em UTC, pelo tempo ligado): leitura imediata, sem WMI na thread da tela,
    /// igual em qualquer fuso, e a Inicialização Rápida não conta como reinício.
    /// </summary>
    private string? ReadWorkflowBoot()
    {
        if (_workflowBootId != null) return _workflowBootId;
        // Auditoria R9: pela chave volátil do HKCU (mudar o relógio não é reinício).
        try { _workflowBootId = BootIdentity.Current(_settings.OptimizationWorkflow, DateTimeOffset.UtcNow, Environment.TickCount64, VolatileBootKey.Instance); }
        catch (Exception ex) when (ex is ArgumentException or OverflowException) { _workflowBootId = null; }
        return _workflowBootId;
    }

    /// <summary>
    /// O ciclo vale só para o diário em que foi feito: diário restaurado (tarefa de logon, desinstalação) ou pasta de
    /// restauração recriada (reinstalação) volta ao botão 1. Diário ilegível nunca zera nada.
    /// </summary>
    private void ReconcileCycleWithJournal()
    {
        if (IsOptimizationTestMode || _settings.LoadFailure is not null || AnySystemOperationInProgress) return;
        var current = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
        if (!JournalBinding.IsStale(current, _journalQuery.Read())) return;
        _settings.OptimizationWorkflow = new OptimizationLifecycle();
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Em memória o ciclo já voltou; a próxima gravação leva junto.
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>
    /// True while Windows reports a full-screen app, a presentation or "busy"
    /// (states 2, 3 and 4): the restart notice must not cover it.
    /// </summary>
    private bool GameOrFullScreenRunning()
    {
        try { return SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private RestartPrompt _restartPrompt = new();
    private bool _restartPromptOpen;
    private System.Windows.Threading.DispatcherTimer? _restartPromptTimer;

    /// <summary>
    /// The lifecycle the buttons are drawn from. A preparation whose snapshot is missing or
    /// invalid cannot be finished, so it counts as not prepared and button 1 is offered again.
    /// </summary>
    private OptimizationLifecycle StageLifecycle()
    {
        var state = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
        return state.PreparedAtUtc != null && state.CompletedAtUtc == null && !HasVerifiedPreparationSnapshot(state)
            ? new OptimizationLifecycle()
            : state;
    }

    /// <summary>Shows "Reinício necessário" when a phase waits for a restart. Never restarts without a click.</summary>
    private void EvaluateRestartPrompt(OptimizationPageState page)
    {
        _restartPromptTimer ??= CreateRestartPromptTimer();
        if (_restartPromptOpen || !IsLoaded) return;
        // Nunca por cima de uma operação em andamento nem de outro diálogo aberto.
        if (AnySystemOperationInProgress || OwnedWindows.Count > 0) return;
        var gameRunning = GameOrFullScreenRunning();
        if (!_restartPrompt.ShouldShow(DateTimeOffset.UtcNow, page.RestartPending, gameRunning, IsOptimizationTestMode)) return;

        _restartPromptOpen = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var message = page.Stage == OptimizationStage.AwaitingSecondRestart
                    ? "Reinicie uma vez para aplicar os ajustes e liberar o Modo de Jogo."
                    : "Etapa 1 (Preparar) concluída. Reinicie para liberar a etapa 2 (Otimizar). São 2 reinícios no total: um aqui e o último depois de otimizar.";
                ShowAppForPopup();
                var window = new RestartPromptWindow(message, celebrateStage: page.Stage == OptimizationStage.AwaitingSecondRestart ? 2 : 1) { Owner = this };
                window.ShowDialog();
                _restartPrompt = _restartPrompt.Apply(window.Choice, DateTimeOffset.UtcNow);
                if (window.Choice == RestartChoice.RestartNow) SystemRestart.Request();
            }
            catch (Exception ex)
            {
                SetWorkflowStatus("Não foi possível reiniciar pelo aplicativo: " + ex.Message + " Reinicie pelo menu Iniciar.");
            }
            finally { _restartPromptOpen = false; }
        }));
    }

    private System.Windows.Threading.DispatcherTimer CreateRestartPromptTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        // Só reavalia o aviso: não redesenha a página, para não apagar a mensagem do último resultado.
        timer.Tick += (_, _) =>
        {
            if (IsOptimizationTestMode || AnySystemOperationInProgress) return;
            try
            {
                EvaluateRestartPrompt(OptimizationPageState.From(StageLifecycle(), DateTimeOffset.UtcNow,
                    workflowPersistenceAvailable: _settings.LoadFailure is null, currentBootId: ReadWorkflowBoot()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                // Estado ilegível agora: o aviso fica para a próxima verificação.
            }
        };
        timer.Start();
        return timer;
    }

    private void RefreshWorkflow()
    {
        if (IsOptimizationTestMode)
        {
            var page = OptimizationPageState.From(null, DateTimeOffset.UtcNow,
                testModeEnabled: true,
                testModeCompleted: _optimizationTestSession.IsCompleted,
                canFinish: _optimizationTestSession.CanFinish,
                workflowActionInProgress: AnySystemOperationInProgress);
            // Simulação: o selo MODO TESTE já diz tudo; a linha só aparece quando há algo a fazer (reiniciar).
            SetWorkflowStatus(StageStatusLine());
            RefreshOptimizationPageState();
            return;
        }

        try
        {
            var state = _settings.OptimizationWorkflow ?? new();
            var now = DateTimeOffset.UtcNow;
            bool preparationSnapshotVerified = HasVerifiedPreparationSnapshot(state);
            var page = OptimizationPageState.From(StageLifecycle(), now,
                canFinish: _settings.LoadFailure is null && preparationSnapshotVerified && state.CompletedAtUtc == null && state.CanFinish(ReadWorkflowBoot(), now),
                workflowActionInProgress: AnySystemOperationInProgress,
                workflowPersistenceAvailable: _settings.LoadFailure is null,
                currentBootId: ReadWorkflowBoot());
            // Uma linha curta, só quando há algo a dizer (os botões mostram o resto).
            SetWorkflowStatus(_settings.LoadFailure is { } loadFailure ? "Trava segura: " + loadFailure :
                page.Stage == OptimizationStage.RestartUnconfirmed ? "Reinício não confirmado. Reinicie o PC." :
                state.PreparedAtUtc != null && state.CompletedAtUtc == null && !preparationSnapshotVerified
                    ? "Preparação inválida. Rode a etapa 1 de novo." :
                StageStatusLine());
            RefreshOptimizationPageState();
            EvaluateRestartPrompt(page);
        }
        catch (Exception ex)
        {
            BtnWorkflowPrepare.IsEnabled = false;
            SetWorkflowStatus("Não foi possível verificar a inicialização: " + ex.Message);
            RefreshOptimizationPageState();
        }
    }

    /// <summary>A linha de estado da página: curta na tela, o texto inteiro na dica.</summary>
    private void SetWorkflowStatus(string text)
    {
        WorkflowStatus.Text = text;
        WorkflowStatus.ToolTip = text.Length > 60 ? text : null;
        if (text.Length > 0) { OptStatusLine.Text = text; OptStatusLine.ToolTip = WorkflowStatus.ToolTip; }
    }

    private async void WorkflowPrepare_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (CurrentPageState().CanFinish) { await FinishWorkflowAsync(); return; }
        if (!CurrentPageState().CanPrepare) return;
        if (_updateRunning) return;
        if (_updateOffer is not null)
        {
            try { await StartUpdateAsync(); }
            catch (Exception ex) { App.ReportUnexpected(ex, "Atualização"); }
            return;
        }
        if (IsOptimizationTestMode)
        {
            _workflowOperationRunning = true;
            RefreshWorkflow();
            bool simulated = false;
            string? simulationStatus = null;
            StageReportView? simulatedReport = null;
            try
            {
                simulatedReport = await RunCatalogSimulationAsync(prepare: true);
                _optimizationTestSession = _optimizationTestSession.Prepare();
                simulated = true;
            }
            catch (Exception ex)
            {
                simulationStatus = "Simulação não concluída: " + ex.Message;
            }
            finally
            {
                _workflowOperationRunning = false;
                if (simulated && simulatedReport is not null) await ContinueOptimizationAsync(simulatedReport);
                else await EndStageAsync(false);
                RefreshWorkflow();
                if (simulationStatus != null) { SetWorkflowStatus(simulationStatus); ShowStageFailure("Simulação não concluída", simulationStatus); }
            }
            return;
        }

        if (_settings.LoadFailure is { } loadFailure)
        {
            SetWorkflowStatus("Preparação bloqueada: " + loadFailure);
            RefreshWorkflow();
            return;
        }
        if (!RequireAdmin()) return;

        CatalogRun? preparation = null;
        string? resultStatus = null;
        StageReportView? stageReport = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var current = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
            if (!current.CanStartNewCycle(DateTimeOffset.UtcNow))
            {
                RefreshWorkflow();
                return;
            }
            var recorder = RequireJournal();
            if (!GlassDialog.Ask(this, "Otimizar", StageConfirmText(prepare: true), "OTIMIZAR")) return;

            clock.Restart();
            _workflowOperationRunning = true;
            RefreshWorkflow();
            var boot = ReadWorkflowBoot();
            if (string.IsNullOrWhiteSpace(boot)) throw new InvalidOperationException("Identificação da inicialização indisponível.");
            BeginStage(StageAction.Prepare, TweakCatalog.PrepareNames);
            ReportStageStep(0, TimeSpan.FromSeconds(20)); // leitura do PC e captura dos valores atuais
            var run = await CatalogRunAsync(recorder, (profile, settings) => TweakCatalog.Prepare(profile, settings));
            var snapshots = WorkflowSnapshotStore();
            var result = await Task.Run(() => OptimizationPreparationService.Execute(current, DateTimeOffset.UtcNow, boot,
                run.TransactionSteps, snapshots, next => OnUiThread(() =>
                {
                    // O ciclo fica ligado ao diário em que foi feito (desinstalar ou restaurar tudo o encerra).
                    _settings.OptimizationWorkflow = next with { UnifiedRun = true, JournalIdentity = _journalQuery.Read().Identity };
                    try { _settings.Save(); }
                    catch { _settings.OptimizationWorkflow = current; throw; }
                })));
            // O relatório é consequência: se não gravar, a etapa já concluída continua concluída.
            var report = WriteCatalogReport("ETAPA 1 · PREPARAR", boot, run, result.Transaction, result.Failure, out var reportFailure);
            if (!result.Succeeded)
            {
                var recovery = result.Compensation?.Succeeded == true || result.Transaction.RollbackCompleted
                    ? "Os estados capturados foram restaurados e verificados."
                    : "A restauração não foi confirmada: " + string.Join("; ",
                        result.Compensation?.RollbackFailures ?? result.Transaction.RollbackFailures);
                throw new InvalidOperationException((result.Failure ?? "Preparação não concluída.") + " " + recovery + " Relatório: " + report + ".");
            }
            foreach (var tweak in _tweaks) tweak.Refresh();
            if (run.Context.Outcomes.Any(o => o.ItemId == "servico-inteltelemetryagent" &&
                o.Kind is ItemOutcomeKind.Applied or ItemOutcomeKind.AlreadySet))
            {
                try { await Task.Run(BackgroundInventory.StopIntelAgent); }
                catch (Exception ex) { LogWorkflowError("Parar agente Intel", ex); }
            }
            preparation = run;
            stageReport = StageReport.Build(prepare: true, run.Context.Outcomes, clock.Elapsed, simulated: false, Loc.T);

            if (reportFailure is not null)
                stageReport = stageReport with { Rows = stageReport.Rows.Append(new StageReportRow("Ico.Alert", "Relatório da preparação não salvo.", Warn: true)).ToArray() };
        }
        catch (Exception ex)
        {
            LogWorkflowError("Preparação", ex);
            resultStatus = "Preparação não concluída: " + ex.Message;
        }
        finally
        {
            _workflowOperationRunning = false;
            if (resultStatus == null && stageReport is not null && preparation is not null)
            {
                await ContinueOptimizationAsync(stageReport, preparation);
            }
            else await EndStageAsync(false);
            RefreshWorkflow();
            if (resultStatus != null) SetWorkflowStatus(resultStatus);
            if (resultStatus is not null) ShowStageFailure("Etapa 1 não concluída", resultStatus);
        }
    }

    /// <summary>
    /// Dono (14 Dez 2026): quando o botão 1 ou 2 falha, o motivo aparece numa janela na frente do app. A linha de
    /// estado fica no painel escondido depois que a animação para, então sozinha ela não era vista.
    /// </summary>
    private void ShowStageFailure(string title, string reason)
    {
        try
        {
            ShowAppForPopup();
            GlassDialog.Tell(this, title, Loc.T(reason) + "\n\n" + Loc.T("Pode tentar de novo. Se algo já tinha sido aplicado, dá para desfazer em Conta › Desfazer otimização."));
        }
        catch (Exception ex) { App.ReportUnexpected(ex, "Aviso de falha da etapa"); }
    }

    /// <summary>Modo teste (pedido do dono): 40 s depois de simular as 2 etapas (antes 10 s; 3 Dez 2026, para dar tempo de ver o Modo de Jogo), o ciclo volta à etapa 1.</summary>
    public static readonly TimeSpan TestModeResetDelay = TimeSpan.FromSeconds(40);
    private System.Windows.Threading.DispatcherTimer? _testResetTimer;

    private void ScheduleTestModeReset()
    {
        _testResetTimer?.Stop();
        _testResetTimer = new System.Windows.Threading.DispatcherTimer { Interval = TestModeResetDelay };
        _testResetTimer.Tick += (_, _) =>
        {
            if (AnySystemOperationInProgress) return; // tenta de novo no próximo tique
            _testResetTimer?.Stop();
            _testResetTimer = null;
            if (!IsOptimizationTestMode) return;
            _optimizationTestSession = _optimizationTestSession.Disable().Enable();
            RefreshWorkflow();
            SetWorkflowStatus("Modo teste: ciclo reiniciado. Pode testar de novo pela etapa 1.");
        };
        _testResetTimer.Start();
        SetWorkflowStatus($"Modo teste: em {TestModeResetDelay.TotalSeconds:0} s o ciclo volta à etapa 1 para testar de novo.");
    }



    private static StageReportView CombinedReport(StageReportView? first, StageReportView last) =>
        first is null ? last : last with
        {
            Rows = new[] { new StageReportRow("Ico.Power", "Preparação") }.Concat(first.Rows)
                .Append(new StageReportRow("Ico.Rocket", "Otimização")).Concat(last.Rows).ToArray(),
            Title = first.Rows.Any(r => r.Warn) && !last.Rows.Any(r => r.Warn) ? "Otimização com avisos" : last.Title
        };

    private void LogWorkflowError(string source, Exception error)
    {
        if (IsOptimizationTestMode || App.StartInOptimizationTestMode) return;
        if (CrashLog.Write(CrashLog.DefaultFolder, error, source, DateTimeOffset.UtcNow) != null)
            _ = SendTelemetryAsync(force: false);
    }

    private async Task ContinueOptimizationAsync(StageReportView first, CatalogRun? preparation = null)
    {
        // Mantém o mesmo anel. Se a segunda operação for bloqueada antes de iniciar, encerra a animação.
        try { await FinishWorkflowAsync(first, preparation); }
        finally { if (_runningStage == StageAction.Prepare) await EndStageAsync(false); }
    }

    private async Task FinishWorkflowAsync(StageReportView? first = null, CatalogRun? preparation = null)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            _workflowOperationRunning = true;
            RefreshWorkflow();
            string? simulationStatus = null;
            StageReportView? simulatedReport = null;
            try
            {
                simulatedReport = await RunCatalogSimulationAsync(prepare: false);
                _optimizationTestSession = _optimizationTestSession.Complete();
            }
            catch (Exception ex)
            {
                simulationStatus = "Simulação não concluída: " + ex.Message;
            }
            finally
            {
                await EndStageAsync(simulationStatus == null);
                _workflowOperationRunning = false;
                if (simulationStatus == null && simulatedReport is not null) ShowCompletion(true, null);
                RefreshWorkflow();
                if (simulationStatus != null) { SetWorkflowStatus(simulationStatus); ShowStageFailure("Simulação não concluída", simulationStatus); }
                else ScheduleTestModeReset();
            }
            return;
        }

        if (_settings.LoadFailure is { } loadFailure)
        {
            SetWorkflowStatus("Aplicação bloqueada: " + loadFailure);
            RefreshWorkflow();
            ShowStageFailure("Etapa 2 não iniciada", "Aplicação bloqueada: " + loadFailure);
            return;
        }
        if (!RequireAdmin()) return;

        var state = _settings.OptimizationWorkflow ?? new();
        string? resultStatus = null, note = null, noteTip = null;
        var finishFailed = 0;
        StageReportView? stageReport = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var boot = ReadWorkflowBoot();
            if (state.CompletedAtUtc != null || !state.CanFinish(boot, DateTimeOffset.UtcNow))
                throw new InvalidOperationException("Conclua a preparação verificada e reinicie o Windows primeiro.");
            if (!HasVerifiedPreparationSnapshot(state))
                throw new InvalidOperationException("Snapshot da preparação ausente ou inválido; rode Preparar PC novamente.");
            var recorder = RequireJournal();
            if (first is null && !GlassDialog.Ask(this, "Continuar otimização", StageConfirmText(prepare: false), "OTIMIZAR")) return;
            clock.Restart();
            _workflowOperationRunning = true;
            RefreshWorkflow();
            BeginStage(StageAction.Finish, TweakCatalog.FinishNames);
            ReportStageStep(0, TimeSpan.FromSeconds(20)); // leitura do PC e captura dos valores atuais
            var run = await CatalogRunAsync(recorder, (profile, _) => TweakCatalog.Finish(profile));
            if (preparation != null)
                run.Context.PreviousValues = preparation.Context.Outcomes.SelectMany(o => o.AppliedValues).ToArray();
            var snapshotStore = WorkflowSnapshotStore();
            var transaction = await Task.Run(() => OptimizationTransaction.Execute(run.TransactionSteps, snapshotStore));
            // Auditoria R6: os mesmos itens falhando de novo (serviço protegido, valor recusado...) liberam
            // "Concluir assim mesmo", com a lista; a escolha fica registrada no relatório.
            var failedIds = transaction.Succeeded ? StageVerdict.FailedItemIds(run.Context.Outcomes) : Array.Empty<string>();
            string? acceptedNote = null;
            if (failedIds.Count > 0 && state.RecordFinishAttempt("", failedIds) is { CanFinishAnyway: true } repeated)
            {
                var titles = StageVerdict.FailedItemTitles(run.Context.Outcomes);
                var list = string.Join("\n", titles.Take(10).Select(title => "• " + title)) + (titles.Count > 10 ? $"\n• e mais {titles.Count - 10}" : "");
                if (GlassDialog.Ask(this, "Concluir assim mesmo?",
                        $"Estes itens falharam de novo ({repeated.FinishRepeatedAttempts} tentativas):\n{list}\n\n" +
                        "O resto foi aplicado e tudo continua reversível. Concluir libera o Modo de Jogo depois do reinício.",
                        "CONCLUIR ASSIM MESMO", "TENTAR DEPOIS"))
                    acceptedNote = "Concluído assim mesmo pela pessoa depois de " + repeated.FinishRepeatedAttempts +
                                   " tentativas, sem: " + string.Join("; ", titles) + ".";
            }
            // O relatório é consequência: se não gravar, o resultado da etapa vale do mesmo jeito.
            var report = WriteCatalogReport("ETAPA 2 · OTIMIZAR", boot, run, transaction, transaction.Failure, out var reportFailure, acceptedNote);
            if (!transaction.Succeeded)
            {
                var rollback = transaction.RollbackCompleted
                    ? "As ações já executadas foram restauradas."
                    : "A restauração teve falhas: " + string.Join("; ", transaction.RollbackFailures);
                throw new InvalidOperationException($"Falha em {transaction.FailedActionId}: {transaction.Failure} {rollback} Relatório: {report}.");
            }
            // "Concluído" só quando todo item foi aplicado, já estava ou foi pulado com motivo (a Conferência 2.10 conta).
            // Com falhas, o ciclo fica no botão 2 para tentar de novo e a janela de 7 dias não começa.
            var failed = finishFailed = StageVerdict.FailedItems(run.Context.Outcomes);
            OptimizationLifecycle previous = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
            var attempt = failed > 0 ? state.RecordFinishAttempt(report, failedIds) : null;
            _settings.OptimizationWorkflow = attempt is null
                ? state.Complete(DateTimeOffset.UtcNow, boot!, report, verified: true)
                : acceptedNote is not null
                    ? attempt.CompleteAnyway(DateTimeOffset.UtcNow, boot!, report, attempt.FinishFailedItemIds!)
                    : attempt;
            if (acceptedNote is not null) failed = finishFailed = 0; // concluído com as falhas aceitas
            stageReport = StageReport.Build(prepare: false, run.Context.Outcomes, clock.Elapsed, simulated: false, Loc.T);
            // Otimização concluída: o app passa a segurar o timer do sistema em 0,5 ms (ganho real, solto no Desfazer).
            bool previousTimer = _settings.HighTimerResolution;
            if (failed == 0)
            {
                _settings.HighTimerResolution = true;
                _settings.OptimizationWorkflow = _settings.OptimizationWorkflow with { OpenAfterRestart = state.UnifiedRun };
            }
            try { _settings.Save(); } catch { _settings.OptimizationWorkflow = previous; _settings.HighTimerResolution = previousTimer; throw; }
            if (failed == 0) TimerTuning.Apply(true);
            string? autoOpenIssue = failed == 0 && state.UnifiedRun ? AutoStart.Set(true) : null;
            // Dono, 14 Dez 2026: VALORANT e Fortnite com gráficos em 1 e VSync desligado (cópia do original p/ o Desfazer).
            var games = await Task.Run(() => GameConfigTweaks.Apply(_settings));
            if (games.Count > 0)
                stageReport = stageReport with { Rows = stageReport.Rows.Concat(games.Select(g => new StageReportRow("Ico.Monitor", Loc.T(g.Text), null, g.Warn))).ToList() };
            foreach (var tweak in _tweaks) tweak.Refresh();
            RefreshWorkflow();
            resultStatus = null; // o botão 2 vira CONCLUÍDO (ou mostra as falhas) e a linha diz o próximo passo
            if (failed > 0)
                note = "Há ajustes pendentes. Use Tentar de novo." +
                       (reportFailure is null ? "" : " Relatório não salvo.");
            else if (acceptedNote is not null)
                note = "Concluído com itens não aplicados (no relatório). Reinicie o PC.";
            else if (reportFailure is not null)
                note = "Relatório não salvo. Reinicie o PC.";
            if (autoOpenIssue != null)
            {
                note = "Após reiniciar, abra o HIDRA pelo launcher. " + autoOpenIssue;
                stageReport = stageReport with { Rows = stageReport.Rows.Append(new StageReportRow("Ico.Alert", note, null, true)).ToList() };
            }
            if ((failed > 0 || acceptedNote is not null) && reportFailure is null) noteTip = "Relatório: " + ReportTextPath(report);
        }
        catch (Exception ex)
        {
            LogWorkflowError("Otimização", ex);
            resultStatus = "Fluxo não concluído: " + ex.Message + " Para desfazer: Conta › Desfazer otimização.";
        }
        finally
        {
            await EndStageAsync(resultStatus == null && finishFailed == 0);
            _workflowOperationRunning = false;
            if (resultStatus == null && stageReport is not null)
            {
                var complete = CombinedReport(first, stageReport);
                if (finishFailed > 0) ShowStageReport(complete);
                else ShowCompletion(false, note ?? (complete.Rows.Any(r => r.Warn) ? "Alguns ajustes ficaram pendentes. Consulte o relatório." : null));
            }
            RefreshWorkflow();
            if ((resultStatus ?? note) is { } line) SetWorkflowStatus(line);
            if (resultStatus == null && noteTip != null) WorkflowStatus.ToolTip = noteTip;
            if (resultStatus is not null) ShowStageFailure("Etapa 2 não concluída", resultStatus);
        }
    }

    /// <summary>Uma execução do catálogo: as etapas, o contexto (com os resultados de cada item) e os passos da transação.</summary>
    private sealed record CatalogRun(IReadOnlyList<TweakStep> Steps, TweakContext Context, IReadOnlyList<OptimizationTransactionStep> TransactionSteps);

    /// <summary>
    /// O diário do aplicativo, obrigatório para alterar o Windows. Sem administrador (ou com o diário indisponível)
    /// nada começa: o motivo aparece na linha de estado e nada foi alterado.
    /// </summary>
    private static ChangeRecorder RequireJournal() =>
        ChangeRecorder.Ambient is { IsEnabled: true } recorder
            ? recorder
            : throw new InvalidOperationException("O diário de alterações não está disponível; abra o HIDRA Optimizer como administrador. Nada foi alterado.");

    /// <summary>
    /// Lê o perfil do PC (somente leitura, fora da tela) e monta as etapas com os leitores reais e o diário.
    /// Cada etapa avisa a animação quando começa, com o nome curto e o tempo esperado.
    /// </summary>
    private async Task<CatalogRun> CatalogRunAsync(ChangeRecorder recorder, Func<MachineProfile, AppSettings, IReadOnlyList<TweakStep>> build)
    {
        var accessor = WindowsStateAccessors.Create(_dnsBackend);
        var customGames = _settings.CustomGames.ToList();
        // Cópia dos originais antigos: a leitura inicial roda fora da tela sem tocar nas configurações abertas.
        var legacy = new AppSettings { TweakBackup = new Dictionary<string, string?>(_settings.TweakBackup) };
        var profile = await Task.Run(() => MachineProfileProbe.Read(customGames, accessor, _dnsBackend));
        var steps = build(profile, legacy);
        var context = new TweakContext(accessor, recorder, profile, new WindowsTweakSystem(accessor)) { Pause = Thread.Sleep };
        var sourceStage = _runningStage;
        IProgress<int> started = new Progress<int>(index =>
        {
            if (_runningStage == sourceStage) ReportStageStep(index, steps[index].Expected);
        });
        return new CatalogRun(steps, context, TweakRunner.AsTransactionSteps(steps, context, started.Report));
    }

    private static readonly TimeSpan TestModeStepTime = TimeSpan.FromSeconds(1.2);

    /// <summary>Modo de teste: as mesmas etapas e itens, contra o Windows simulado em memória, sem diário.</summary>
    private async Task<StageReportView> RunCatalogSimulationAsync(bool prepare)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var context = TweakSimulation.Context();
        var steps = prepare ? TweakCatalog.Prepare(context.Profile) : TweakCatalog.Finish(context.Profile);
        BeginStage(prepare ? StageAction.Prepare : StageAction.Finish, steps.Select(step => step.Name).ToArray());
        // Pedido do dono (3 Dez 2026): o tempo real já foi visto; a simulação volta a ser rápida (cerca de 1,2 s por etapa).
        SetWorkflowStatus("");
        for (int index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            ReportStageStep(index, TestModeStepTime);
            await Task.WhenAll(Task.Run(() => TweakRunner.RunStep(step, context)), Task.Delay(TestModeStepTime));
        }
        return StageReport.Build(prepare, context.Outcomes, clock.Elapsed, simulated: true, Loc.T);
    }

    /// <summary>Relatório da etapa na mesma janela de vidro do resultado do Modo de Jogo.</summary>

    private void ShowCompletion(bool simulation, string? notice)
    {
        simulation |= IsOptimizationTestMode || App.StartInOptimizationTestMode;
        if (!simulation && (GameOrFullScreenRunning() || _restartPromptOpen || OwnedWindows.Count != 0 ||
            CurrentPageState().Stage != OptimizationStage.AwaitingSecondRestart)) return;
        _restartPromptOpen = true;
        try
        {
            var dialog = new OptimizationCompleteWindow(simulation, notice) { Owner = this };
            AppForeground.Visibility = Visibility.Hidden;
            try
            {
                ShowAppForPopup();
                dialog.ShowDialog();
            }
            finally
            {
                AppForeground.Visibility = Visibility.Visible;
            }
            if (simulation) return;
            _restartPrompt = _restartPrompt.Apply(RestartChoice.Postpone, DateTimeOffset.UtcNow);
            if (dialog.Choice == RestartChoice.RestartNow && !GameOrFullScreenRunning() &&
                !AnySystemOperationInProgress && CurrentPageState().Stage == OptimizationStage.AwaitingSecondRestart)
                SystemRestart.Request();
        }
        catch (Exception ex)
        {
            LogWorkflowError("Conclusão da otimização", ex);
            SetWorkflowStatus("Reinicie pelo menu Iniciar para concluir a otimização.");
        }
        finally { _restartPromptOpen = false; }
    }

    private void ShowStageReport(StageReportView view)
    {
        ShowAppForPopup();
        GamePickerWindow.ShowReport(this, view.Title,
            view.Rows.Select(row => new GameLaunchRow(row.Icon, row.Text, row.Detail, row.Warn)).ToList(), view.Note,
            view.Rows.Any(row => row.Warn) ? "Ico.Alert" : "Ico.Rocket");
    }

    /// <summary>Confirmação da etapa com o tempo previsto (soma do previsto de cada passo) e o reinício que vem depois.</summary>
    private static string StageConfirmText(bool prepare)
    {
        int minutes;
        try
        {
            var profile = TweakSimulation.Context().Profile;
            minutes = StageReport.ExpectedMinutes(prepare ? TweakCatalog.All(profile) : TweakCatalog.Finish(profile));
        }
        catch (Exception) { minutes = 0; }
        var time = minutes > 0 ? Loc.T(string.Format("Leva cerca de {0} min.", minutes)) + " " : "";
        // A etapa 1 pausa o Windows Update (1.11); quem compra precisa saber antes de confirmar (revisão de 3 Dez 2026).
        var update = prepare ? " " + Loc.T("O Windows Update fica pausado até você religar no Perfil.") : "";
        // O que a etapa 1 instala (Visual C++, DirectX) não sai pelo Desfazer; quem confirma precisa saber (5 Dez 2026).
        var components = prepare ? " " + Loc.T("Componentes que faltarem (Visual C++ e DirectX) são instalados e ficam no PC.") : "";
        return "Salve seus arquivos. Ao concluir, o PC vai reiniciar em 10 segundos. Você poderá adiar. " + time + Loc.T(prepare
            ? "Preparação e otimização rodam em sequência com um reinício no fim. Limita diagnósticos opcionais, a coleta do programa de experiência AMD e a pré-inicialização do Edge. Quando identificados, desativa o agente de telemetria Intel e o início do Apple Devices e deixa o Claude Cowork em início manual. Finalize sincronizações e tarefas antes de continuar. Inclui ajustes de jogos, desativação da Integridade de Memória e limpeza de arquivos e logs. O Perfil restaura os ajustes reversíveis."
            : "O Perfil restaura os ajustes reversíveis.") + components + update;
    }

    /// <summary>Executa na linha da tela e devolve a falha para quem chamou (a trava do ciclo depende disso).</summary>
    private void OnUiThread(Action action)
    {
        Exception? failure = null;
        Dispatcher.Invoke(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>
    /// Relatório da execução: JSON (transação e itens) e texto simples, na pasta de relatórios do app. Devolve o id
    /// sempre; se a gravação falhar, o motivo sai em <paramref name="writeFailure"/> e a etapa não muda de resultado.
    /// </summary>
    private string WriteCatalogReport(string title, string? boot, CatalogRun run, OptimizationTransactionResult transaction,
        string? failure, out string? writeFailure, string? acceptedNote = null)
    {
        var errors = StageReport.FinalOutcomes(run.Context.Outcomes).Where(o => o.Kind == ItemOutcomeKind.Failed)
            .Select(o => $"{o.StepId}/{o.ItemId} (+{o.Retries}) — {o.Detail}").ToArray();
        if (errors.Length > 0) LogWorkflowError(title, new InvalidOperationException(string.Join(Environment.NewLine, errors)));
        var report = Guid.NewGuid().ToString("N");
        writeFailure = null;
        try
        {
            var folder = ReportsFolder;
            // Pasta do usuário, app elevado: grava pelo handle da pasta (auditoria R2).
            var outcomes = run.Context.Outcomes.ToArray();
            SafeUserFiles.WriteAllText(Path.Combine(folder, report + ".json"), JsonSerializer.Serialize(JsonCampos.De(
                ("Date", DateTimeOffset.UtcNow),
                ("Title", title),
                ("Boot", boot),
                ("Succeeded", transaction.Succeeded && errors.Length == 0), ("Retries", outcomes.Sum(o => o.Retries)),
                ("SnapshotId", transaction.Snapshot?.Id),
                ("Steps", run.Steps.Select(step => JsonCampos.De(("Id", step.Id), ("Name", step.Name))).ToArray()),
                ("Items", outcomes.Select(outcome => JsonCampos.De(("StepId", outcome.StepId), ("ItemId", outcome.ItemId), ("Title", outcome.Title), ("Result", outcome.Label), ("Detail", outcome.Detail))).ToArray()),
                ("AppliedIds", transaction.AppliedIds),
                ("RolledBackIds", transaction.RolledBackIds),
                ("RollbackFailures", transaction.RollbackFailures),
                ("FailedActionId", transaction.FailedActionId),
                ("Failure", transaction.Failure),
                ("AcceptedFailures", acceptedNote),
                ("SnapshotStatus", transaction.Snapshot?.Status)
            ), new JsonSerializerOptions { WriteIndented = true }));
            SafeUserFiles.WriteAllText(ReportTextPath(report), TweakReport.ToText(title, run.Steps, outcomes, DateTimeOffset.UtcNow, failure) +
                (acceptedNote is null ? "" : Environment.NewLine + acceptedNote + Environment.NewLine));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            writeFailure = ex.Message;
            LogWorkflowError("Relatório", ex);
        }
        return report;
    }

    private static string ReportsFolder => Path.Combine(AppSettings.Folder, "reports");
    private static string ReportTextPath(string report) => Path.Combine(ReportsFolder, report + ".txt");

    private static OptimizationRunSnapshotStore WorkflowSnapshotStore() =>
        new(Path.Combine(AppSettings.Folder, "reports", "snapshots"));

    /// <summary>Última conferência do snapshot da preparação: a tela redesenha várias vezes por segundo, o disco não precisa.</summary>
    private (string Id, bool Verified, DateTimeOffset At)? _snapshotCheck;

    private bool HasVerifiedPreparationSnapshot(OptimizationLifecycle state)
    {
        var id = state.PreparationSnapshotId;
        if (string.IsNullOrWhiteSpace(id)) return false;
        var now = DateTimeOffset.UtcNow;
        if (_snapshotCheck is { } cached && cached.Id == id && now - cached.At < TimeSpan.FromSeconds(30)) return cached.Verified;
        bool verified;
        try
        {
            var snapshot = WorkflowSnapshotStore().Load(id);
            verified = OptimizationPreparationService.IsVerifiedPreparationSnapshot(snapshot, id);
        }
        catch (Exception) { verified = false; }
        _snapshotCheck = (id, verified, now);
        return verified;
    }
}
