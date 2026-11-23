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
    }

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
            gameModeUsed ? "Modo de Jogo usado" :
            buttons.Finish == StageButtonState.WaitingRestart ? "Etapa 1 concluída" :
            buttons.GameMode == StageButtonState.WaitingRestart ? "Otimização concluída" : "Otimização bloqueada";

        // Uma linha só, sem repetir o título.
        var line = gameModeUsed ? "Reinicie o PC para usar de novo." : StageStatusLine(state, buttons);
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
