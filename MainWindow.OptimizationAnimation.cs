using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ResetExplode;

public partial class MainWindow
{
    private async Task RunWorkflowAnimationAsync(bool applying)
    {
        WorkflowAnimationPanel.Visibility = Visibility.Visible;
        BtnWorkflowPrepare.IsEnabled = false;
        BtnWorkflowFinish.IsEnabled = false;
        BtnOptimizationTestMode.IsEnabled = false;

        WorkflowAnimationEyebrow.Text = applying
            ? "NEX ENGINE · APLICAÇÃO"
            : "NEX ENGINE · PREPARAÇÃO";
        WorkflowAnimationTitle.Text = applying ? "Aplicando o perfil" : "Analisando o sistema";

        var stages = new[] { WorkflowStage1, WorkflowStage2, WorkflowStage3, WorkflowStage4 };
        var titles = applying
            ? new[] { "Validando a preparação salva", "Capturando os valores atuais", "Preparando os ajustes selecionados", "Pronto para verificar a aplicação" }
            : new[] { "Lendo o estado do Windows", "Conferindo o lote seguro", "Preparando o snapshot reversível", "Pronto para aplicar a preparação" };
        var details = applying
            ? new[]
            {
                "Confirmando a preparação verificada e a nova inicialização…",
                "Registrando o estado anterior antes de qualquer alteração…",
                "Usando somente os seis ajustes revisados e reversíveis…",
                "A animação terminou; a aplicação real começará agora…"
            }
            : new[]
            {
                "Identificando esta inicialização do Windows…",
                "Limitando a preparação às seis ações do lote revisado…",
                "Capturando os valores anteriores para permitir restauração…",
                "A animação terminou; o snapshot e as ações serão verificados agora…"
            };

        var faint = (Brush)FindResource("Faint");
        foreach (var stage in stages)
        {
            stage.Foreground = faint;
            stage.FontWeight = FontWeights.SemiBold;
        }
        WorkflowProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        WorkflowProgressScale.ScaleX = 0;

        WorkflowOrbitRotation.BeginAnimation(
            RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.35))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });

        int delay = IsOptimizationTestMode ? 360 : 560;
        try
        {
            for (int index = 0; index < stages.Length; index++)
            {
                WorkflowAnimationTitle.Text = titles[index];
                WorkflowAnimationDetail.Text = IsOptimizationTestMode
                    ? "SIMULAÇÃO · " + details[index] + " Nenhuma ação real será executada."
                    : details[index];
                stages[index].Foreground = Fg;
                stages[index].FontWeight = FontWeights.Bold;

                double from = index / (double)stages.Length;
                double to = (index + 1) / (double)stages.Length;
                WorkflowProgressScale.BeginAnimation(
                    ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(delay))
                    {
                        FillBehavior = FillBehavior.HoldEnd,
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                    });
                await Task.Delay(delay);
            }

            WorkflowAnimationTitle.Text = applying
                ? IsOptimizationTestMode ? "Aplicação simulada" : "Preparando aplicação"
                : IsOptimizationTestMode ? "Preparação simulada" : "Preparando lote seguro";
            WorkflowAnimationDetail.Text = IsOptimizationTestMode
                ? "Prévia concluída. O Windows permaneceu exatamente como estava."
                : "A sequência visual terminou; a operação real será verificada antes de liberar o próximo passo.";
        }
        finally
        {
            BtnOptimizationTestMode.IsEnabled = true;
        }
    }

    private void BackFromGameMode_Click(object sender, RoutedEventArgs e) => NavDash.IsChecked = true;
}
