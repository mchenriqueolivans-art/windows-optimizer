using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Dashboard HIDRA (11 Dez 2026): histórico em memória das leituras reais (CPU, RAM, GPU, disco) desta sessão,
/// para os mini-gráficos dos cartões e o gráfico "Desempenho do Sistema". Nada é salvo nem inventado: se o painel
/// ficar parado (janela minimizada ou outra aba), o histórico recomeça para o eixo de tempo continuar verdadeiro.
/// </summary>
public partial class MainWindow
{
    private const double DashSampleSeconds = 2;
    private const int DashHistoryMax = 450; // 15 min a cada 2 s
    private const int DashSparkPoints = 30;  // 1 min nos cartões
    private readonly List<double> _histCpu = new(), _histRam = new(), _histGpu = new(), _histDisk = new();
    private DateTime _histLast = DateTime.MinValue;
    private int _chartMinutes = 5;

    private static void Push(List<double> list, double value)
    {
        list.Add(value);
        if (list.Count > DashHistoryMax) list.RemoveAt(0);
    }

    /// <summary>Chamado a cada leitura do painel. Lacuna maior que 3 amostras = histórico recomeça.</summary>
    private void RecordDashSample(double? cpu, double? ram, double? gpu, double? disk)
    {
        var now = DateTime.UtcNow;
        if (_histLast != DateTime.MinValue && (now - _histLast).TotalSeconds > DashSampleSeconds * 3)
        {
            _histCpu.Clear(); _histRam.Clear(); _histGpu.Clear(); _histDisk.Clear();
        }
        _histLast = now;
        if (cpu is { } c) Push(_histCpu, c);
        if (ram is { } r) Push(_histRam, r);
        if (gpu is { } g) Push(_histGpu, g);
        if (disk is { } d) Push(_histDisk, d);
        PaintDashHistory();
    }

    private static IReadOnlyList<int> Spark(List<double> list) =>
        list.Skip(Math.Max(0, list.Count - DashSparkPoints)).Select(v => (int)Math.Round(v)).ToArray();

    private IReadOnlyList<double> Window(List<double> list)
    {
        int take = (int)(_chartMinutes * 60 / DashSampleSeconds) + 1;
        return list.Skip(Math.Max(0, list.Count - take)).ToArray();
    }

    private Color ResColor(string key, Color fallback) =>
        TryFindResource(key) is SolidColorBrush b ? b.Color : fallback;

    private void PaintDashHistory()
    {
        if (DashPerfChart is null) return;
        var cpuColor = ResColor("ChartCpu", Color.FromRgb(0x00, 0xD6, 0x8F));
        var ramColor = ResColor("ChartRam", Color.FromRgb(0x2D, 0xD4, 0xBF));
        DashCpuSpark.Stroke = cpuColor; DashGpuSpark.Stroke = cpuColor;
        DashRamSpark.Stroke = ramColor; DashDiskSpark.Stroke = ramColor;
        DashCpuSpark.Values = Spark(_histCpu);
        DashRamSpark.Values = Spark(_histRam);
        DashGpuSpark.Values = Spark(_histGpu);
        DashDiskSpark.Values = Spark(_histDisk);
        DashPerfChart.CpuColor = cpuColor;
        DashPerfChart.RamColor = ramColor;
        DashPerfChart.SecondsPerSample = DashSampleSeconds;
        DashPerfChart.Cpu = Window(_histCpu);
        DashPerfChart.Ram = Window(_histRam);
        DashPerfNote.Text = _histCpu.Count < 2
            ? "Medido neste PC desde que o painel abriu."
            : $"Medido neste PC a cada {DashSampleSeconds:0} s  •  {_histCpu.Count} leituras nesta sessão";
    }

    private void DashPeriod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out var minutes))
        {
            _chartMinutes = minutes;
            PaintDashHistory();
        }
    }
}
