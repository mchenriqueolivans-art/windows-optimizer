using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Animation;

namespace ResetExplode;

/// <summary>Uma linha da lista de etapas ao lado do buraco negro.</summary>
public sealed class StageLogRow : INotifyPropertyChanged
{
    private string _state = "Pending";
    public string Number { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Pending, Current ou Done (o modelo da linha troca cor e ícone por este valor).</summary>
    public string State
    {
        get => _state;
        set { _state = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Nomes curtos das etapas dos botões 1 e 2, como no catálogo de ajustes
/// (docs/superpowers/specs/2026-11-23-catalogo-de-ajustes.md). A tela mostra só o nome e o progresso.
/// </summary>
public static class StageSteps
{
    public static IReadOnlyList<string> Prepare { get; } = Array.AsReadOnly(new[]
    {
        "Leitura inicial", "Ponto de restauração", "Componentes", "Limpeza", "Visual", "Segundo plano e privacidade",
        "Notificações", "Energia", "Pagefile", "DNS", "Windows Update", "Integridade",
    });

    public static IReadOnlyList<string> Finish { get; } = Array.AsReadOnly(new[]
    {
        "Jogos", "Prioridade", "Jogos instalados", "Vídeo", "Energia fina", "Rede", "Serviços", "Boot",
        "Logs de eventos", "Conferência",
    });
}

/// <summary>
/// O que aparece enquanto um dos três botões roda: o buraco negro animado, a etapa atual à esquerda e,
/// nos botões 1 e 2, a lista viva das etapas à direita. Fora disso, o buraco negro fica parado.
/// Quem executa informa as etapas com <see cref="BeginStage"/>, <see cref="ReportStageStep"/> e <see cref="EndStageAsync"/>.
/// </summary>
public partial class MainWindow
{
    private List<StageLogRow> _stageRows = new();
    private int _stageStep = -1;

    /// <summary>Etapas que o fluxo real deste app executa hoje antes de aplicar (a transação em si não informa progresso).</summary>
    private static readonly string[] RealPrepareSteps =
        { "Lendo o estado do Windows", "Conferindo o lote seguro", "Preparando o snapshot", "Aplicando e conferindo" };
    private static readonly string[] RealFinishSteps =
        { "Validando a preparação", "Capturando os valores atuais", "Preparando os ajustes", "Aplicando e conferindo" };

    /// <summary>Liga a animação do botão indicado. Sem etapas (Modo de Jogo), só o carregamento simples.</summary>
    private void BeginStage(StageAction action, IReadOnlyList<string>? steps = null)
    {
        _runningStage = action;
        _stageStep = -1;
        _stageRows = (steps ?? Array.Empty<string>())
            .Select((name, index) => new StageLogRow { Number = (index + 1).ToString("00"), Name = name })
            .ToList();

        bool full = action is StageAction.Prepare or StageAction.Finish;
        WorkflowAnimationEyebrow.Text = action switch
        {
            StageAction.Prepare => "ETAPA 1 · PREPARAR",
            StageAction.Finish => "ETAPA 2 · OTIMIZAR",
            _ => "MODO DE JOGO",
        };
        WorkflowAnimationTitle.Text = "";
        WorkflowAnimationDetail.Text = "";
        StageLog.ItemsSource = _stageRows;
        StageInfoPanel.Visibility = Visibility.Visible;
        StageLog.Visibility = full && _stageRows.Count > 0 ? Visibility.Visible : Visibility.Hidden;

        StageHole.BeginAnimation(AccretionView.ProgressProperty, null);
        StageHole.Progress = 0;
        StageHole.Mode = full ? AccretionMode.Full : AccretionMode.Basic;
        RefreshOptimizationPageState();
    }

    /// <summary>
    /// Marca a etapa <paramref name="index"/> como a atual: as anteriores ficam concluídas e o progresso
    /// avança até o fim dela em <paramref name="expected"/>. O último trecho só fecha em <see cref="EndStageAsync"/>.
    /// </summary>
    private void ReportStageStep(int index, TimeSpan expected)
    {
        if (_runningStage == StageAction.None || index < 0 || index >= _stageRows.Count) return;
        _stageStep = index;
        for (int i = 0; i < _stageRows.Count; i++)
            _stageRows[i].State = i < index ? "Done" : i == index ? "Current" : "Pending";

        WorkflowAnimationTitle.Text = _stageRows[index].Name;
        WorkflowAnimationDetail.Text = $"{index + 1} de {_stageRows.Count}";

        // A última etapa segura em 96%: os 100% só aparecem depois da conferência.
        double from = index / (double)_stageRows.Count;
        double to = Math.Min((index + 1) / (double)_stageRows.Count, 0.96);
        StageHole.BeginAnimation(AccretionView.ProgressProperty,
            new DoubleAnimation(Math.Min(from, to), to, expected) { FillBehavior = FillBehavior.HoldEnd });
    }

    /// <summary>Etapa sem lista (Modo de Jogo): só o nome do que está sendo feito.</summary>
    private void ReportStageText(string title)
    {
        if (_runningStage == StageAction.None) return;
        WorkflowAnimationTitle.Text = title;
        WorkflowAnimationDetail.Text = "";
    }

    /// <summary>
    /// Fecha a animação. Com sucesso, completa os 100%, mostra o visto por um instante e só então para.
    /// Nunca lança: é chamada dentro do <c>finally</c> de quem aplica.
    /// </summary>
    private async Task EndStageAsync(bool succeeded)
    {
        if (_runningStage == StageAction.None) return;
        try
        {
            if (succeeded && StageHole.Mode == AccretionMode.Full)
            {
                foreach (var row in _stageRows) row.State = "Done";
                WorkflowAnimationDetail.Text = "Concluído";
                StageHole.BeginAnimation(AccretionView.ProgressProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.HoldEnd });
                await Task.Delay(320);
                StageHole.ShowDone();
                await Task.Delay(900);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
        {
            // Janela fechando no meio da animação: só encerra.
        }
        finally
        {
            StageHole.Mode = AccretionMode.Idle;
            StageHole.BeginAnimation(AccretionView.ProgressProperty, null);
            StageHole.Progress = 0;
            StageInfoPanel.Visibility = Visibility.Hidden;
            StageLog.Visibility = Visibility.Hidden;
            StageLog.ItemsSource = null;
            _stageRows = new();
            _stageStep = -1;
            _runningStage = StageAction.None;
        }
    }

    /// <summary>
    /// Sequência mostrada antes de aplicar. No modo teste percorre as etapas do catálogo (prévia fiel do fluxo,
    /// sem tocar no Windows); no fluxo real mostra as etapas que este app executa hoje.
    /// </summary>
    private async Task RunWorkflowAnimationAsync(bool applying)
    {
        var steps = IsOptimizationTestMode
            ? applying ? StageSteps.Finish : StageSteps.Prepare
            : applying ? RealFinishSteps : RealPrepareSteps;
        BeginStage(applying ? StageAction.Finish : StageAction.Prepare, steps);

        var delay = TimeSpan.FromMilliseconds(IsOptimizationTestMode ? 480 : 640);
        for (int index = 0; index < steps.Count; index++)
        {
            ReportStageStep(index, delay);
            await Task.Delay(delay);
        }
    }
}
