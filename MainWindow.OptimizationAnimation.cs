using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace HIDRA;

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
/// Anel de progresso e tarefas próximas ao passo atual.
/// Quem executa informa as etapas com <see cref="BeginStage"/>, <see cref="ReportStageStep"/> e <see cref="EndStageAsync"/>.
/// </summary>
public partial class MainWindow
{
    private void OptimizeNeonChanged(object sender, DependencyPropertyChangedEventArgs e) => SyncOptimizeNeon();
    private void OptimizeNeonSizeChanged(object sender, SizeChangedEventArgs e) => SyncOptimizeNeon();

    private void SyncOptimizeNeon()
    {
        if (OptimizeNeon is not { } canvas) return;
        foreach (Shape layer in canvas.Children)
            layer.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
        canvas.Children.Clear();
        if (!canvas.IsVisible || !canvas.IsEnabled || WindowState == WindowState.Minimized ||
            canvas.ActualWidth < 32 || canvas.ActualHeight < 32) return;

        const double radius = 16;
        var bounds = new Rect(0, 0, canvas.ActualWidth, canvas.ActualHeight);
        var outline = new RectangleGeometry(bounds, radius, radius);
        outline.Freeze();
        double perimeter = 2 * (bounds.Width + bounds.Height - 4 * radius) + 2 * Math.PI * radius;

        // As camadas percorrem o mesmo contorno. O traço do WPF é medido em múltiplos da espessura.
        void Trace(double length, double thickness, Color color)
        {
            double dash = length / thickness;
            double cycle = perimeter / thickness;
            var stroke = new System.Windows.Shapes.Path
            {
                Data = outline, Stroke = new SolidColorBrush(color), StrokeThickness = thickness,
                StrokeDashArray = new DoubleCollection { dash, cycle - dash }, StrokeDashCap = PenLineCap.Round
            };
            canvas.Children.Add(stroke);
            var orbit = new DoubleAnimation(dash, dash - cycle, TimeSpan.FromSeconds(3.6))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            Timeline.SetDesiredFrameRate(orbit, 24);
            stroke.BeginAnimation(Shape.StrokeDashOffsetProperty, orbit);
        }

        // Brilho em camadas translúcidas: mesmo efeito do desfoque, sem recalcular a imagem a cada quadro.
        Trace(88, 16, Color.FromArgb(22, 0, 255, 181));
        Trace(92, 10, Color.FromArgb(34, 0, 255, 181));
        Trace(98, 5.5, Color.FromArgb(62, 0, 255, 181));
        Trace(105, 2, Color.FromArgb(150, 70, 255, 201));
        Trace(63, 2.4, Color.FromRgb(97, 255, 221));
        Trace(26, 2.5, Color.FromRgb(225, 255, 249));
    }

    private List<StageLogRow> _stageRows = new();
    private int _stageStep = -1;
    private int _stageOffset;
    private OptimizationProgress? _stepProgress;
    private readonly System.Diagnostics.Stopwatch _stepClock = new();
    private System.Windows.Threading.DispatcherTimer? _estimateTimer;

    private void EstimateTick(object? sender, EventArgs e)
    {
        if (_stepProgress is not { } progress) return;
        var elapsed = _stepClock.Elapsed;
        int displayed = (int)Math.Round(StageHole.Progress * 100);
        int estimate = progress.Observe(displayed, elapsed);
        if (estimate > displayed)
            StageHole.BeginAnimation(AccretionView.ProgressProperty,
                new DoubleAnimation(estimate / 100d, TimeSpan.FromMilliseconds(320)));
        if (elapsed.TotalSeconds >= 30)
            WorkflowAnimationDetail.Text = $"Passo {_stageStep + 1} de {_stageRows.Count}  ·  Em execução há {(int)elapsed.TotalSeconds} s";
    }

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
        SetWorkflowStatus(text);
        Toast(Loc.T("Quase lá"), text, "");
    }

    private void StageStage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        WorkflowAnimationTitle.FontSize = e.NewSize.Width >= 800 ? 21 : 17;
        ShowStageWindow();
    }

    private void ShowStageWindow()
    {
        if (_stageRows.Count == 0) return;
        int count = StageStage.ActualHeight < 300 ? 2 : 4;
        int start = Math.Clamp(_stageStep - 1, 0, Math.Max(0, _stageRows.Count - count));
        StageLog.ItemsSource = _stageRows.Skip(start).Take(count).ToArray();
    }

    /// <summary>Liga a animação do botão indicado. Sem etapas (Modo de Jogo), só o carregamento simples.</summary>
    private void BeginStage(StageAction action, IReadOnlyList<string>? steps = null)
    {
        if (action == StageAction.Finish && _runningStage == StageAction.Prepare)
        {
            _runningStage = action;
            _stageOffset = _stageRows.Count - TweakCatalog.FinishNames.Count;
            return;
        }
        _runningStage = action;
        _stageStep = -1;
        _stageOffset = 0;
        _slowNoticeShown = false;
        IEnumerable<string> names = steps ?? Array.Empty<string>();
        if (action == StageAction.Prepare) names = names.Concat(TweakCatalog.FinishNames);
        _stageRows = names.Select((name, index) => new StageLogRow
        {
            Number = (index + 1).ToString("00"),
            Name = name == "Integridade" ? "Integridade (arquivos do Windows)" : name
        }).ToList();

        bool full = action is StageAction.Prepare or StageAction.Finish;
        WorkflowAnimationEyebrow.Text = full ? "PROGRESSO ESTIMADO" : "MODO DE JOGO";
        WorkflowAnimationTitle.Text = "";
        WorkflowAnimationDetail.Text = "";
        ShowStageWindow();
        StageInfoPanel.Visibility = Visibility.Visible;
        StageLog.Visibility = full && _stageRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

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
        if (index < 0) return;
        index += _stageOffset;
        if (_runningStage == StageAction.None || index <= _stageStep || index >= _stageRows.Count) return;
        _stageStep = index;
        for (int i = 0; i < _stageRows.Count; i++)
            _stageRows[i].State = i < index ? "Done" : i == index ? "Current" : "Pending";

        ShowStageWindow();
        WorkflowAnimationTitle.Text = _stageRows[index].Name.Split(" (")[0];
        WorkflowAnimationDetail.Text = $"Passo {index + 1} de {_stageRows.Count}";
        if (SystemParameters.ClientAreaAnimation)
            WorkflowAnimationTitle.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(200)) { FillBehavior = FillBehavior.Stop });
        ArmSlowStepNotice();

        _stepProgress = new OptimizationProgress(index, _stageRows.Count);
        _stepClock.Restart();
        if (_estimateTimer == null)
        {
            _estimateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _estimateTimer.Tick += EstimateTick;
        }
        _estimateTimer.Start();
        StageHole.BeginAnimation(AccretionView.ProgressProperty,
            new DoubleAnimation(_stepProgress.Start / 100d, _stepProgress.Target / 100d, expected));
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
        _estimateTimer?.Stop();
        _stepClock.Stop();
        _stepProgress = null;
        _slowStepTimer?.Stop();
        try
        {
            if (succeeded && StageHole.Mode == AccretionMode.Full)
            {
                foreach (var row in _stageRows) row.State = "Done";
                WorkflowAnimationDetail.Text = "Finalizando…";
                StageHole.BeginAnimation(AccretionView.ProgressProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.HoldEnd });
                await Task.Delay(320);
                StageHole.ShowDone();
                WorkflowAnimationDetail.Text = "Concluído";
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
            StageLog.Visibility = Visibility.Collapsed;
            StageLog.ItemsSource = null;
            _stageRows = new();
            _stageStep = -1;
            _runningStage = StageAction.None;
        }
    }

}
