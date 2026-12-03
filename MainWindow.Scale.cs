using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// O app se ajusta ao monitor e ao tamanho da janela (maximizada ou não): abre proporcional à área de trabalho e
/// escala tudo junto (menu, páginas, painel dos módulos). No Dashboard, encolhe mais um pouco se for preciso para
/// caber inteiro sem rolar — até o limite de leitura (UiScale.Min); daí em diante, rola.
/// </summary>
public partial class MainWindow
{
    private double _uiScale = 1;
    private readonly DispatcherTimer _scaleDebounce = new() { Interval = TimeSpan.FromMilliseconds(90) };

    private void InitUiScale()
    {
        var work = SystemParameters.WorkArea;
        (Width, Height) = UiScale.StartSize(work.Width, work.Height);
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);

        _scaleDebounce.Tick += (_, _) => { _scaleDebounce.Stop(); ApplyUiScale(); };
        SizeChanged += (_, _) => { _scaleDebounce.Stop(); _scaleDebounce.Start(); };
        Loaded += (_, _) => ApplyUiScale();
        // Conteúdo do Dashboard mudou de altura (hardware chegou, recomendações) ou a página apareceu: tenta caber.
        PageDash.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) FitDashboard();
        };
        PageDash.IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(FitDashboard, DispatcherPriority.Loaded);
    }

    /// <summary>Escala de base pelo tamanho da janela (sem a borda de 1 px).</summary>
    private double _baseScale = 1;
    private int _fitBudget;

    private void ApplyUiScale()
    {
        double w = Root.ActualWidth - Root.BorderThickness.Left - Root.BorderThickness.Right;
        double h = Root.ActualHeight - Root.BorderThickness.Top - Root.BorderThickness.Bottom;
        _baseScale = UiScale.ForWindow(w, h);
        _fitBudget = 8; // ajustes por tamanho de janela: evita vai-e-volta quando o texto quebra de linha
        SetUiScale(_baseScale);
        Dispatcher.BeginInvoke(FitDashboard, DispatcherPriority.Loaded);
    }

    private void FitDashboard()
    {
        if (!PageDash.IsVisible || _fitBudget <= 0) return;
        // Teto: um pouco acima da escala da janela, para o Dashboard ocupar a altura toda sem sobrar faixa vazia.
        double next = UiScale.FitToHeight(_uiScale, PageDash.ViewportHeight, PageDash.ExtentHeight,
            Math.Min(UiScale.Max, _baseScale * 1.12));
        if (next == _uiScale) return;
        _fitBudget--;
        SetUiScale(next);
    }

    private void SetUiScale(double scale)
    {
        if (Math.Abs(scale - _uiScale) < 0.001) return;
        _uiScale = scale;
        UiScaleTransform.ScaleX = UiScaleTransform.ScaleY = scale;
        // Texto em modo "Display" fica borrado fora da escala 1; "Ideal" escala limpo.
        TextOptions.SetTextFormattingMode(this, Math.Abs(scale - 1) < 0.01 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
    }
}
