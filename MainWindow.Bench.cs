using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Aba Desempenho: o teste honesto antes/depois. A pessoa mede o PC, otimiza (pode reiniciar — o "antes" fica guardado
/// em disco) e mede de novo; a tela mostra os números medidos lado a lado, com o que não melhorou aparecendo como está.
/// Toda a matemática é pura em <see cref="BenchmarkReport"/>; a medição ao vivo em <see cref="PerfMeter"/>.
/// </summary>
public partial class MainWindow
{
    private PerfSnapshot? _perfBefore;
    private bool _benchInit;
    private bool _benchBusy;

    private void EnsureBench()
    {
        if (_benchInit) return;
        _benchInit = true;
        _perfBefore = PerfBaselineStore.Load(); // pode ter sobrevivido a um reinício da otimização
        RenderBenchState();
    }

    private void RenderBenchState()
    {
        bool hasBefore = _perfBefore != null;
        BtnMeasureBefore.Visibility = hasBefore ? Visibility.Collapsed : Visibility.Visible;
        BenchBeforeBox.Visibility = hasBefore ? Visibility.Visible : Visibility.Collapsed;
        BtnMeasureAfter.Visibility = hasBefore ? Visibility.Visible : Visibility.Collapsed;
        BtnBenchReset.Visibility = hasBefore ? Visibility.Visible : Visibility.Collapsed;
        BenchResultBox.Visibility = Visibility.Collapsed;
        if (hasBefore) BenchBeforeText.Text = SummaryLine(_perfBefore!);
    }

    private static string SummaryLine(PerfSnapshot s)
    {
        string f1(double v) => v.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
        return $"Índice {BenchmarkReport.Responsiveness(s)} · engasgo {Math.Round(s.JitterP99Us)} µs · "
             + $"timer {s.TimerResolutionMs.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',')} ms · "
             + $"CPU em repouso {f1(s.CpuBusyPercent)}% · RAM livre {s.RamFreeMb} MB";
    }

    private async void MeasureBefore_Click(object sender, RoutedEventArgs e)
    {
        var snap = await RunMeasure();
        if (snap == null) return;
        _perfBefore = snap;
        try { PerfBaselineStore.Save(snap); }
        catch (Exception ex) { App.ReportUnexpected(ex, "Salvar medição (antes)"); }
        RenderBenchState();
    }

    private async void MeasureAfter_Click(object sender, RoutedEventArgs e)
    {
        if (_perfBefore is not { } before) return;
        var after = await RunMeasure();
        if (after == null) return;
        ShowComparison(before, after);
    }

    private void BenchReset_Click(object sender, RoutedEventArgs e)
    {
        _perfBefore = null;
        PerfBaselineStore.Clear();
        RenderBenchState();
    }

    private async Task<PerfSnapshot?> RunMeasure()
    {
        if (_benchBusy) return null;
        _benchBusy = true;
        BenchBusy.Visibility = Visibility.Visible;
        BtnMeasureBefore.IsEnabled = false;
        BtnMeasureAfter.IsEnabled = false;
        try
        {
            return await Task.Run(() => PerfMeter.Measure());
        }
        catch (Exception ex)
        {
            App.ReportUnexpected(ex, "Medir desempenho");
            return null;
        }
        finally
        {
            _benchBusy = false;
            BenchBusy.Visibility = Visibility.Collapsed;
            BtnMeasureBefore.IsEnabled = true;
            BtnMeasureAfter.IsEnabled = true;
        }
    }

    /// <summary>Última comparação mostrada (a troca de tema pinta de novo).</summary>
    private (PerfSnapshot Before, PerfSnapshot After)? _benchShown;

    private void ShowComparison(PerfSnapshot before, PerfSnapshot after)
    {
        _benchShown = (before, after);
        // PC ocupado numa das medições (ex.: recém-ligado): a comparação não é justa. Avisa e não dá veredito.
        var caveat = BenchmarkReport.MeasurementCaveat(before, after);
        if (caveat != null)
        {
            BenchHeadline.Text = caveat;
            BenchHeadline.Foreground = (Brush)FindResource("Warn");
        }
        else
        {
            var (verdict, text) = BenchmarkReport.Headline(before, after);
            BenchHeadline.Text = text;
            BenchHeadline.Foreground = verdict switch
            {
                BenchmarkVerdict.Better => (Brush)FindResource("Ok"),
                BenchmarkVerdict.Worse => (Brush)FindResource("Danger"),
                _ => (Brush)FindResource("Fg"),
            };
        }

        var ok = (Brush)FindResource("Ok");
        var danger = (Brush)FindResource("Danger");
        var muted = (Brush)FindResource("Muted");
        BenchCompareList.ItemsSource = BenchmarkReport.Compare(before, after).Select(m => new BenchRow(
            m.Label, m.BeforeText, m.AfterText, m.DeltaText,
            m.Trend switch { MetricTrend.Better => ok, MetricTrend.Worse => danger, _ => muted },
            m.Trend switch { MetricTrend.Better => "▲", MetricTrend.Worse => "▼", _ => "=" })).ToList();

        BenchResultBox.Visibility = Visibility.Visible;
        if (IsLoaded) Entrance.Play(BenchResultBox);
    }

    private sealed record BenchRow(string Label, string BeforeText, string AfterText, string DeltaText, Brush Accent, string Arrow);
}
