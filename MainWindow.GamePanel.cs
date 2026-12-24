using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Modo de Jogo sem aba própria (pedido do dono, 3 Dez 2026): o cartão "Modo de Jogo" do menu abre uma janela no meio
/// da tela com a biblioteca, o que vai acontecer (lido agora, só leitura) e INICIAR. Depois de rodar, o cartão fica
/// "Online" em verde e o clique mostra o resultado medido. Bloqueado, o clique mostra os passos que faltam.
/// </summary>
public partial class MainWindow
{
    private sealed record GameModeReport(string Title, IReadOnlyList<GameLaunchRow> Rows, string Note);

    /// <summary>Os 4 passos para liberar (vazio = liberado ou estado sem contagem). Preenchido por PaintGameLock.</summary>
    private IReadOnlyList<GameModeUnlockStep> _unlockSteps = Array.Empty<GameModeUnlockStep>();

    /// <summary>Resultado desta sessão (medido) ou da simulação. Some quando o app reinicia junto com o PC.</summary>
    private GameModeReport? _gameResult;

    /// <summary>Clique no cartão: bloqueado → o que falta; liberado → a janela; já usado → o resultado.</summary>
    private void OpenGameMode()
    {
        if (_gameLock is not null) { ShowGameLock(); return; }
        var buttons = CurrentPageState().ButtonsWhile(_runningStage);
        switch (buttons.GameMode)
        {
            case StageButtonState.Available:
                OpenGameModeLauncher();
                break;
            case StageButtonState.Running:
                break; // já está ativando; o cartão mostra "Ativando…"
            default:
                if (_gameResult is { } report) ShowGameModeReport(report);
                else GlassDialog.Tell(this, "Modo de Jogo online", "O Modo de Jogo já rodou nesta sessão. Para usar de novo, reinicie o PC.");
                break;
        }
    }

    private void ShowGameModeReport(GameModeReport report)
    {
        ShowAppForPopup();
        GamePickerWindow.ShowReport(this, report.Title, report.Rows, report.Note);
    }

    /// <summary>
    /// Do clique ao fim, segura a trava de operações (nada mais começa enquanto a janela está aberta ou o Modo de Jogo roda).
    /// </summary>
    private async void OpenGameModeLauncher()
    {
        if (AnySystemOperationInProgress) return;
        if (!IsOptimizationTestMode && !RequireAdmin()) return;
        _gameModePlanning = true;
        RefreshWorkflow();
        var before = _gameResult;
        GameModeOutcome outcome = new(null);
        try
        {
            var choices = await ReadGameChoicesAsync();
            var picked = GamePickerWindow.Launch(this, choices, GameModeGameKey, AddCustomGame, game => PreviewForAsync(game, choices));
            if (picked is not null)
            {
                try { GameModeGameKey = picked.Key; }
                catch (Exception ex) { SetWorkflowStatus("Jogo escolhido, mas não foi possível lembrar: " + ex.Message); }
                outcome = await RunGameModeAsync(picked, LibraryOf(choices));
            }
        }
        catch (Exception ex) { outcome = new("Modo de Jogo não iniciado: " + ex.Message); }
        finally { _gameModePlanning = false; }
        RefreshWorkflow(); // o cartão vira "Online" e fica assim até o próximo reinício
        if (outcome.Status is not null) SetWorkflowStatus(outcome.Status);
        if (outcome.Tip is not null) WorkflowStatus.ToolTip = outcome.Tip;
        if (_gameResult is { } report && !ReferenceEquals(report, before)) ShowGameModeReport(report);
        else if (outcome.Status is { } status && !outcome.Told) GlassDialog.Tell(this, "Modo de Jogo", status);
    }

    /// <summary>O que vai acontecer com o jogo, lido agora (só leitura): o que precisa fechar antes, o plano e os temporários.</summary>
    private async Task<GameLaunchPreview> PreviewForAsync(GamePickerItem game, IReadOnlyList<GamePickerItem> choices)
    {
        var mustClose = await MustCloseBeforeGameModeAsync();
        if (IdentityFor(game) is not { } identity)
            return new(new[] { new GameLaunchRow("Ico.Alert", "Não encontrei o navegador padrão. Defina um navegador padrão no Windows.", Warn: true) }, "");
        var library = LibraryOf(choices);
        var plan = await Task.Run(() => GameModePlanner.Plan(CollectGameModeInput(identity, library)));
        var temp = await Task.Run(PreviewTemporary);
        var startup = await Task.Run(() => PreviewStartup(simulation: false));
        var wouldClose = GameModeText.WouldClose(plan);
        var rows = new List<GameLaunchRow>
        {
            new("Ico.Layers", GameModePanelText.ClosePreview(wouldClose.Count), wouldClose.Count > 0 ? GameModePanelText.Names(wouldClose) : null),
            startup,
            new("Ico.Trash", temp),
            new("Ico.Ram", "Libera a memória em espera."),
            new("Ico.Globe", "Limpa o cache de DNS."),
            new("Ico.Cpu", GamePriority.Preview(PreserveGamePriority())),
            mustClose.Count == 0
                ? new("Ico.Monitor", "No fim reinicia o driver de vídeo (a tela pisca 1 ou 2 segundos).")
                : new("Ico.Monitor", GameModePanelText.VideoKeptPreview(mustClose)),
        };
        return new(rows, IsOptimizationTestMode
            ? "Modo teste: nada é fechado, apagado nem reiniciado."
            : "Salve seu trabalho antes de iniciar. O HIDRA pode fechar aplicativos à força e descartar alterações não salvas.");
    }

    /// <summary>O que de fato aconteceu: contagem do executor e o texto de cada etapa (cada uma mede o próprio resultado).</summary>
    private static GameModeReport ResultReport(GameModeResult result, GameModePlan plan)
    {
        var closedNames = result.Items.Where(i => i.Outcome == ResetExplode.GameModeOutcome.Closed)
            .Select(i => i.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? i.Target[..^4] : i.Target)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rows = new List<GameLaunchRow>
        {
            new("Ico.Layers", GameModePanelText.ClosedResult(closedNames.Count), closedNames.Count > 0 ? GameModePanelText.Names(closedNames) : null),
        };
        if (GameModePanelText.StillOpenResult(result.Count(ResetExplode.GameModeOutcome.AskedStillOpen)) is { } open) rows.Add(new("Ico.Alert", open, Warn: true));
        if (GameModePanelText.EstimatedMemory(result.EstimatedFreedBytes) is { } memory) rows.Add(new("Ico.Ram", memory));
        foreach (var step in result.AfterSteps.Where(s => s.State is GameModeStepState.Done or GameModeStepState.Failed && s.Detail.Length > 0))
        {
            var icon = step.Id switch
            {
                GameModeSteps.CleanTemp => "Ico.Trash",
                GameModeSteps.FreeMemory => "Ico.Ram",
                GameModeSteps.FlushDns => "Ico.Globe",
                GameModeSteps.GpuReset => "Ico.Monitor",
                GameModeSteps.Startup => "Ico.Power",
                _ => "Ico.Check",
            };
            rows.Add(new(step.State == GameModeStepState.Failed ? "Ico.Alert" : icon, step.Detail, Warn: step.State == GameModeStepState.Failed));
        }
        return new("Modo de Jogo online", rows, "Medido agora, nesta ativação. Para usar de novo, reinicie o PC.");
    }

    private static GameModeReport SimulationReport(IReadOnlyList<string> wouldClose, string temp, GameLaunchRow? startup = null) => new("Simulação do Modo de Jogo", new[]
    {
        new GameLaunchRow("Ico.Layers",
            wouldClose.Count == 0 ? "Nada seria fechado." : wouldClose.Count == 1 ? "1 programa seria fechado." : $"{wouldClose.Count} programas seriam fechados.",
            wouldClose.Count > 0 ? GameModePanelText.Names(wouldClose) : null),
        new GameLaunchRow("Ico.Trash", temp),
    }.Concat(startup is null ? Array.Empty<GameLaunchRow>() : new[] { startup }).ToArray(), "Nada foi fechado, apagado nem reiniciado.");
    /// <summary>Os passos para liberar: feito = círculo cheio com check; o próximo em destaque; os outros com o número.</summary>
    private void PaintUnlockSteps(Panel host, IReadOnlyList<GameModeUnlockStep> steps)
    {
        host.Children.Clear();
        host.Visibility = steps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool nextMarked = false;
        for (int i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            bool next = !step.Done && !nextMarked;
            if (next) nextMarked = true;
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var circle = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(step.Done ? 0 : 1.5),
                Background = step.Done ? Res("VioletFill") : Brushes.Transparent,
                BorderBrush = next ? Res("Violet") : ThemeManager.Brush("#CBD5E1", ColorRole.Border),
            };
            circle.Child = step.Done
                ? new LineIcon { Data = (Geometry)FindResource("Ico.Check"), Foreground = ThemeManager.Brush("#FFFFFF", ColorRole.Foreground), Width = 14, Height = 14, StrokeThickness = 2.2 }
                : new TextBlock
                {
                    Text = (i + 1).ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Foreground = next ? Res("Violet") : Res("Faint"),
                };
            grid.Children.Add(circle);
            var label = new TextBlock
            {
                Text = step.Label, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0),
                Foreground = step.Done ? Res("Muted") : next ? Res("Fg") : Res("Faint"),
                FontWeight = next ? FontWeights.SemiBold : FontWeights.Normal,
            };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            if (next || step.Done)
            {
                var tag = new TextBlock
                {
                    Text = step.Done ? "FEITO" : "AGORA", FontSize = 10.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = step.Done ? Res("Faint") : Res("Violet"),
                };
                Grid.SetColumn(tag, 2);
                grid.Children.Add(tag);
            }
            host.Children.Add(grid);
        }
    }
}
