using System.Diagnostics;
using System.Management;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>Uma peça recomendada na tela (PartCard).</summary>
public sealed record PartCardRow(PartsAdvisor.Suggestion Part, Geometry Icon, Brush LabelWash, Brush LabelInk)
{
    public string Label => Part.Label.ToUpperInvariant();
    public string Name => Part.Name;
    public string Fit => Part.Fit;
    public string Note => Part.Note ?? "";
    public Visibility NoteVisibility => string.IsNullOrEmpty(Part.Note) ? Visibility.Collapsed : Visibility.Visible;
    public string Gain => PartsAdvisor.GainText(Part.GainPct);
    public Visibility GainVisibility => Part.GainPct is > 0 ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>Um botão de loja do painel "Onde comprar".</summary>
public sealed record StoreTileRow(PartStore Store, string Part)
{
    public string Name => Store.Name;
    public Brush Background => Brush(Store.Background);
    public Brush Foreground => Brush(Store.Foreground);
    private static Brush Brush(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
}

/// <summary>Peças recomendadas no fim do Diagnóstico + painel das lojas (ideia do dono, 3 Dez 2026).</summary>
public partial class MainWindow
{
    private bool _partsKeysHooked;

    /// <summary>O que o PC tem (lido do Windows na hora, só leitura).</summary>
    private sealed record PartsFacts(string Cpu, List<string> Gpus, bool HasBattery, int Width, int Height, string Board);

    private static PartsFacts ReadPartsFacts()
    {
        // Para mostrar a tela com outro PC (teste): HERMES_PARTS_DEMO="Ryzen 5 3600;RTX 4070 Super;1920x1080".
        var demo = Environment.GetEnvironmentVariable("HERMES_PARTS_DEMO");
        if (!string.IsNullOrWhiteSpace(demo))
        {
            var p = demo.Split(';');
            var size = (p.Length > 2 ? p[2] : "1920x1080").Split('x');
            return new PartsFacts("AMD " + p[0], p.Length > 1 ? new List<string> { p[1] } : new(), false,
                int.TryParse(size[0], out var w) ? w : 1920, size.Length > 1 && int.TryParse(size[1], out var h) ? h : 1080, "");
        }

        string cpu = "", board = "";
        var gpus = new List<string>();
        int width = 0, height = 0;
        bool battery = false;
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            foreach (var o in s.Get()) using (o) { cpu = o["Name"]?.ToString()?.Trim() ?? ""; break; }
        }
        catch (Exception) { }
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, CurrentHorizontalResolution, CurrentVerticalResolution FROM Win32_VideoController");
            foreach (var o in s.Get())
                using (o)
                {
                    if (o["Name"]?.ToString() is { Length: > 0 } n) gpus.Add(n.Trim());
                    int w = o["CurrentHorizontalResolution"] is { } wv ? Convert.ToInt32(wv) : 0;
                    int h = o["CurrentVerticalResolution"] is { } hv ? Convert.ToInt32(hv) : 0;
                    if ((long)w * h > (long)width * height) { width = w; height = h; }
                }
        }
        catch (Exception) { }
        try
        {
            using var s = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Battery");
            foreach (var o in s.Get()) using (o) { battery = true; break; }
        }
        catch (Exception) { }
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Product FROM Win32_BaseBoard");
            foreach (var o in s.Get()) using (o) { board = o["Product"]?.ToString()?.Trim() ?? ""; break; }
        }
        catch (Exception) { }
        return new PartsFacts(cpu, gpus, battery, width, height, board);
    }

    /// <summary>Lê o PC fora da tela e preenche a seção. Erro na leitura = seção escondida (nada inventado).</summary>
    private async void RefreshParts()
    {
        PartsAdvisor.Report report;
        try
        {
            report = await System.Threading.Tasks.Task.Run(() =>
            {
                var f = ReadPartsFacts();
                return PartsAdvisor.Analyze(f.Cpu, f.Gpus, f.HasBattery, f.Width, f.Height, f.Board);
            });
        }
        catch (Exception)
        {
            PartsSection.Visibility = Visibility.Collapsed;
            return;
        }
        ShowParts(report);
    }

    private void ShowParts(PartsAdvisor.Report r)
    {
        (string pill, string ink, string wash) = r.Verdict switch
        {
            PartsAdvisor.Verdict.CpuLimits => ("GARGALO NO PROCESSADOR", "Warn", "WarnWash"),
            PartsAdvisor.Verdict.GpuLimits => ("A PLACA DE VÍDEO É O LIMITE", "Violet", "VioletWash"),
            PartsAdvisor.Verdict.Integrated => ("SEM PLACA DE VÍDEO DEDICADA", "Violet", "VioletWash"),
            PartsAdvisor.Verdict.Balanced => ("EQUILIBRADO", "Ok", "OkWash"),
            PartsAdvisor.Verdict.Laptop => ("NOTEBOOK", "Muted", "VioletWash"),
            _ => ("SEM ESTIMATIVA", "Muted", "VioletWash"),
        };
        PartsVerdictText.Text = pill;
        PartsVerdictText.Foreground = Res(ink);
        PartsVerdictPill.Background = Res(wash);
        PartsHeadline.Text = r.Headline;
        PartsDetail.Text = r.Detail;

        bool compared = r.Verdict is PartsAdvisor.Verdict.CpuLimits or PartsAdvisor.Verdict.GpuLimits
            or PartsAdvisor.Verdict.Balanced or PartsAdvisor.Verdict.Integrated;
        PartsFootnote.Text = !compared ? ""
            : string.IsNullOrEmpty(r.Resolution)
                ? "Estimativa feita com médias públicas de testes em jogos. O resultado real muda de jogo para jogo."
                : $"Estimativa para a resolução do seu monitor ({r.Resolution}), feita com médias públicas de testes em jogos. O resultado real muda de jogo para jogo.";
        PartsFootnote.Visibility = compared ? Visibility.Visible : Visibility.Collapsed;

        PartsCpuName.Text = string.IsNullOrWhiteSpace(r.CpuName) ? "Indisponível" : r.CpuName;
        PartsGpuName.Text = string.IsNullOrWhiteSpace(r.GpuName) ? "Indisponível" : r.GpuName;
        PartsCpuBar.Value = r.CpuBar;
        PartsGpuBar.Value = r.GpuBar;
        PartsCpuBar.Visibility = PartsGpuBar.Visibility = compared ? Visibility.Visible : Visibility.Collapsed;

        var cpuIcon = (Geometry)FindResource("Ico.Cpu");
        var gpuIcon = (Geometry)FindResource("Ico.Gpu");
        PartCardRow Row(PartsAdvisor.Suggestion s) =>
            new(s, s.IsCpu ? cpuIcon : gpuIcon,
                Res(s.Label == "Equilíbrio ideal" ? "OkWash" : "VioletWash"), Res(s.Label == "Equilíbrio ideal" ? "Ok" : "Violet"));
        PartsCpuList.ItemsSource = r.CpuPicks.Select(Row).ToList();
        PartsGpuList.ItemsSource = r.GpuPicks.Select(Row).ToList();
        PartsCpuEmptyText.Text = r.CpuEmpty;
        PartsGpuEmptyText.Text = r.GpuEmpty;
        PartsCpuEmpty.Visibility = r.CpuPicks.Count == 0 && r.CpuEmpty.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PartsGpuEmpty.Visibility = r.GpuPicks.Count == 0 && r.GpuEmpty.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Notebook ou peça desconhecida: sem listas (só o cartão explicando).
        PartsLists.Visibility = compared ? Visibility.Visible : Visibility.Collapsed;
        PartsSection.Visibility = Visibility.Visible;
    }

    // ---------------- Painel "Onde comprar" ----------------

    private void PartShop_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PartCardRow row) return;
        if (!_partsKeysHooked)
        {
            _partsKeysHooked = true;
            PreviewKeyDown += (_, k) =>
            {
                if (k.Key == Key.Escape && StoreSheet.Visibility == Visibility.Visible)
                {
                    CloseStores();
                    k.Handled = true;
                }
            };
        }
        StorePart.Text = row.Name;
        StoreIcon.Data = row.Icon;
        StoreList.ItemsSource = PartStores.All.Select(s => new StoreTileRow(s, row.Name)).ToList();
        StoreAffiliate.Visibility = PartStores.AnyAffiliate ? Visibility.Visible : Visibility.Collapsed;
        StoreSheet.Visibility = Visibility.Visible;
        if (IsLoaded) Entrance.Play(StoreCard);
        Dispatcher.BeginInvoke(new Action(() => StoreCard.Focus()), DispatcherPriority.Input);
    }

    private void StoreTile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not StoreTileRow tile) return;
        try { Process.Start(new ProcessStartInfo(PartStores.Url(tile.Store, tile.Part)) { UseShellExecute = true }); }
        catch (Exception) { /* sem navegador padrão: o painel continua aberto */ }
    }

    private void CloseStores() => StoreSheet.Visibility = Visibility.Collapsed;
    private void StoreBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseStores();
    private void StoreClose_Click(object sender, RoutedEventArgs e) => CloseStores();
}
