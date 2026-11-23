using System.IO;
using System.Management;
using System.Text.Json;
using System.Windows;

namespace ResetExplode;

public partial class MainWindow
{
    private string? _workflowBootId;
    private bool _workflowOperationRunning;

    private string? ReadWorkflowBoot()
    {
        if (_workflowBootId != null) return _workflowBootId;
        // Chamado a cada atualização da tela: uma falha do WMI não pode derrubar o app
        // nem ser repetida a cada segundo. Sem leitura, nada é liberado.
        if (DateTimeOffset.UtcNow - _workflowBootFailedAt < TimeSpan.FromSeconds(15)) return null;
        try
        {
            using var query = new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem");
            using var results = query.Get();
            foreach (ManagementObject item in results)
                using (item) { _workflowBootId = item["LastBootUpTime"]?.ToString(); break; }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            _workflowBootId = null;
        }
        if (_workflowBootId == null) _workflowBootFailedAt = DateTimeOffset.UtcNow;
        return _workflowBootId;
    }

    private DateTimeOffset _workflowBootFailedAt = DateTimeOffset.MinValue;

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
                    ? "Otimização concluída. Reinicie o PC para liberar o Modo de Jogo."
                    : "Etapa 1 concluída. Reinicie o PC para liberar a etapa 2.";
                var window = new RestartPromptWindow(message) { Owner = this };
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
            BtnWorkflowPrepare.IsEnabled = page.CanPrepare;
            BtnWorkflowFinish.IsEnabled = page.CanFinish;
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
            BtnWorkflowPrepare.IsEnabled = page.CanPrepare;
            BtnWorkflowFinish.IsEnabled = page.CanFinish;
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
            BtnWorkflowFinish.IsEnabled = false;
            SetWorkflowStatus("Não foi possível verificar a inicialização: " + ex.Message);
            RefreshOptimizationPageState();
        }
    }

    /// <summary>A linha de estado da página: curta na tela, o texto inteiro na dica.</summary>
    private void SetWorkflowStatus(string text)
    {
        WorkflowStatus.Text = text;
        WorkflowStatus.ToolTip = text.Length > 60 ? text : null;
    }

    private async void WorkflowPrepare_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            _workflowOperationRunning = true;
            RefreshWorkflow();
            bool simulated = false;
            string? simulationStatus = null;
            try
            {
                await RunCatalogSimulationAsync(prepare: true);
                _optimizationTestSession = _optimizationTestSession.Prepare();
                simulated = true;
            }
            catch (Exception ex)
            {
                simulationStatus = "Simulação não concluída: " + ex.Message;
            }
            finally
            {
                await EndStageAsync(simulated);
                _workflowOperationRunning = false;
                RefreshWorkflow();
                if (simulationStatus != null) SetWorkflowStatus(simulationStatus);
            }
            return;
        }

        if (_settings.LoadFailure is { } loadFailure)
        {
            SetWorkflowStatus("Preparação bloqueada: " + loadFailure);
            RefreshWorkflow();
            return;
        }

        string? resultStatus = null;
        try
        {
            var current = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
            if (!current.CanStartNewCycle(DateTimeOffset.UtcNow))
            {
                RefreshWorkflow();
                return;
            }
            var recorder = RequireJournal();
            if (!GlassDialog.Ask(this, "Etapa 1 · Preparar", "O estado atual é salvo antes. Tudo pode ser desfeito.", "PREPARAR")) return;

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
                    _settings.OptimizationWorkflow = next;
                    try { _settings.Save(); }
                    catch { _settings.OptimizationWorkflow = current; throw; }
                })));
            var report = WriteCatalogReport("ETAPA 1 · PREPARAR", boot, run, result.Transaction, result.Failure);
            if (!result.Succeeded)
            {
                var recovery = result.Compensation?.Succeeded == true || result.Transaction.RollbackCompleted
                    ? "Os estados capturados foram restaurados e verificados."
                    : "A restauração não foi confirmada: " + string.Join("; ",
                        result.Compensation?.RollbackFailures ?? result.Transaction.RollbackFailures);
                throw new InvalidOperationException((result.Failure ?? "Preparação não concluída.") + " " + recovery + " Relatório: " + report + ".");
            }
            foreach (var tweak in _tweaks) tweak.Refresh();
            resultStatus = null; // o botão 1 vira CONCLUÍDO e a linha pede o reinício
        }
        catch (Exception ex)
        {
            resultStatus = "Preparação não concluída: " + ex.Message;
        }
        finally
        {
            await EndStageAsync(resultStatus == null);
            _workflowOperationRunning = false;
            RefreshWorkflow();
            if (resultStatus != null) SetWorkflowStatus(resultStatus);
        }
    }

    private async void WorkflowFinish_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            _workflowOperationRunning = true;
            RefreshWorkflow();
            string? simulationStatus = null;
            try
            {
                await RunCatalogSimulationAsync(prepare: false);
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
                RefreshWorkflow();
                if (simulationStatus != null) SetWorkflowStatus(simulationStatus);
            }
            return;
        }

        if (_settings.LoadFailure is { } loadFailure)
        {
            SetWorkflowStatus("Aplicação bloqueada: " + loadFailure);
            RefreshWorkflow();
            return;
        }

        var state = _settings.OptimizationWorkflow ?? new();
        string? resultStatus = null;
        try
        {
            var boot = ReadWorkflowBoot();
            if (state.CompletedAtUtc != null || !state.CanFinish(boot, DateTimeOffset.UtcNow))
                throw new InvalidOperationException("Conclua a preparação verificada e reinicie o Windows primeiro.");
            if (!HasVerifiedPreparationSnapshot(state))
                throw new InvalidOperationException("Snapshot da preparação ausente ou inválido; rode Preparar PC novamente.");
            var recorder = RequireJournal();
            if (!GlassDialog.Ask(this, "Etapa 2 · Otimizar", "Os valores originais são salvos antes. Tudo pode ser desfeito.", "OTIMIZAR")) return;
            _workflowOperationRunning = true;
            RefreshWorkflow();
            BeginStage(StageAction.Finish, TweakCatalog.FinishNames);
            ReportStageStep(0, TimeSpan.FromSeconds(20)); // leitura do PC e captura dos valores atuais
            var run = await CatalogRunAsync(recorder, (profile, _) => TweakCatalog.Finish(profile));
            var snapshotStore = WorkflowSnapshotStore();
            var transaction = await Task.Run(() => OptimizationTransaction.Execute(run.TransactionSteps, snapshotStore));
            _settings.Save();
            var report = WriteCatalogReport("ETAPA 2 · OTIMIZAR", boot, run, transaction, transaction.Failure);
            if (!transaction.Succeeded)
            {
                var rollback = transaction.RollbackCompleted
                    ? "As ações já executadas foram restauradas."
                    : "A restauração teve falhas: " + string.Join("; ", transaction.RollbackFailures);
                throw new InvalidOperationException($"Falha em {transaction.FailedActionId}: {transaction.Failure} {rollback} Relatório: {report}.");
            }
            OptimizationLifecycle previous = _settings.OptimizationWorkflow ?? new OptimizationLifecycle();
            _settings.OptimizationWorkflow = state.Complete(DateTimeOffset.UtcNow, boot!, report, verified: true);
            try { _settings.Save(); } catch { _settings.OptimizationWorkflow = previous; throw; }
            foreach (var tweak in _tweaks) tweak.Refresh();
            RefreshWorkflow();
            resultStatus = null; // o botão 2 vira CONCLUÍDO e a linha pede o reinício
        }
        catch (Exception ex)
        {
            resultStatus = "Fluxo não concluído: " + ex.Message + " Para desfazer: Conta › Desfazer otimização.";
        }
        finally
        {
            await EndStageAsync(resultStatus == null);
            _workflowOperationRunning = false;
            RefreshWorkflow();
            if (resultStatus != null) SetWorkflowStatus(resultStatus);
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
            : throw new InvalidOperationException("O diário de alterações não está disponível; abra o BLACK HOLE como administrador. Nada foi alterado.");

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
        var context = new TweakContext(accessor, recorder, profile, new WindowsTweakSystem(accessor));
        IProgress<int> started = new Progress<int>(index => ReportStageStep(index, steps[index].Expected));
        return new CatalogRun(steps, context, TweakRunner.AsTransactionSteps(steps, context, started.Report));
    }

    /// <summary>Modo de teste: as mesmas etapas e itens, contra o Windows simulado em memória, sem diário.</summary>
    private async Task RunCatalogSimulationAsync(bool prepare)
    {
        var context = TweakSimulation.Context();
        var steps = prepare ? TweakCatalog.Prepare(context.Profile) : TweakCatalog.Finish(context.Profile);
        BeginStage(prepare ? StageAction.Prepare : StageAction.Finish, steps.Select(step => step.Name).ToArray());
        var delay = TimeSpan.FromMilliseconds(480);
        for (int index = 0; index < steps.Count; index++)
        {
            ReportStageStep(index, delay);
            var step = steps[index];
            await Task.WhenAll(Task.Run(() => TweakRunner.RunStep(step, context)), Task.Delay(delay));
        }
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

    /// <summary>Relatório da execução: JSON (transação e itens) e texto simples, na pasta de relatórios do app.</summary>
    private static string WriteCatalogReport(string title, string? boot, CatalogRun run, OptimizationTransactionResult transaction, string? failure)
    {
        var report = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(AppSettings.Folder, "reports");
        Directory.CreateDirectory(folder);
        var outcomes = run.Context.Outcomes.ToArray();
        File.WriteAllText(Path.Combine(folder, report + ".json"), JsonSerializer.Serialize(new
        {
            Date = DateTimeOffset.UtcNow,
            Title = title,
            Boot = boot,
            transaction.Succeeded,
            SnapshotId = transaction.Snapshot?.Id,
            Steps = run.Steps.Select(step => new { step.Id, step.Name }).ToArray(),
            Items = outcomes.Select(outcome => new { outcome.StepId, outcome.ItemId, outcome.Title, Result = outcome.Label, outcome.Detail }).ToArray(),
            transaction.AppliedIds,
            transaction.RolledBackIds,
            transaction.RollbackFailures,
            transaction.FailedActionId,
            transaction.Failure,
            SnapshotStatus = transaction.Snapshot?.Status
        }, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(folder, report + ".txt"), TweakReport.ToText(title, run.Steps, outcomes, DateTimeOffset.UtcNow, failure));
        return report;
    }

    private static OptimizationRunSnapshotStore WorkflowSnapshotStore() =>
        new(Path.Combine(AppSettings.Folder, "reports", "snapshots"));

    private static bool HasVerifiedPreparationSnapshot(OptimizationLifecycle state)
    {
        if (string.IsNullOrWhiteSpace(state.PreparationSnapshotId)) return false;
        try
        {
            var snapshot = WorkflowSnapshotStore().Load(state.PreparationSnapshotId);
            return OptimizationPreparationService.IsVerifiedPreparationSnapshot(snapshot, state.PreparationSnapshotId);
        }
        catch { return false; }
    }
}
