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
public sealed record StoreTileRow(PartStore Store, PartsAdvisor.Suggestion Part)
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
    private sealed record PartsFacts(string Cpu, List<string> Gpus, bool HasBattery, int Width, int Height, string Board,
        PartsAdvisor.PcExtras Extras);

    private static PartsFacts ReadPartsFacts()
    {
        var extras = ReadExtras();
        // Para mostrar a tela com outro PC (teste): HERMES_PARTS_DEMO="Ryzen 5 3600;RTX 4070 Super;1920x1080[;notebook]".
        // Só no build de desenvolvimento (DEBUG); o app publicado sempre lê o PC de verdade.
#if DEBUG
        var demo = Environment.GetEnvironmentVariable("HERMES_PARTS_DEMO");
#else
        string? demo = null;
#endif
        if (!string.IsNullOrWhiteSpace(demo))
        {
            var p = demo.Split(';');
            var size = (p.Length > 2 ? p[2] : "1920x1080").Split('x');
            return new PartsFacts("AMD " + p[0], p.Length > 1 ? new List<string> { p[1] } : new(), p.Length > 3 && p[3] == "notebook",
                int.TryParse(size[0], out var w) ? w : 1920, size.Length > 1 && int.TryParse(size[1], out var h) ? h : 1080, "", extras);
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
        return new PartsFacts(cpu, gpus, battery, width, height, board, extras);
    }

    private static readonly System.Text.RegularExpressions.Regex MicWord = new(
        @"MICRO|\bMIC\b|HEADSET|HANDS-FREE|LINE IN|ENTRADA DE LINHA", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Memória, disco do C:, monitor e microfones. Cada leitura falha sozinha (fica vazia = sem sugestão).</summary>
    private static PartsAdvisor.PcExtras ReadExtras()
    {
        var x = new PartsAdvisor.PcExtras();
        try
        {
            double total = 0, biggest = 0;
            int modules = 0, type = 0, speed = 0;
            bool soDimm = false;
            using (var s = new ManagementObjectSearcher("SELECT Capacity, SMBIOSMemoryType, FormFactor, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory"))
                foreach (var o in s.Get())
                    using (o)
                    {
                        double gb = Convert.ToDouble(o["Capacity"] ?? 0) / (1L << 30);
                        if (gb <= 0) continue;
                        modules++;
                        total += gb;
                        biggest = Math.Max(biggest, gb);
                        type = Math.Max(type, Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0));
                        speed = Math.Max(speed, Math.Max(Convert.ToInt32(o["Speed"] ?? 0), Convert.ToInt32(o["ConfiguredClockSpeed"] ?? 0)));
                        soDimm |= Convert.ToInt32(o["FormFactor"] ?? 0) == 12;
                    }
            int slots = 0;
            using (var s = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray"))
                foreach (var o in s.Get()) using (o) slots += Convert.ToInt32(o["MemoryDevices"] ?? 0);
            x = x with
            {
                RamGb = total, RamModules = modules, RamSlots = slots, RamType = DashboardFacts.RamTypeName(type),
                RamMts = speed, RamSoDimm = soDimm, RamModuleGb = biggest,
            };
        }
        catch (Exception) { }
        try
        {
            var c = new System.IO.DriveInfo("C");
            if (c.IsReady && c.TotalSize > 0) x = x with { DiskFree = (double)c.AvailableFreeSpace / c.TotalSize };
            string? number = null;
            using (var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = 'C'"))
                foreach (var o in s.Get()) using (o) { number = o["DiskNumber"]?.ToString(); break; }
            if (number is not null)
                using (var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, MediaType, BusType FROM MSFT_PhysicalDisk"))
                    foreach (var o in s.Get())
                        using (o)
                            if (o["DeviceId"]?.ToString() == number)
                                x = x with { DiskMedia = DashboardFacts.MediaName(Convert.ToInt32(o["MediaType"] ?? 0), Convert.ToInt32(o["BusType"] ?? 0)) };
        }
        catch (Exception) { }
        try
        {
            if (PcDiagnosticsCollector.ReadMonitor() is { } m) x = x with { MonitorMaxHz = Math.Max(m.MaxHz, m.CurrentHz), MonitorHeight = m.Height };
        }
        catch (Exception) { }
        try
        {
            var mics = new List<string>();
            using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE PNPClass = 'AudioEndpoint'"))
                foreach (var o in s.Get())
                    using (o)
                        if (o["Name"]?.ToString() is { Length: > 0 } n && MicWord.IsMatch(n)) mics.Add(n.Trim());
            x = x with { Microphones = mics, MicsRead = true };
        }
        catch (Exception) { }
        return x;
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
                return PartsAdvisor.Analyze(f.Cpu, f.Gpus, f.HasBattery, f.Width, f.Height, f.Board, f.Extras);
            });
        }
        catch (Exception)
        {
            PartsSection.Visibility = Visibility.Collapsed;
            return;
        }
        _lastParts = report;
        ShowParts(report);
    }

    /// <summary>A última leitura das peças (o relatório exportado usa a mesma).</summary>
    private PartsAdvisor.Report? _lastParts;

    internal static string PartsPill(PartsAdvisor.Verdict v) => v switch
    {
        PartsAdvisor.Verdict.CpuLimits => "GARGALO NO PROCESSADOR",
        PartsAdvisor.Verdict.GpuLimits => "A PLACA DE VÍDEO É O LIMITE",
        PartsAdvisor.Verdict.Integrated => "SEM PLACA DE VÍDEO DEDICADA",
        PartsAdvisor.Verdict.Balanced => "EQUILIBRADO",
        PartsAdvisor.Verdict.Laptop => "NOTEBOOK",
        _ => "SEM ESTIMATIVA",
    };

    internal static bool PartsCompared(PartsAdvisor.Report r) => r.Verdict is PartsAdvisor.Verdict.CpuLimits or PartsAdvisor.Verdict.GpuLimits
        or PartsAdvisor.Verdict.Balanced or PartsAdvisor.Verdict.Integrated;

    internal static string PartsFootnoteText(PartsAdvisor.Report r) => !PartsCompared(r) ? ""
        : string.IsNullOrEmpty(r.Resolution)
            ? "Estimativa feita com médias públicas de testes em jogos. O resultado real muda de jogo para jogo."
            : $"Estimativa para a resolução do seu monitor ({r.Resolution}), feita com médias públicas de testes em jogos. O resultado real muda de jogo para jogo.";

    private void ShowParts(PartsAdvisor.Report r)
    {
        (string ink, string wash) = r.Verdict switch
        {
            PartsAdvisor.Verdict.CpuLimits => ("Warn", "WarnWash"),
            PartsAdvisor.Verdict.Balanced => ("Ok", "OkWash"),
            PartsAdvisor.Verdict.Laptop or PartsAdvisor.Verdict.Unknown => ("Muted", "VioletWash"),
            _ => ("Violet", "VioletWash"),
        };
        PartsVerdictText.Text = PartsPill(r.Verdict);
        PartsVerdictText.Foreground = Res(ink);
        PartsVerdictPill.Background = Res(wash);
        PartsHeadline.Text = r.Headline;
        PartsDetail.Text = r.Detail;

        bool compared = PartsCompared(r);
        PartsFootnote.Text = PartsFootnoteText(r);
        PartsFootnote.Visibility = compared ? Visibility.Visible : Visibility.Collapsed;

        PartsCpuName.Text = string.IsNullOrWhiteSpace(r.CpuName) ? "Indisponível" : r.CpuName;
        PartsGpuName.Text = string.IsNullOrWhiteSpace(r.GpuName) ? "Indisponível" : r.GpuName;
        PartsCpuBar.Value = r.CpuBar;
        PartsGpuBar.Value = r.GpuBar;
        PartsCpuBar.Visibility = PartsGpuBar.Visibility = compared ? Visibility.Visible : Visibility.Collapsed;

        var cpuIcon = (Geometry)FindResource("Ico.Cpu");
        var gpuIcon = (Geometry)FindResource("Ico.Gpu");
        PartCardRow Row(PartsAdvisor.Suggestion s) =>
            new(s, s.IconKey is { } key ? (Geometry)FindResource(key) : s.IsCpu ? cpuIcon : gpuIcon,
                Res(s.Label == "Equilíbrio ideal" ? "OkWash" : "VioletWash"), Res(s.Label == "Equilíbrio ideal" ? "Ok" : "Violet"));
        PartsCpuList.ItemsSource = r.CpuPicks.Select(Row).ToList();
        PartsGpuList.ItemsSource = r.GpuPicks.Select(Row).ToList();
        PartsExtraList.ItemsSource = r.Extras.Select(Row).ToList();
        PartsExtras.Visibility = r.Extras.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
        StoreList.ItemsSource = PartStores.All.Select(s => new StoreTileRow(s, row.Part)).ToList();
        StoreAffiliate.Visibility = PartStores.AnyAffiliate ? Visibility.Visible : Visibility.Collapsed;
        StoreSheet.Visibility = Visibility.Visible;
        if (IsLoaded) Entrance.Play(StoreCard);
        Dispatcher.BeginInvoke(new Action(() => StoreCard.Focus()), DispatcherPriority.Input);
    }

    private void StoreTile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not StoreTileRow tile) return;
        try { LinkOpener.Open(PartStores.Url(tile.Store, tile.Part.QueryFor(tile.Store.Name))); }
        catch (Exception) { /* sem navegador padrão: o painel continua aberto */ }
    }

    private void CloseStores() => StoreSheet.Visibility = Visibility.Collapsed;
    private void StoreBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseStores();
    private void StoreClose_Click(object sender, RoutedEventArgs e) => CloseStores();
}
