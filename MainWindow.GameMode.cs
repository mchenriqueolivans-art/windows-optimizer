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
        try { library = GameLibrary.Scan(CustomGamesForScan()); }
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

    /// <summary>No modo de teste os jogos adicionados pelo .exe ficam só na memória (o settings.json real não muda).</summary>
    private readonly List<CustomGame> _testCustomGames = new();

    private List<CustomGame> CustomGamesForScan() =>
        IsOptimizationTestMode ? _settings.CustomGames.Concat(_testCustomGames).ToList() : _settings.CustomGames.ToList();

    /// <summary>
    /// "Adicionar outro jogo" da biblioteca: guarda o .exe escolhido como jogo manual (nome da lista de jogos conhecidos ou do
    /// arquivo). Só grava a configuração; não abre nem altera o jogo. Nulo = não é um .exe que existe ou não deu para guardar.
    /// </summary>
    private GamePickerItem? AddCustomGame(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !Path.IsPathFullyQualified(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(exe)) return null;
        var name = KnownGames.Find(Path.GetFileName(exe))?.Title ?? Path.GetFileNameWithoutExtension(exe);
        var list = IsOptimizationTestMode ? _testCustomGames : _settings.CustomGames;
        if (!list.Concat(_settings.CustomGames).Any(g => string.Equals(g.Exe, exe, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(new CustomGame { Name = name, Exe = exe });
            if (!IsOptimizationTestMode)
            {
                try { _settings.Save(); }
                catch (Exception ex)
                {
                    list.RemoveAll(g => string.Equals(g.Exe, exe, StringComparison.OrdinalIgnoreCase));
                    SetWorkflowStatus("Não foi possível guardar o jogo: " + ex.Message);
                    return null;
                }
            }
        }
        else name = list.Concat(_settings.CustomGames).First(g => string.Equals(g.Exe, exe, StringComparison.OrdinalIgnoreCase)).Name is { Length: > 0 } n ? n : name;
        return new GamePickerItem("Manual:" + exe, name, "Manual", exe, Path.GetDirectoryName(exe), false);
    }

    /// <summary>
    /// O jogo como o planejador o vê. "Jogo de navegador": o navegador padrão (mantido e priorizado; o resto fecha).
    /// Nulo = jogo de navegador sem navegador padrão definido.
    /// </summary>
    private static GameIdentity? IdentityFor(GamePickerItem game)
    {
        if (!GamePicker.IsBrowserKey(game.Key)) return game.ToIdentity();
        var browserExe = new WindowsDefaultBrowser().ExecutablePath();
        return string.IsNullOrWhiteSpace(browserExe) ? null
            : new GameIdentity("Jogo de navegador", "Navegador", browserExe, Path.GetDirectoryName(browserExe));
    }

    /// <summary>Os jogos instalados (sem o "aberto agora" solto e sem o navegador), para o planejador reconhecer "outro jogo".</summary>
    private static List<GameIdentity> LibraryOf(IReadOnlyList<GamePickerItem> choices) =>
        choices.Where(item => !item.Key.StartsWith(GamePicker.RunningKeyPrefix, StringComparison.OrdinalIgnoreCase)
                && !GamePicker.IsBrowserKey(item.Key))
            .Select(item => item.ToIdentity()).ToList();

    /// <summary>
    /// O que precisa estar fechado antes do Modo de Jogo (ele reinicia o vídeo no fim): jogo aberto, OBS e Riot Client.
    /// Só leitura. Se a leitura falhar, não trava (lista vazia), como o resto do Modo de Jogo.
    /// </summary>
    private async Task<IReadOnlyList<string>> MustCloseBeforeGameModeAsync()
    {
        string? running = null;
        try
        {
            running = (await ReadGameChoicesAsync()).FirstOrDefault(c =>
                c.Key.StartsWith(GamePicker.RunningKeyPrefix, StringComparison.OrdinalIgnoreCase) && !GamePicker.IsBrowserKey(c.Key))?.Name;
        }
        catch (Exception) { }
        var names = new List<string>();
        try { names = await Task.Run(() => new WindowsProcessSource().Snapshot().Select(p => p.Name).ToList()); }
        catch (Exception) { }
        return GpuDriverReset.MustClose(running, names);
    }

    private static GameModeInput CollectGameModeInput(GameIdentity game, IReadOnlyList<GameIdentity> library)
    {
        var (total, free) = Optimizer.MemoryStatus();
        int session;
        using (var self = Process.GetCurrentProcess()) session = self.SessionId;
        return GameModeInputCollector.Collect(game, new WindowsProcessSource(), new WindowsDefaultBrowser(),
            new WindowsVoiceCallDetector(), new WindowsStreamingDetector(), Environment.ProcessId, session, total, free,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), library) with
        { ServiceHosts = BackgroundInventory.ServiceHosts() };
    }

    /// <summary>Linha de estado (e dica) que fica depois do Modo de Jogo. Told = a pessoa já viu um aviso sobre isso.</summary>
    private sealed record GameModeOutcome(string? Status, string? Tip = null, bool Told = false);

    /// <summary>Cartão MODO DE JOGO da visão antiga: abre a mesma janela do cartão do menu.</summary>
    private void BtnOptimize_Click(object sender, RoutedEventArgs e) => OpenGameModeLauncher();

    /// <summary>
    /// Roda o Modo de Jogo para o jogo escolhido na janela (o INICIAR de lá é a confirmação: ela mostrou o que vai acontecer).
    /// Confere de novo o que precisa estar fechado e planeja de novo agora, com os programas abertos neste momento.
    /// </summary>
    private async Task<GameModeOutcome> RunGameModeAsync(GamePickerItem game, IReadOnlyList<GameIdentity> library)
    {
        // O vídeo reinicia sozinho no fim. Com jogo, OBS ou Riot Client aberto (3 Dez 2026, "mais inteligente"): em vez de
        // recusar, roda todo o resto e só pula o reinício do vídeo, que é o que derrubaria o jogo ou a captura.
        var mustClose = await MustCloseBeforeGameModeAsync();
        var resetVideo = mustClose.Count == 0;
        if (IdentityFor(game) is not { } identity)
            return new("Jogo de navegador: não encontrei o navegador padrão. Defina um navegador padrão no Windows.");
        if (IsOptimizationTestMode)
        {
            var simulated = await SimulateGameModeAsync(game.Name, identity, library);
            if (!resetVideo) AddReportRow(new GameLaunchRow("Ico.Monitor", GameModePanelText.VideoKept(mustClose)));
            return simulated;
        }

        GameModePlan plan;
        try { plan = await Task.Run(() => GameModePlanner.Plan(CollectGameModeInput(identity, library))); }
        catch (Exception ex) { return new("Modo de Jogo não iniciado: " + ex.Message); }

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
            return new("Modo de Jogo não iniciado: " + ex.Message);
        }

        _gameModeRunning = true;
        _lastTempClean = null;
        BeginStage(StageAction.GameMode);
        GameModeResult? result = null;
        string? failure = null;
        try
        {
            ReportStageText("Fechando programas");
            var executor = new GameModeExecutor(new WindowsProcessCloser(), new WindowsVmController(), afterSteps: GameModeAfterSteps(resetVideo));
            result = await Task.Run(() => executor.Execute(plan));
            ReportStageText("Aguarde a estabilização do PC");
            var cpu = new CpuLoadSampler();
            cpu.Sample();
            int stable = 0;
            for (int i = 0; i < 30 && stable < 3; i++)
            {
                await Task.Delay(1000);
                if (cpu.Sample() is not double load) break;
                stable = load < 40 ? stable + 1 : 0;
            }
        }
        catch (Exception ex) { failure = ex.Message; }
        finally
        {
            await EndStageAsync(failure is null);
            _gameModeRunning = false;
        }
        if (result is not null)
        {
            var problems = result.AfterSteps.Where(s => s.State == GameModeStepState.Failed).Select(s => s.Id + " — " + s.Detail)
                .Concat(result.Items.Where(i => i.Outcome == ResetExplode.GameModeOutcome.Failed).Select(i => i.Action + " — " + i.Detail)).ToArray();
            if (problems.Length > 0) LogWorkflowError("Modo de Jogo", new InvalidOperationException(string.Join(Environment.NewLine, problems)));
            _gameResult = ResultReport(result, plan);
            if (!resetVideo) AddReportRow(new GameLaunchRow("Ico.Monitor", GameModePanelText.VideoKept(mustClose)));
            // Dono, 14 Dez 2026: no Fortnite, o relatório também mostra o que segura o FPS no menu do jogo (só leitura).
            if (game.Name.Contains("Fortnite", StringComparison.OrdinalIgnoreCase))
                foreach (var tip in FortniteTips()) AddReportRow(tip);
            _ = StartGamePriority(game, identity);
            AddReportRow(new GameLaunchRow("Ico.Monitor", "O HIDRA vai monitorar por 1 minuto em segundo plano e encerrar."));
            // Dono, 14 Dez 2026: com o Modo de Jogo ligado, o HIDRA e o launcher fecham para a gameplay ficar mais fluida.
            _ = Dispatcher.InvokeAsync(() => CloseForGameplayAsync(identity, library, plan, result), System.Windows.Threading.DispatcherPriority.Background);
        }
        return result is null ? new("Modo de Jogo interrompido: " + failure)
            : new(GameModeText.ResultLine(result) + (_lastTempClean is { } cleaned ? " " + cleaned : ""), result.Summary);
    }

    /// <summary>Linha medida da última limpeza de temporários do Modo de Jogo (arquivos, tamanho e o que ficou).</summary>
    private string? _lastTempClean;

    private CancellationTokenSource? _priorityWatch;

    /// <summary>
    /// Prioridade do jogo escolhido: aplica já se estiver aberto e, se não, espera ele abrir (durante o monitoramento, sem ícone na
    /// bandeja). Normal sobe para Acima do normal; Alta (etapa 2) fica. A linha do relatório mostra o que de fato aconteceu.
    /// </summary>
    private Task StartGamePriority(GamePickerItem game, GameIdentity identity)
    {
        _priorityWatch?.Cancel();
        var package = GameLibrary.PackageExecutables(new LibGame { Name = game.Name, InstallDir = identity.InstallDir ?? "", ExePath = identity.ExePath });
        var names = GamePriority.ProcessNames(package);
        if (names.Count == 0) return Task.CompletedTask;
        var mainName = identity.ExePath is { Length: > 0 } exe ? Path.GetFileNameWithoutExtension(exe) : null;
        var seen = new HashSet<int>();
        var all = GamePriority.ApplyToRunning(names, seen);
        SetPriorityRow(GamePriority.Describe(all));
        if (mainName is not null && all.Any(change => change.Process.Equals(mainName, StringComparison.OrdinalIgnoreCase))) return Task.CompletedTask;
        var watch = _priorityWatch = new CancellationTokenSource();
        return Task.Run(() => GamePriority.WatchAsync(names, mainName, TimeSpan.FromMinutes(2), seen, all, changes =>
            Dispatcher.BeginInvoke(() =>
            {
                var line = GamePriority.Describe(changes);
                SetPriorityRow(line);
                SetWorkflowStatus(game.Name + ": " + line);
            }), watch.Token));
    }

    /// <summary>Avisos do Fortnite para o relatório do Modo de Jogo (título + passo a passo). Só lê o arquivo do jogo.</summary>
    private static IEnumerable<GameLaunchRow> FortniteTips()
    {
        try
        {
            return PcDiagnostics.AnalyzeFortnite(FortniteConfig.Read(), PcDiagnosticsCollector.CurrentMonitor(), TimerTuning.IntegratedGraphicsOnly)
                .Where(f => f.Severity == DiagnosticSeverity.Warning)
                .Select(f => new GameLaunchRow("Ico.Monitor", Loc.T(f.Title), f.HowTo is { } how ? Loc.T(how) : null, Warn: true))
                .ToList();
        }
        catch { return Array.Empty<GameLaunchRow>(); }
    }

    // A janela e a bandeja somem antes da observação. Nenhuma tarefa residente é instalada.
    private async Task CloseForGameplayAsync(GameIdentity game, IReadOnlyList<GameIdentity> library,
        GameModePlan plan, GameModeResult result)
    {
        await Task.Delay(3500);
        _exiting = true;
        _timer.Stop();
        foreach (Window owned in OwnedWindows.Cast<Window>().ToArray()) owned.Close();
        Hide();
        _tray?.Dispose();
        _tray = null;
        var clock = Stopwatch.StartNew();
        _ = Task.Run(LauncherPass.CloseLauncher);
        try
        {
            await Task.Run(async () =>
            {
                var source = new WindowsProcessSource();
                var cpu = new CpuLoadSampler();
                var watch = new GameMinuteWatch();
                var observed = new HashSet<(int, DateTime?)>();
                var paths = plan.Decisions.Where(d => result.Items.Any(i => i.Pid == d.Process.Pid &&
                    i.Outcome == ResetExplode.GameModeOutcome.Closed)).Select(d => d.Process.ExePath)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var helpers = plan.ToCloseWindowless.Where(d => d.Rule == GameModeRules.ClosablePrefix + "auxiliar")
                    .Select(d => (d.Process.Pid, d.Process.StartTimeUtc)).ToHashSet();
                void TrackReturn(ProcessSnapshot p)
                {
                    if (helpers.Contains((p.Pid, p.StartTimeUtc)) && (p.ListensOnTcp != false || p.HasVisibleWindow))
                        observed.Add((p.Pid, p.StartTimeUtc));
                    if (p.Owner != ProcessOwner.CurrentUser || p.StartTimeUtc == null || string.IsNullOrEmpty(p.ExePath)
                        || !paths.Contains(p.ExePath)) return;
                    if (p.HasVisibleWindow) observed.Add((p.Pid, p.StartTimeUtc));
                }
                while (clock.Elapsed < GameMinuteWatch.Duration)
                {
                    var snapshot = source.Snapshot();
                    foreach (var p in snapshot) TrackReturn(p);
                    var running = snapshot.FirstOrDefault(p => p.Owner == ProcessOwner.CurrentUser &&
                        p.StartTimeUtc != null && (GameModeCatalog.SamePath(p.ExePath, game.ExePath) ||
                        GameModeCatalog.IsUnder(p.ExePath, game.InstallDir)));
                    watch.Track(running, cpu.Sample);
                    // Só a leitura de CPU é feita a cada segundo. Não enumerar todos os processos nessa frequência.
                    for (int i = 0; i < 5 && clock.Elapsed < GameMinuteWatch.Duration; i++)
                    {
                        var wait = watch.NextDelay(clock.Elapsed);
                        if (wait <= TimeSpan.Zero) break;
                        await Task.Delay(wait);
                        if (!watch.Sampling) break;
                        watch.Sample(cpu.Sample());
                    }
                }
                if (paths.Count == 0) return;
                var current = GameModePlanner.Plan(CollectGameModeInput(game, library));
                foreach (var decision in current.Decisions) TrackReturn(decision.Process);
                var retry = GameModePlanner.Reopened(plan, result, current, observed);
                if (retry.HasNoActions) return;
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var pass = new GameModeExecutor(new WindowsProcessCloser(), new WindowsVmController()).Execute(retry, limit.Token);
                if (pass.Items.Any(i => i.Outcome == ResetExplode.GameModeOutcome.Failed))
                    throw new InvalidOperationException("Falha ao fechar aplicativos que voltaram em segundo plano.");
            }).WaitAsync(TimeSpan.FromSeconds(70));
        }
        catch (Exception ex) { LogWorkflowError("Monitoramento do Modo de Jogo", ex); }
        finally
        {
            _priorityWatch?.Cancel();
            _ = Task.Run(async () => { await Task.Delay(10000); Environment.Exit(0); });
            Close();
            Application.Current.Shutdown();
        }
    }

    private void AddReportRow(GameLaunchRow row)
    {
        if (_gameResult is { } report) _gameResult = report with { Rows = report.Rows.Append(row).ToArray() };
    }

    /// <summary>Troca (ou acrescenta) a linha de prioridade no resultado do Modo de Jogo.</summary>
    private void SetPriorityRow(string text)
    {
        if (_gameResult is not { } report) return;
        var rows = report.Rows.Where(row => row.Icon != "Ico.Cpu").Append(new GameLaunchRow("Ico.Cpu", text)).ToArray();
        _gameResult = report with { Rows = rows };
    }

    /// <summary>
    /// Inicialização (dono, 5 Dez 2026: "não quero nada pesado em segundo plano depois de reiniciar"): os itens ligados que o
    /// Hermes marca como "Pode desligar" param de abrir com o Windows. Cada um vai para o diário antes (Desfazer devolve);
    /// "Você decide" e "Precisa" nunca são tocados. O resultado diz o que de fato mudou e o que o Windows recusou.
    /// </summary>
    private GameModeAfterStepOutcome StartupStep()
    {
        Dispatcher.InvokeAsync(() => ReportStageText("Ajustando a inicialização"));
        IReadOnlyList<StartupEntry> suggested;
        try { suggested = StartupManager.Suggested(StartupManager.List()); }
        catch (Exception ex) { return new GameModeAfterStepOutcome(false, "Inicialização não lida: " + ex.Message); }
        var done = new List<string>();
        var failed = new List<string>();
        foreach (var item in suggested)
        {
            try { StartupManager.SetEnabled(item, false); done.Add(item.Name); }
            catch (Exception) { failed.Add(item.Name); }
        }
        return new GameModeAfterStepOutcome(failed.Count == 0, GameModePanelText.StartupResult(done, failed));
    }

    /// <summary>Prévia (só leitura) da inicialização: quantos "Pode desligar" estão ligados, os nomes e a memória deles agora.</summary>
    private static GameLaunchRow PreviewStartup(bool simulation)
    {
        try
        {
            var suggested = StartupManager.Suggested(StartupManager.List());
            var names = suggested.Select(e => e.Name).ToList();
            if (simulation) return new("Ico.Power", GameModePanelText.StartupSimulation(names.Count), names.Count > 0 ? GameModePanelText.Names(names) : null);
            long bytes = 0;
            try { bytes = StartupAdvisor.MemoryNow(suggested.Select(e => e.ExePath), new WindowsProcessSource().Snapshot()); } catch (Exception) { }
            return new("Ico.Power", GameModePanelText.StartupPreview(names.Count, bytes), names.Count > 0 ? GameModePanelText.Names(names) : null);
        }
        catch (Exception ex) { return new("Ico.Power", "Inicialização não lida: " + ex.Message); }
    }

    /// <summary>Prévia (só leitura) dos temporários que o Modo de Jogo apagaria agora.</summary>
    private string PreviewTemporary()
    {
        try
        {
            NexCleanScan scan;
            lock (_cleanGate) scan = _cleanEngine.Scan(DateTimeOffset.UtcNow);
            return scan.Candidates.Count == 0
                ? "Não há temporários para apagar."
                : $"Apaga {Plural(scan.Candidates.Count, "temporário", "temporários")} ({SizeText(scan.TotalBytes)}). Temporários não voltam.";
        }
        catch (Exception ex) { return "Temporários não lidos: " + ex.Message; }
    }

    /// <summary>
    /// Apaga os temporários do usuário com o motor que já existe (só exclusão, arquivo a arquivo, com mais de 10 minutos,
    /// sem seguir atalhos de pasta) e conta o que saiu de verdade. Arquivo em uso fica e é contado. Caches de shader não
    /// entram (AJUSTES I8: apagar faz o jogo recompilar e engasgar).
    /// </summary>
    private GameModeAfterStepOutcome CleanTemporaryStep()
    {
        Dispatcher.InvokeAsync(() => ReportStageText("Limpando temporários"));
        lock (_cleanGate) return CleanTemporaryLocked();
    }

    /// <summary>A prévia do painel e a limpeza de verdade nunca leem/apagam os temporários ao mesmo tempo.</summary>
    private readonly object _cleanGate = new();

    private GameModeAfterStepOutcome CleanTemporaryLocked()
    {
        var now = DateTimeOffset.UtcNow;
        var scan = _cleanEngine.Scan(now);
        if (scan.Candidates.Count == 0)
        {
            _lastTempClean = "Temporários: nada para apagar.";
            return new GameModeAfterStepOutcome(true, _lastTempClean);
        }
        var run = _cleanEngine.DeleteTemporary(scan, scan.Candidates.Select(c => c.Id).ToArray(), confirmed: true, dryRun: false, now);
        var deleted = run.Actions.Where(a => a.Status == NexCleanActionStatus.Deleted).Select(a => a.CandidateId).ToHashSet(StringComparer.Ordinal);
        long bytes = scan.Candidates.Where(c => deleted.Contains(c.Id)).Sum(c => c.Bytes);
        int left = run.Actions.Count(a => a.Status is NexCleanActionStatus.Failed or NexCleanActionStatus.Skipped);
        _lastTempClean = deleted.Count == 0 && left > 0
            ? $"Temporários: nenhum apagado ({Plural(left, "arquivo", "arquivos")} em uso ou mudaram)."
            : $"Temporários: {Plural(deleted.Count, "arquivo apagado", "arquivos apagados")} ({SizeText(bytes)})" +
              (left > 0 ? $", {left} em uso ficaram." : ".");
        return new GameModeAfterStepOutcome(deleted.Count > 0 || left == 0, _lastTempClean);
    }

    private static string Plural(int n, string one, string many) => n == 1 ? "1 " + one : $"{n:N0} {many}";

    private static string SizeText(long bytes) =>
        bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024):N0} KB" : GameModeExecutor.FormatBytes(bytes);

    /// <summary>As duas etapas que o executor deixa para o fim: liberar memória e limpar o cache de DNS.</summary>
    private IReadOnlyList<GameModeAfterStep> GameModeAfterSteps(bool resetVideo) =>
        AllGameModeAfterSteps().Where(step => resetVideo || step.Id != GameModeSteps.GpuReset).ToArray();

    private IReadOnlyList<GameModeAfterStep> AllGameModeAfterSteps() => new[]
    {
        new GameModeAfterStep(GameModeSteps.Startup, "Programas com o Windows", StartupStep),
        new GameModeAfterStep(GameModeSteps.CleanTemp, "Limpar temporários", CleanTemporaryStep),
        new GameModeAfterStep(GameModeSteps.FreeMemory, "Liberar memória", () =>
        {
            Dispatcher.InvokeAsync(() => ReportStageText("Liberando memória"));
            var memory = Optimizer.CleanMemory();
            return new GameModeAfterStepOutcome(memory.StandbyPurged,
                memory.StandbyPurged ? "Memória em espera liberada."
                                     : $"Memória em espera não liberada: {memory.StandbyError}",
                memory.FreedBytes);
        }),
        new GameModeAfterStep(GameModeSteps.FlushDns, "Limpar o cache de DNS", () =>
        {
            Dispatcher.InvokeAsync(() => ReportStageText("Limpando o cache de DNS"));
            var run = _dnsCacheEngine.Execute(confirmed: true, dryRun: false, testModeEnabled: false);
            return new GameModeAfterStepOutcome(run.Status == NexDnsCacheRunStatus.Flushed, run.Message);
        }),
        // Por último: a tela pisca, então vem depois de tudo. Jogo, OBS e Riot Client já foram conferidos fechados.
        new GameModeAfterStep(GameModeSteps.GpuReset, "Reiniciar o driver de vídeo", () =>
        {
            Dispatcher.InvokeAsync(() => ReportStageText("Reiniciando o vídeo"));
            var blockers = MustCloseBeforeGameModeAsync().GetAwaiter().GetResult();
            if (blockers.Count > 0) return new GameModeAfterStepOutcome(false, GameModePanelText.VideoKept(blockers));
            bool sent = GpuDriverReset.Send();
            if (sent) Thread.Sleep(2500); // espera a tela voltar antes de dizer que acabou
            return new GameModeAfterStepOutcome(sent, sent
                ? "Pedido de reiniciar o driver de vídeo enviado (a tela pisca e volta)."
                : "O Windows recusou o pedido de reiniciar o vídeo (atalho Win + Ctrl + Shift + B).");
        }),
    };

    /// <summary>Simulação: lê e planeja de verdade (só leitura), mostra o que fecharia e não fecha nada.</summary>
    private async Task<GameModeOutcome> SimulateGameModeAsync(string name, GameIdentity game, IReadOnlyList<GameIdentity> library)
    {
        _gameModeRunning = true;
        BeginStage(StageAction.GameMode);
        IReadOnlyList<string>? wouldClose = null;
        string? failure = null;
        string temp = "";
        GameLaunchRow? startup = null;
        try
        {
            ReportStageText("Lendo programas abertos");
            var plan = await Task.Run(() => GameModePlanner.Plan(CollectGameModeInput(game, library)));
            ReportStageText("Lendo temporários");
            temp = (await Task.Run(PreviewTemporary)).Replace("Apaga ", "Apagaria ");
            ReportStageText("Lendo a inicialização");
            startup = await Task.Run(() => PreviewStartup(simulation: true));
            await Task.Delay(600);
            wouldClose = GameModeText.WouldClose(plan);
            _optimizationTestSession = _optimizationTestSession.UseGameMode();
        }
        catch (Exception ex) { failure = ex.Message; }
        finally
        {
            await EndStageAsync(failure is null);
            _gameModeRunning = false;
        }

        if (wouldClose is null) return new("Simulação não concluída: " + failure);
        _gameResult = SimulationReport(wouldClose, temp, startup);
        RefreshWorkflow();
        SetWorkflowStatus(GameModeText.PreviewLine(wouldClose));
        return new(GameModeText.PreviewLine(wouldClose));
    }
}
