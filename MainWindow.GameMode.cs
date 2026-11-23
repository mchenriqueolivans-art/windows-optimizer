using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ResetExplode;

/// <summary>
/// Botão MODO DE JOGO: escolhe o jogo (uma vez, lembrado), lê os programas abertos, planeja
/// (<see cref="GameModePlanner"/>) e executa (<see cref="GameModeExecutor"/>), depois libera memória e limpa o cache
/// de DNS. Uma vez por inicialização (<see cref="OptimizationLifecycle.UseGameMode"/>). No modo de teste só planeja
/// e mostra o que fecharia; nada é fechado.
/// </summary>
public partial class MainWindow
{
    /// <summary>No modo de teste a escolha fica só na memória: a cópia de conferência não grava o settings.json real.</summary>
    private string? _testModeGameKey;

    private string? GameModeGameKey
    {
        get => IsOptimizationTestMode ? _testModeGameKey : _settings.GameModeGameKey;
        set
        {
            if (IsOptimizationTestMode) { _testModeGameKey = value; return; }
            _settings.GameModeGameKey = value;
            _settings.Save();
        }
    }

    /// <summary>Lê a biblioteca e o jogo aberto agora (só leitura) e monta a lista de escolha.</summary>
    private async Task<IReadOnlyList<GamePickerItem>> ReadGameChoicesAsync() => await Task.Run(() =>
    {
        List<LibGame> library;
        try { library = GameLibrary.Scan(_settings.CustomGames); }
        catch (Exception) { library = new(); }
        RunningGame? running = null;
        try
        {
            running = RunningGameDetector.Detect(new WindowsProcessSource(), library.Select(game => game.ToIdentity()).ToList(),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        }
        catch (Exception) { }
        return GamePicker.Build(library, running);
    });

    /// <summary>
    /// O jogo lembrado; se não houver (ou sumiu), abre a escolha. Game nulo = a pessoa não escolheu.
    /// Library = os jogos instalados, para o planejador reconhecer "outro jogo".
    /// </summary>
    private async Task<(GamePickerItem? Game, IReadOnlyList<GameIdentity> Library)> ResolveGameAsync(bool forcePick)
    {
        var choices = await ReadGameChoicesAsync();
        var library = choices.Where(item => !item.Key.StartsWith(GamePicker.RunningKeyPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.ToIdentity()).ToList();
        if (!forcePick && GamePicker.Resolve(GameModeGameKey, choices, File.Exists) is { } remembered) return (remembered, library);
        var picked = GamePickerWindow.Pick(this, choices, GameModeGameKey);
        if (picked is null) return (null, library);
        try { GameModeGameKey = picked.Key; }
        catch (Exception ex) { SetWorkflowStatus("Jogo escolhido, mas não foi possível lembrar: " + ex.Message); }
        return (picked, library);
    }

    private async void SwapGame_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        BtnSwapGame.IsEnabled = false;
        try
        {
            if ((await ResolveGameAsync(forcePick: true)).Game is { } game) SetWorkflowStatus("Jogo: " + game.Name + ".");
        }
        finally { BtnSwapGame.IsEnabled = true; }
    }

    /// <summary>"Trocar jogo" só aparece com o Modo de Jogo liberado (o que não dá para usar agora não aparece).</summary>
    private void SyncSwapGameButton() =>
        BtnSwapGame.Visibility = BtnOptimize.IsEnabled && _runningStage == StageAction.None ? Visibility.Visible : Visibility.Collapsed;

    private static GameModeInput CollectGameModeInput(GameIdentity game, IReadOnlyList<GameIdentity> library)
    {
        var (total, free) = Optimizer.MemoryStatus();
        int session;
        using (var self = Process.GetCurrentProcess()) session = self.SessionId;
        return GameModeInputCollector.Collect(game, new WindowsProcessSource(), new WindowsDefaultBrowser(),
            new WindowsVoiceCallDetector(), new WindowsStreamingDetector(), Environment.ProcessId, session, total, free,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), library);
    }

    private async void BtnOptimize_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        BtnOptimize.IsEnabled = false; // enquanto lê a biblioteca e a escolha está aberta
        GamePickerItem? game;
        IReadOnlyList<GameIdentity> library;
        try
        {
            (game, library) = await ResolveGameAsync(forcePick: false);
        }
        finally { RefreshWorkflow(); }
        if (game is null) return;
        if (IsOptimizationTestMode) { await SimulateGameModeAsync(game.ToIdentity(), library); return; }

        GameModePlan plan;
        try { plan = await Task.Run(() => GameModePlanner.Plan(CollectGameModeInput(game.ToIdentity(), library))); }
        catch (Exception ex)
        {
            SetWorkflowStatus("Modo de Jogo não iniciado: " + ex.Message);
            return;
        }
        var wouldClose = GameModeText.WouldClose(plan);
        var question = wouldClose.Count == 0
            ? $"{game.Name}: nada precisa fechar. A memória é liberada e o cache de DNS limpo."
            : $"{game.Name}. Fecha: {GameModeText.List(wouldClose)}. Salve o que estiver aberto.";
        if (!GlassDialog.Ask(this, "Modo de Jogo", question, "ATIVAR")) return;

        // O Modo de Jogo roda uma vez por inicialização: o uso é gravado antes de agir,
        // e nada é executado se a gravação falhar.
        var previousWorkflow = _settings.OptimizationWorkflow;
        try
        {
            var lifecycle = previousWorkflow ?? new OptimizationLifecycle();
            var boot = ReadWorkflowBoot();
            if (string.IsNullOrWhiteSpace(boot))
                throw new InvalidOperationException("Não foi possível confirmar a inicialização atual do Windows.");
            _settings.OptimizationWorkflow = lifecycle.UseGameMode(boot, DateTimeOffset.UtcNow);
            _settings.Save();
        }
        catch (Exception ex)
        {
            // Nada foi executado: o uso não pode ficar marcado em memória nem ser salvo depois.
            _settings.OptimizationWorkflow = previousWorkflow;
            SetWorkflowStatus("Modo de Jogo não iniciado: " + ex.Message);
            RefreshWorkflow();
            return;
        }

        _gameModeRunning = true;
        BeginStage(StageAction.GameMode);
        GameModeResult? result = null;
        string? failure = null;
        try
        {
            ReportStageText("Fechando programas");
            var executor = new GameModeExecutor(new WindowsProcessCloser(), new WindowsVmController(), afterSteps: GameModeAfterSteps());
            result = await Task.Run(() => executor.Execute(plan));
        }
        catch (Exception ex) { failure = ex.Message; }
        finally
        {
            await EndStageAsync(failure is null);
            _gameModeRunning = false;
            RefreshWorkflow(); // mantém o botão bloqueado até o próximo reinício
        }

        SetWorkflowStatus(result is null ? "Modo de Jogo interrompido: " + failure : GameModeText.ResultLine(result));
        WorkflowStatus.ToolTip = result?.Summary;
    }

    /// <summary>As duas etapas que o executor deixa para o fim: liberar memória e limpar o cache de DNS.</summary>
    private IReadOnlyList<GameModeAfterStep> GameModeAfterSteps() => new[]
    {
        new GameModeAfterStep(GameModeSteps.FreeMemory, "Liberar memória", () =>
        {
            Dispatcher.InvokeAsync(() => ReportStageText("Liberando memória"));
            var memory = Optimizer.CleanMemory();
            return new GameModeAfterStepOutcome(true,
                memory.StandbyPurged ? $"{memory.Trimmed} processos enxugados; lista de espera limpa."
                                     : $"{memory.Trimmed} processos enxugados; lista de espera não limpa: {memory.StandbyError}",
                memory.FreedBytes);
        }),
        new GameModeAfterStep(GameModeSteps.FlushDns, "Limpar o cache de DNS", () =>
        {
            Dispatcher.InvokeAsync(() => ReportStageText("Limpando o cache de DNS"));
            var run = _dnsCacheEngine.Execute(confirmed: true, dryRun: false, testModeEnabled: false);
            return new GameModeAfterStepOutcome(run.Status == NexDnsCacheRunStatus.Flushed, run.Message);
        }),
    };

    /// <summary>Simulação: lê e planeja de verdade (só leitura), mostra o que fecharia e não fecha nada.</summary>
    private async Task SimulateGameModeAsync(GameIdentity game, IReadOnlyList<GameIdentity> library)
    {
        _gameModeRunning = true;
        BeginStage(StageAction.GameMode);
        IReadOnlyList<string>? wouldClose = null;
        string? failure = null;
        try
        {
            ReportStageText("Lendo programas abertos");
            var plan = await Task.Run(() => GameModePlanner.Plan(CollectGameModeInput(game, library)));
            await Task.Delay(600);
            wouldClose = GameModeText.WouldClose(plan);
            _optimizationTestSession = _optimizationTestSession.UseGameMode();
        }
        catch (Exception ex) { failure = ex.Message; }
        finally
        {
            await EndStageAsync(failure is null);
            _gameModeRunning = false;
            RefreshWorkflow();
        }

        if (wouldClose is null)
        {
            SetWorkflowStatus("Simulação não concluída: " + failure);
            return;
        }
        SetWorkflowStatus(GameModeText.PreviewLine(wouldClose));
        GlassDialog.Tell(this, "Simulação do Modo de Jogo",
            wouldClose.Count == 0
                ? $"{game.Name}: nada seria fechado. Nada foi fechado."
                : $"{game.Name}. Fecharia: {GameModeText.List(wouldClose, 12)}. Nada foi fechado.");
    }
}
