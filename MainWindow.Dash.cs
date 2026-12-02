using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Visão geral: o estado da otimização com um botão que leva à etapa atual, e uma linha com o resumo do PC.
/// Nada aqui lê sensores nem usa temporizador.
/// </summary>
public partial class MainWindow
{
    private void DashOptimize_Click(object sender, RoutedEventArgs e) => NavOptimizeMain.IsChecked = true;

    private void DashGo_Click(object sender, RoutedEventArgs e) => NavMyPc.IsChecked = true;

    /// <summary>Resumo "CPU · GPU · RAM" com o que já foi lido do Windows; o que ainda não chegou fica de fora.</summary>
    private void UpdateDashboard()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(_cpuName)) parts.Add(HardwareNames.ShortCpuName(_cpuName));
        if (_gpus.Count > 0) parts.Add(HardwareNames.ShortGpuName(_gpus[0].Name));
        var (total, _) = Optimizer.MemoryStatus();
        if (total > 0) parts.Add($"{Math.Round(total / 1073741824.0):0} GB de RAM");
        DashPcSummary.Text = parts.Count > 0 ? string.Join("  ·  ", parts) : "Lendo o PC…";
        EnsureDiagnostics();
    }

    private bool _diagStarted;

    /// <summary>Roda o diagnóstico só uma vez por abertura (a leitura de hardware não muda enquanto o app está aberto).</summary>
    private void EnsureDiagnostics()
    {
        if (_diagStarted) return;
        _diagStarted = true;
        RefreshDiagnostics();
    }

    /// <summary>Lê o PC fora da UI, monta as linhas do painel e colore cada achado pela gravidade. Honesto: só o que o PC realmente tem.</summary>
    private async void RefreshDiagnostics()
    {
        DiagSummary.Text = "Analisando o PC…";
        IReadOnlyList<DiagnosticFinding> findings;
        try { findings = await System.Threading.Tasks.Task.Run(() => PcDiagnosticsCollector.Collect()); }
        catch { findings = System.Array.Empty<DiagnosticFinding>(); }

        var rows = findings.Select(f => new DiagRow(
            f.Title, f.Detail,
            (Brush)FindResource(f.Severity == DiagnosticSeverity.Critical ? "Danger" : "Warn"),
            f.Severity == DiagnosticSeverity.Critical ? "CRÍTICO" : "ATENÇÃO",
            f.Fix == DiagnosticFix.AutoFix ? "CORRIGIR" : "COMO RESOLVER",
            f)).ToList();

        DiagList.ItemsSource = rows;
        DiagEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DiagSummary.Text = rows.Count switch
        {
            0 => "Tudo certo",
            1 => "1 ponto de atenção",
            _ => $"{rows.Count} pontos de atenção",
        };

        _lastFindings = findings;
        RefreshHealthScore();
    }

    private IReadOnlyList<DiagnosticFinding>? _lastFindings;

    /// <summary>Se as 2 otimizações já estão aplicadas (estágio Modo de Jogo = janela de 6 dias ativa).</summary>
    private bool OptimizationApplied()
    {
        try { return CurrentPageState().Stage == OptimizationStage.GameMode; }
        catch { return false; }
    }

    /// <summary>
    /// Desenha a nota HONESTA do PC: a de agora, colorida pela faixa, e — quando há ganho que o APP entrega — até
    /// onde ela sobe. Recalcula sem I/O (reusa o último diagnóstico), então também roda quando a otimização muda.
    /// </summary>
    private void RefreshHealthScore()
    {
        if (DashScoreNow is null) return; // XAML ainda não carregou
        var s = PcDiagnostics.ScoreHealth(OptimizationApplied(), _lastFindings);

        var bandBrush = (Brush)FindResource(s.Band switch
        {
            PcDiagnostics.HealthBand.Weak => "Danger",
            PcDiagnostics.HealthBand.Fair => "Warn",
            PcDiagnostics.HealthBand.Good => "Violet",
            _ => "Ok",
        });
        DashScoreNow.Text = s.Now.ToString();
        DashScoreNow.Foreground = bandBrush;
        DashScoreNowBar.Background = bandBrush;
        DashScoreBand.Text = s.Band switch
        {
            PcDiagnostics.HealthBand.Weak => "FRACO",
            PcDiagnostics.HealthBand.Fair => "RAZOÁVEL",
            PcDiagnostics.HealthBand.Good => "BOM",
            _ => "ÓTIMO",
        };
        DashScoreBand.Foreground = bandBrush;

        // Barra proporcional: agora | ganho do app | resto (larguras em estrela = porcentagens).
        DashScoreColNow.Width = new GridLength(s.Now, GridUnitType.Star);
        DashScoreColGain.Width = new GridLength(s.Potential - s.Now, GridUnitType.Star);
        DashScoreColRest.Width = new GridLength(100 - s.Potential, GridUnitType.Star);

        bool hasGain = s.Potential > s.Now;
        DashScorePotentialBox.Visibility = hasGain ? Visibility.Visible : Visibility.Collapsed;
        DashScorePotential.Text = hasGain ? s.Potential.ToString() : "";

        DashScoreHint.Text = hasGain
            ? $"O nosso app leva este PC de {s.Now} a {s.Potential} — basta usar as otimizações. Veja os detalhes na aba Diagnóstico."
            : _lastFindings is { Count: > 0 }
                ? "O app já fez a parte dele. O que sobra é hardware/BIOS — veja na aba Diagnóstico como ganhar ainda mais."
                : "Tudo certo: PC otimizado e sem pontos de atenção.";
    }

    /// <summary>Botão do achado: "Corrigir" leva à aba que resolve; "Como resolver" abre o passo a passo (hardware/BIOS).</summary>
    private void DiagAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DiagRow row }) return;
        var f = row.Finding;
        if (f.Fix == DiagnosticFix.AutoFix)
        {
            if (f.Id == "startup-heavy") NavStartup.IsChecked = true;
            else NavOptimizeMain.IsChecked = true;
        }
        else
            GlassDialog.Tell(this, f.Title, string.IsNullOrWhiteSpace(f.HowTo) ? f.Detail : f.HowTo);
    }

    /// <summary>Uma linha do painel de diagnóstico, já pronta para a UI (cor, rótulo e ação).</summary>
    private sealed record DiagRow(string Title, string Detail, Brush Accent, string SeverityText, string ActionText, DiagnosticFinding Finding);

    /// <summary>Desenha o cartão de estado da Visão geral a partir dos mesmos três botões da página Otimizar.</summary>
    private void UpdateDashStage(OptimizationPageState state, StageButtons buttons)
    {
        var running = buttons.RunningAction;
        var available = buttons.AvailableAction;

        bool gameModeUsed = state.Stage == OptimizationStage.GameMode && buttons.GameMode == StageButtonState.WaitingRestart;
        DashStageTitle.Text =
            running == StageAction.Prepare ? "Preparando…" :
            running == StageAction.Finish ? "Otimizando…" :
            running == StageAction.GameMode ? "Modo de Jogo em andamento" :
            available == StageAction.Prepare ? "Etapa 1 · Preparar" :
            available == StageAction.Finish ? "Etapa 2 · Otimizar" :
            available == StageAction.GameMode ? "Pronto para jogar" :
            gameModeUsed ? "Modo de jogo ativado" :
            buttons.Finish == StageButtonState.WaitingRestart ? "Etapa 1 concluída" :
            buttons.GameMode == StageButtonState.WaitingRestart ? "Otimização concluída" : "Otimização bloqueada";

        // Uma linha só, sem repetir o título.
        var line = gameModeUsed ? "Se quiser usar de novo, reinicie." : StageStatusLine(state, buttons);
        DashStageSub.Text = line;
        DashStageSub.Visibility = line.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        DashGoButton.Content = available switch
        {
            StageAction.Prepare => "PREPARAR",
            StageAction.Finish => "OTIMIZAR",
            StageAction.GameMode => "ABRIR MODO DE JOGO",
            _ => "VER ETAPAS",
        };

        PaintStep(DashStep1, DashStep1Icon, DashStep1Text, buttons.Prepare);
        PaintStep(DashStep2, DashStep2Icon, DashStep2Text, buttons.Finish);
        PaintStep(DashStep3, DashStep3Icon, DashStep3Text, buttons.GameMode);

        // A otimização mudou → a nota de agora/depois também muda (reusa o último diagnóstico, sem reler o hardware).
        RefreshHealthScore();
    }

    private void PaintStep(Border chip, TextBlock icon, TextBlock text, StageButtonState state)
    {
        var (glyph, brushKey, fill, edge) = state switch
        {
            StageButtonState.Available => ("", "Fg", "VioletFill", "VioletEdge"),
            StageButtonState.Running => ("", "VioletSoft", "VioletWash", "LineStrong"),
            StageButtonState.Done => ("", "Ok", "", ""),
            StageButtonState.WaitingRestart => ("", "Warn", "", ""),
            _ => ("", "Faint", "", ""),
        };
        var brush = (Brush)FindResource(brushKey);
        icon.Text = glyph;
        icon.Foreground = brush;
        text.Foreground = state == StageButtonState.Locked ? brush : (Brush)FindResource("Fg");
        if (fill.Length > 0)
        {
            chip.Background = (Brush)FindResource(fill);
            chip.BorderBrush = (Brush)FindResource(edge);
        }
        else
        {
            chip.ClearValue(Border.BackgroundProperty);
            chip.ClearValue(Border.BorderBrushProperty);
        }
    }
}
