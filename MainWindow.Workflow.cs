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
    /// True while a game launched here is running, or while Windows reports a full-screen
    /// app, a presentation or "busy" (states 2, 3 and 4): the restart notice must not cover it.
    /// </summary>
    private bool GameOrFullScreenRunning()
    {
        if (_launchCts != null) return true;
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
                WorkflowStatus.Text = "Não foi possível reiniciar pelo aplicativo: " + ex.Message + " Reinicie pelo menu Iniciar.";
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
            WorkflowStatus.Text = _optimizationTestSession.IsCompleted
                ? "Simulação concluída. O visual do Modo de Jogo está aberto; o estado real continua intacto."
                : _optimizationTestSession.IsPrepared
                    ? "Preparação simulada. A etapa 2 foi liberada sem reiniciar o computador."
                    : "Modo teste ativo. Comece pela preparação simulada.";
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
            WorkflowStatus.Text = _settings.LoadFailure is { } loadFailure ? "Trava segura: " + loadFailure :
                page.Stage == OptimizationStage.RestartUnconfirmed ? "Não foi possível confirmar o reinício do Windows. Reinicie o PC e abra o app de novo." :
                page.Stage == OptimizationStage.AwaitingSecondRestart ? "Otimização concluída. Reinicie o PC para liberar o Modo de Jogo." :
                page.Stage == OptimizationStage.GameMode && !page.CanActivateGameMode ? "Modo de Jogo já usado nesta inicialização. Reinicie o PC para ativar de novo." :
                page.Stage == OptimizationStage.GameMode ? "Otimização válida por sete dias após a conclusão." :
                page.Stage == OptimizationStage.AwaitingFirstRestart && preparationSnapshotVerified ? "Etapa 1 concluída. Reinicie o PC para liberar a etapa 2." :
                page.Stage == OptimizationStage.Finish && page.CanFinish ? "PC reiniciado. Falta só a etapa 2." :
                state.PreparedAtUtc != null && !preparationSnapshotVerified ? "Snapshot de preparação ausente ou inválido. Inicie uma nova preparação." :
                state.CompletedAtUtc != null ? "Validade encerrada. Inicie uma nova preparação." :
                BtnWorkflowFinish.IsEnabled ? "Reinicialização confirmada. A segunda etapa está disponível." :
                state.PreparedAtUtc != null ? "Preparação salva. Reinicie o Windows e volte a esta página." :
                "Comece pela preparação. O aplicativo só reinicia o computador quando você confirmar.";
            RefreshOptimizationPageState();
            EvaluateRestartPrompt(page);
        }
        catch (Exception ex)
        {
            BtnWorkflowFinish.IsEnabled = false;
            WorkflowStatus.Text = "Não foi possível verificar a inicialização: " + ex.Message;
            RefreshOptimizationPageState();
        }
    }

    private async void WorkflowPrepare_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            _workflowOperationRunning = true;
            RefreshWorkflow();
            try
            {
                await RunWorkflowAnimationAsync(applying: false);
                _optimizationTestSession = _optimizationTestSession.Prepare();
            }
            finally
            {
                _workflowOperationRunning = false;
                RefreshWorkflow();
            }
            return;
        }

        if (_settings.LoadFailure is { } loadFailure)
        {
            WorkflowStatus.Text = "Preparação bloqueada: " + loadFailure;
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
            var selected = WorkflowTweaks();
            if (selected.Count != NexOptimizationCatalog.DefaultWorkflowIds.Count)
                throw new InvalidOperationException("O lote de preparação não corresponde ao catálogo seguro revisado.");
            if (MessageBox.Show(this,
                    "Preparar o PC com o lote seguro do NEX?\n\n• Ativar Modo de Jogo e desativar Game DVR\n• Aplicar transparências, animações e sombras reduzidas\n• Remover o atraso artificial do logon\n\nO estado atual será salvo num snapshot, cada ação será verificada e falhas serão revertidas. Depois, reinicie o Windows para liberar a etapa 2.",
                    "Preparar PC · fase 1", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _workflowOperationRunning = true;
            RefreshWorkflow();
            await RunWorkflowAnimationAsync(applying: false);
            var boot = ReadWorkflowBoot();
            if (string.IsNullOrWhiteSpace(boot)) throw new InvalidOperationException("Identificação da inicialização indisponível.");
            var snapshots = WorkflowSnapshotStore();
            var result = OptimizationPreparationService.Execute(current, DateTimeOffset.UtcNow, boot,
                WorkflowSteps(selected), snapshots, next =>
                {
                    _settings.OptimizationWorkflow = next;
                    try { _settings.Save(); }
                    catch { _settings.OptimizationWorkflow = current; throw; }
                });
            if (!result.Succeeded)
            {
                var recovery = result.Compensation?.Succeeded == true || result.Transaction.RollbackCompleted
                    ? "Os estados capturados foram restaurados e verificados."
                    : "A restauração não foi confirmada: " + string.Join("; ",
                        result.Compensation?.RollbackFailures ?? result.Transaction.RollbackFailures);
                throw new InvalidOperationException((result.Failure ?? "Preparação não concluída.") + " " + recovery);
            }
            foreach (var tweak in selected) tweak.Refresh();
            resultStatus = $"Preparação concluída e verificada. Snapshot: {result.Lifecycle.PreparationSnapshotId}. Reinicie o Windows para liberar a etapa 2.";
        }
        catch (Exception ex)
        {
            resultStatus = "Preparação não concluída: " + ex.Message;
        }
        finally
        {
            _workflowOperationRunning = false;
            RefreshWorkflow();
            if (resultStatus != null) WorkflowStatus.Text = resultStatus;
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
                await RunWorkflowAnimationAsync(applying: true);
                _optimizationTestSession = _optimizationTestSession.Complete();
            }
            catch (Exception ex)
            {
                simulationStatus = "Simulação não concluída: " + ex.Message;
            }
            finally
            {
                _workflowOperationRunning = false;
                RefreshWorkflow();
                if (simulationStatus != null) WorkflowStatus.Text = simulationStatus;
            }
            return;
        }

        if (_settings.LoadFailure is { } loadFailure)
        {
            WorkflowStatus.Text = "Aplicação bloqueada: " + loadFailure;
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
            if (MessageBox.Show(this, "Aplicar o núcleo seguro do NEXT?\n\n• Ativar Modo de Jogo completo\n• Desativar captura do Game DVR\n• Desativar transparências\n• Reduzir animações do Windows\n• Reduzir sombras do Explorer\n• Remover o atraso artificial do logon\n\nOs valores originais serão salvos antes de alterar. Use Restaurar originais para desfazer.", "Aplicar perfil NEX", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            _workflowOperationRunning = true;
            RefreshWorkflow();
            await RunWorkflowAnimationAsync(applying: true);
            var selected = WorkflowTweaks();
            var report = Guid.NewGuid().ToString("N");
            var folder = Path.Combine(AppSettings.Folder, "reports");
            Directory.CreateDirectory(folder);
            var snapshotStore = WorkflowSnapshotStore();
            var sourceById = NexOptimizationCatalog.Actions.ToDictionary(action => action.Id, action => action.SourceId, StringComparer.Ordinal);
            var transaction = OptimizationTransaction.Execute(WorkflowSteps(selected, sourceById), snapshotStore);
            _settings.Save();
            File.WriteAllText(Path.Combine(folder, report + ".json"), JsonSerializer.Serialize(new
            {
                Date = DateTimeOffset.UtcNow,
                Boot = boot,
                transaction.Succeeded,
                SnapshotId = transaction.Snapshot?.Id,
                Actions = selected.Select(tweak => new
                {
                    tweak.Id,
                    SourceId = sourceById.GetValueOrDefault(tweak.Id, tweak.Id)
                }).ToArray(),
                transaction.AppliedIds,
                transaction.RolledBackIds,
                transaction.RollbackFailures,
                transaction.FailedActionId,
                transaction.Failure,
                SnapshotStatus = transaction.Snapshot?.Status
            }, new JsonSerializerOptions { WriteIndented = true }));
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
            resultStatus = "Otimização concluída e verificada. Reinicie o PC para liberar o Modo de Jogo. Relatório: " + report + ".";
        }
        catch (Exception ex)
        {
            resultStatus = "Fluxo não concluído: " + ex.Message + " Ajustes já aplicados podem ser desfeitos em Restaurar originais.";
        }
        finally
        {
            _workflowOperationRunning = false;
            RefreshWorkflow();
            if (resultStatus != null) WorkflowStatus.Text = resultStatus;
        }
    }

    private static List<Tweak> WorkflowTweaks()
    {
        var ids = NexOptimizationCatalog.DefaultWorkflowIds.ToHashSet(StringComparer.Ordinal);
        return WindowsTweaks.All().Where(tweak => ids.Contains(tweak.Id)).ToList();
    }

    private IEnumerable<OptimizationTransactionStep> WorkflowSteps(
        IEnumerable<Tweak> tweaks,
        IReadOnlyDictionary<string, string>? sourceById = null)
    {
        sourceById ??= NexOptimizationCatalog.Actions.ToDictionary(
            action => action.Id, action => action.SourceId, StringComparer.Ordinal);
        return tweaks.Select(tweak => new OptimizationTransactionStep(
            tweak.Id,
            sourceById.GetValueOrDefault(tweak.Id, tweak.Id),
            tweak.CaptureState,
            () => tweak.Write(true, _settings),
            () => tweak.Read() == true,
            tweak.RestoreState,
            before => string.Equals(tweak.CaptureState(), before, StringComparison.Ordinal))).ToArray();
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
