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
/// O que aparece enquanto um dos três botões roda: o buraco negro animado, a etapa atual à esquerda e,
/// nos botões 1 e 2, a lista viva das etapas à direita. Fora disso, o buraco negro fica parado.
/// Quem executa informa as etapas com <see cref="BeginStage"/>, <see cref="ReportStageStep"/> e <see cref="EndStageAsync"/>.
/// </summary>
public partial class MainWindow
{
    private List<StageLogRow> _stageRows = new();
    private int _stageStep = -1;

    // Pedido do dono (16 Dez 2026): se um passo passar de 5 min (winget, DISM, sfc), um aviso calmo aparece UMA vez por etapa.
    // Texto honesto: diz que está demorando, não inventa "arquivos corrompidos" que o app não detectou.
    private static readonly TimeSpan SlowStepNotice = TimeSpan.FromMinutes(5);
    private const string SlowStepText = "Hmmm, essa parte está demorando mais que o normal. Fique tranquilo: estamos dando uma atenção especial ao seu computador. Logo finalizo 💚";
    private System.Windows.Threading.DispatcherTimer? _slowStepTimer;
    private bool _slowNoticeShown;

    private void ArmSlowStepNotice()
    {
        _slowStepTimer?.Stop();
        if (_slowNoticeShown || _runningStage is not (StageAction.Prepare or StageAction.Finish)) return;
        _slowStepTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = SlowStepNotice };
        _slowStepTimer.Tick -= SlowStepTick;
        _slowStepTimer.Tick += SlowStepTick;
        _slowStepTimer.Start();
    }

    private void SlowStepTick(object? sender, EventArgs e)
    {
        _slowStepTimer?.Stop();
        if (_slowNoticeShown || _runningStage == StageAction.None) return;
        _slowNoticeShown = true;
        string text = Loc.T(SlowStepText);
        WorkflowAnimationDetail.Text = text;
        SetWorkflowStatus(text);
        Toast(Loc.T("Quase lá"), text, "");
    }

    /// <summary>
    /// Só desenho: o nome da etapa ao lado do buraco negro usa 24 px quando a coluna lateral comporta e 20 px na
    /// janela pequena, para caber numa linha (a Viewbox ainda encolhe um pouco o nome mais longo, se preciso).
    /// </summary>
    private void StageStage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double side = e.NewSize.Width / 3.3 - 8; // colunas 1 : 1,3 : 1, menos a margem do painel
        WorkflowAnimationTitle.FontSize = side >= 320 ? 24 : 20;
    }

    /// <summary>Liga a animação do botão indicado. Sem etapas (Modo de Jogo), só o carregamento simples.</summary>
    private void BeginStage(StageAction action, IReadOnlyList<string>? steps = null)
    {
        _runningStage = action;
        _stageStep = -1;
        _slowNoticeShown = false;
        _stageRows = (steps ?? Array.Empty<string>())
            // A Integridade do Preparar ganha um complemento na lista. Era "realizando 43 configurações secretas" (pedido
            // do dono em 1 Dez); trocado em 3 Dez na revisão para vender: a etapa 1.12 é UMA verificação (sfc /scannow).
            // Só a exibição muda; o nome da etapa (TweakCatalog.PrepareNames) continua o mesmo.
            .Select((name, index) => new StageLogRow { Number = (index + 1).ToString("00"),
                Name = action == StageAction.Prepare && name == "Integridade" ? "Integridade (verificando os arquivos do Windows)" : name })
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

        WorkflowAnimationTitle.Text = _stageRows[index].Name.Split(" (")[0];
        WorkflowAnimationDetail.Text = $"{index + 1} de {_stageRows.Count}";
        ArmSlowStepNotice();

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
            _slowStepTimer?.Stop();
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

}
