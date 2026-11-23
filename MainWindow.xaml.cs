using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LibreHardwareMonitor.Hardware;

namespace ResetExplode;

public partial class MainWindow : Window
{
    private readonly SensorMonitor _monitor;
    private readonly DispatcherTimer _timer;

    // Placa de vídeo
    private List<GpuInfo> _gpus = new();
    private GpuInfo? _gpu;

    // Configurações e nome da CPU
    private readonly AppSettings _settings = AppSettings.Load();
    private GamePreferenceRestoreService _gamePreferenceRestore = null!;
    private string _cpuName = "";

    // OTIMIZAR
    private List<BackgroundApp> _apps = new();
    private readonly List<Tweak> _tweaks = WindowsTweaks.All(); // só as definições; o estado é lido ao abrir a página
    private bool _optInit;

    private Brush Fg => (Brush)FindResource("Fg");

    public MainWindow()
    {
        InitializeComponent();
        _gamePreferenceRestore = new GamePreferenceRestoreService(
            GameLauncher.CreatePreferenceStore(), _settings.GamePreferenceBackups, _settings.Save);
        var pendingGamePreferenceFailures = App.StartInOptimizationTestMode
            ? Array.Empty<string>()
            : _gamePreferenceRestore.RestoreAll();
        if (pendingGamePreferenceFailures.Count > 0)
            MessageBox.Show(this,
                "O app não conseguiu restaurar algumas preferências temporárias de jogos. Elas continuam salvas para nova tentativa:\n\n" +
                string.Join("\n", pendingGamePreferenceFailures),
                "BLACK HOLE · restauração pendente", MessageBoxButton.OK, MessageBoxImage.Warning);
        ThemeManager.Apply(_settings.LightTheme);
        UpdateThemeButton();
        RefreshOptimizationPageState();
        ShowPage("PageDash");

        // Sensores (visão geral e rodapé do menu): as leituras começam quando a detecção do hardware termina (LoadHardwareAsync).
        _monitor = new SensorMonitor();
        SystemSub.Text = "Lendo informações do sistema…";

        SnapshotUsb();
        RefreshDrives();
        TitlePage.Text = "Visão geral";
        UpdateDashboard();

        if (App.StartInOptimizationTestMode)
        {
            _optimizationTestSession = _optimizationTestSession.Enable();
            RefreshTestModeIsolation();
            RefreshWorkflow();
            NavOptimizeMain.IsChecked = true;
        }

        // A janela aparece já; as coletas pesadas (WMI, sensores, GPU) rodam em paralelo fora da thread da janela.
        Loaded += async (_, _) => await LoadHardwareAsync();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            _monitor.Refresh();
            UpdateSideCpu();
            UpdateGpuLive();
            UpdateCpuSensorWarning();
            CollectDashSample();
            if (PageOptimize.IsVisible)
            {
                UpdateRamStatus();
                RefreshOptimizationPageState();
            }
        };
        _timer.Start();

        StateChanged += (_, _) =>
        {
            // Sem borda nativa, a janela maximizada vaza ~7 px para fora da tela.
            bool max = WindowState == WindowState.Maximized;
            Root.Margin = max ? new Thickness(7) : new Thickness(0);
            BtnMax.Content = max ? "" : "";
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _toast?.Close();
            if (!App.StartInOptimizationTestMode)
            {
                var restoreFailures = _gamePreferenceRestore.RestoreAll();
                if (restoreFailures.Count > 0) System.Diagnostics.Debug.WriteLine("Game preference restore pending: " + string.Join("; ", restoreFailures));
            }
            _monitor.Dispose();
        };
    }

    /// <summary>Coletas lentas da abertura, em paralelo e fora da thread da janela; cada parte preenche a tela quando fica pronta.</summary>
    private async Task LoadHardwareAsync()
    {
        async Task LoadInfo()
        {
            try
            {
                var info = await Task.Run(SystemInfoCollector.Collect);
                InfoCategories.ItemsSource = info;
                InfoCategories.SelectedIndex = 0;
                SystemSub.Text = $"{Environment.MachineName} · {info.Count} categorias";
            }
            catch (Exception ex) { SystemSub.Text = $"Não foi possível ler as informações do sistema: {ex.Message}"; }
        }

        async Task LoadSensors()
        {
            try { await _monitor.OpenAsync(); }
            catch (Exception ex)
            {
                // Sem sensores, a visão geral e o rodapé do menu continuam sem leitura.
                System.Diagnostics.Debug.WriteLine("Sensores indisponíveis: " + ex.Message);
                return;
            }
            _monitor.Refresh();
            UpdateCpuSensorWarning();
            UpdateDashboard();
        }

        async Task LoadGpu()
        {
            try { _gpus = await Task.Run(GpuInfoCollector.Collect); }
            catch { _gpus = new(); }
            for (int i = 0; i < _gpus.Count && _gpus.Count > 1; i++)
            {
                var g = _gpus[i];
                var chip = new RadioButton { Content = g.Name, GroupName = "Gpu", Style = (Style)FindResource("Chip"), IsChecked = i == 0 };
                chip.Checked += (_, _) => ShowGpu(g);
                GpuChips.Children.Add(chip);
            }
            if (_gpus.Count > 0) ShowGpu(_gpus[0]);

            // Dependem do nome da GPU/CPU
            InitCpuName();
            UpdateDashboard();
        }

        await Task.WhenAll(LoadInfo(), LoadSensors(), LoadGpu());
    }

    // ---------------- Sensores da CPU (PawnIO) ----------------

    /// <summary>Mostra o aviso no menu quando temperatura/consumo da CPU não respondem, com o motivo provável.</summary>
    private void UpdateCpuSensorWarning()
    {
        if (!_monitor.IsOpen) return; // ainda detectando: não acusar falta de sensor antes da hora
        var p = _monitor.DiagnoseCpuSensors();
        CpuSensorWarn.Visibility = p == SensorMonitor.CpuSensorProblem.None ? Visibility.Collapsed : Visibility.Visible;
        CpuSensorWarnText.Text = p switch
        {
            SensorMonitor.CpuSensorProblem.NotElevated => "Sem permissão de administrador.",
            SensorMonitor.CpuSensorProblem.PawnIOMissing => "Falta o driver PawnIO.",
            SensorMonitor.CpuSensorProblem.ReadFailed => "O driver não respondeu.",
            _ => ""
        };
    }

    private void BtnFixCpuSensors_Click(object sender, RoutedEventArgs e)
    {
        var p = _monitor.DiagnoseCpuSensors();
        string why = SensorMonitor.Explain(p);
        if (p != SensorMonitor.CpuSensorProblem.PawnIOMissing)
        {
            MessageBox.Show(why, "BLACK HOLE", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // winget vem com o Windows 11 e com o Windows 10 atualizado (App Installer).
        string winget = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                               @"Microsoft\WindowsApps\winget.exe");
        if (!System.IO.File.Exists(winget))
        {
            MessageBox.Show(why + "\n\nO instalador de pacotes do Windows (winget) não foi encontrado neste PC. " +
                            "Atualize o \"Instalador de Aplicativo\" pela Microsoft Store e use o botão de novo, " +
                            "ou instale o PawnIO (autor: namazso) manualmente.",
                            "BLACK HOLE", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var r = MessageBox.Show(why + "\n\nInstalar o PawnIO agora? Vai abrir uma janela com o instalador do Windows (winget). " +
                                "Quando terminar, feche o BLACK HOLE e abra de novo.",
                                "BLACK HOLE", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            "/k winget install --id namazso.PawnIO -e --accept-package-agreements --accept-source-agreements" +
            " && echo. && echo Pronto! Feche esta janela e reabra o BLACK HOLE.")
        { UseShellExecute = true });
    }

    // ---------------- Janela / navegação ----------------

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageMyPc == null) return; // disparado durante InitializeComponent
        var item = (FrameworkElement)sender;
        string page = (string)item.Tag;
        ShowPage(page);

        // O nome do item do menu aparece na barra de título, ao lado da marca.
        TitlePage.Text = item is ContentControl { Content: Panel panel }
            ? panel.Children.OfType<TextBlock>().LastOrDefault()?.Text ?? "" : "";

        // Algumas páginas carregam dados só quando abertas.
        switch (page)
        {
            case "PageDash": UpdateDashboard(); break;
            case "PageMyPc": RefreshMyPc(); break;
            case "PageStartup": ScanStartup(); break;
            case "PageOptimize": InitOptimize(); break;
        }
    }

    private FrameworkElement[] ContentPages => new FrameworkElement[]
    {
        PageDash, PageAntiCheat, PageDefender, PageMyPc,
        PageOptimize,
        PageStartup
    };

    private void ShowPage(string name)
    {
        foreach (var p in ContentPages)
            p.Visibility = p.Name == name ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- Meu PC (Sistema, Placa de vídeo, Discos, Energia e Rede em uma página) ----------------

    /// <summary>
    /// Releitura das seções quando a página Meu PC é aberta. Sistema e Placa de vídeo já chegam prontos da
    /// abertura do app (LoadHardwareAsync); Discos e Energia são lidos aqui, em segundo plano; Rede só roda no botão TESTAR.
    /// Nenhum temporizador é criado: o estado da placa usa o temporizador geral e só enquanto a página está visível.
    /// </summary>
    private void RefreshMyPc()
    {
        RefreshDiskHealth();
        RefreshEnergy();
    }

    /// <summary>Abre a página Meu PC já rolada até uma seção (usado pelos atalhos da visão geral).</summary>
    private void OpenMyPcSection(string sectionName)
    {
        NavMyPc.IsChecked = true;
        if (FindName(sectionName) is not FrameworkElement section) return;
        // A seção só tem posição depois que a página aparece e é medida.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!PageMyPc.IsVisible || !section.IsDescendantOf(PageMyPc)) return;
            double top = section.TransformToAncestor(PageMyPc).Transform(new Point(0, 0)).Y;
            PageMyPc.ScrollToVerticalOffset(PageMyPc.VerticalOffset + top - 20);
        }), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Lista com rolagem própria dentro da página Meu PC: enquanto ela ainda tem para onde rolar, a roda do mouse
    /// rola a lista; no fim (ou quando ela não rola), a roda volta a rolar a página.
    /// </summary>
    private void MyPcNested_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var inner = sender as ScrollViewer ?? FindDescendant<ScrollViewer>((DependencyObject)sender);
        bool innerCanScroll = inner != null &&
            (e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight);
        if (innerCanScroll) return;
        e.Handled = true;
        PageMyPc.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
            Source = sender
        });
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    // ---------------- Sistema ----------------

    private void InfoCategories_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (InfoCategories.SelectedItem is not InfoNode node) return;
        InfoTitle.Text = node.Header;
        InfoDetails.ItemsSource = node.Children;
        bool storage = node.Header == "Armazenamento";
        DrivesPanel.Visibility = storage ? Visibility.Visible : Visibility.Collapsed;
        if (storage) RefreshDrives();
    }

    // ---------------- Unidades e dispositivos conectados ----------------

    private List<DriveCard> _drives = new();
    private Dictionary<string, UsbDevice> _usbPresent = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastVolumeEvent = DateTime.MinValue;
    private DispatcherTimer? _usbDebounce;
    private ToastWindow? _toast;

    private async void RefreshDrives()
    {
        _drives = await Task.Run(DriveMap.Read);
        DriveCards.ItemsSource = _drives;
        long total = _drives.Sum(d => d.Total), free = _drives.Sum(d => d.Free);
        DrivesSummary.Text = $"{_drives.Count} unidades · {DriveCard.Fmt(free)} livres de {DriveCard.Fmt(total)}";
    }

    private void Toast(string title, string text, string icon)
    {
        AddEvent(icon, title, text.Split('\n')[0], "");
        _toast ??= new ToastWindow();
        _toast.Notify(title, text, icon);
    }

    private async void SnapshotUsb()
    {
        try
        {
            var list = await Task.Run(UsbCleaner.List);
            _usbPresent = list.Where(d => d.Present).GroupBy(d => d.InstanceId).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }
        catch { }
    }

    /// <summary>WM_DEVICECHANGE: unidades (pendrive, HD externo) e qualquer dispositivo USB.</summary>
    private void OnDeviceChange(int ev, IntPtr lParam)
    {
        const int DBT_DEVNODES_CHANGED = 0x0007, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004, DBT_DEVTYP_VOLUME = 2;
        if ((ev == DBT_DEVICEARRIVAL || ev == DBT_DEVICEREMOVECOMPLETE) && lParam != IntPtr.Zero &&
            Marshal.ReadInt32(lParam, 4) == DBT_DEVTYP_VOLUME)
        {
            int mask = Marshal.ReadInt32(lParam, 12); // DEV_BROADCAST_VOLUME.dbcv_unitmask: bit 0 = A:
            var letters = Enumerable.Range(0, 26).Where(i => (mask & (1 << i)) != 0).Select(i => $"{(char)('A' + i)}:").ToList();
            _lastVolumeEvent = DateTime.Now;
            OnVolumes(letters, ev == DBT_DEVICEARRIVAL);
        }
        else if (ev == DBT_DEVNODES_CHANGED)
        {
            // Chega várias vezes seguidas por dispositivo: espera assentar e compara com a lista anterior.
            _usbDebounce ??= new DispatcherTimer(TimeSpan.FromMilliseconds(1500), DispatcherPriority.Normal, (_, _) =>
            {
                _usbDebounce!.Stop();
                DiffUsb();
            }, Dispatcher);
            _usbDebounce.Stop();
            _usbDebounce.Start();
        }
    }

    private async void OnVolumes(List<string> letters, bool arrived)
    {
        if (arrived) await Task.Delay(800); // o sistema de arquivos leva um instante para montar
        var before = _drives;
        var now = await Task.Run(DriveMap.Read);
        foreach (var l in letters)
        {
            if (arrived && now.FirstOrDefault(d => d.Letter.Equals(l, StringComparison.OrdinalIgnoreCase)) is { } d)
                Toast(d.Removable ? "Pendrive conectado" : "Unidade conectada",
                      $"{d.Title} · {DriveCard.Fmt(d.Free)} livres de {DriveCard.Fmt(d.Total)}" + (d.Disk.Length > 0 ? $"\n{d.Disk}" : ""), "");
            else if (!arrived)
            {
                var old = before.FirstOrDefault(d => d.Letter.Equals(l, StringComparison.OrdinalIgnoreCase));
                Toast("Unidade removida", old != null ? $"{old.Title} pode ser desconectada." : $"{l} removida.", "");
            }
        }
        _drives = now;

        // Discos físicos (lista abaixo dos cartões) também mudam com pendrive/HD externo.
        if (InfoCategories.ItemsSource is IEnumerable<InfoNode> cats && cats.FirstOrDefault(c => c.Header == "Armazenamento") is { } storage)
        {
            await Task.Run(() => SystemInfoCollector.RefreshDisks(storage));
            if (InfoCategories.SelectedItem == storage) { InfoDetails.ItemsSource = null; InfoDetails.ItemsSource = storage.Children; }
        }
        if (DrivesPanel.IsVisible) RefreshDrives();
    }

    private async void DiffUsb()
    {
        List<UsbDevice> list;
        try { list = await Task.Run(UsbCleaner.List); } catch { return; }
        var present = list.Where(d => d.Present).GroupBy(d => d.InstanceId)
                          .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var added = present.Values.Where(d => !_usbPresent.ContainsKey(d.InstanceId)).ToList();
        var removed = _usbPresent.Values.Where(d => !present.ContainsKey(d.InstanceId)).ToList();
        _usbPresent = present;

        // Pendrives já geram aviso de unidade: não repete com o nome genérico "armazenamento em massa".
        bool volumeJustNow = (DateTime.Now - _lastVolumeEvent).TotalSeconds < 4;
        static bool Storage(UsbDevice d) => d.Name.Contains("Mass Storage", StringComparison.OrdinalIgnoreCase) ||
                                            d.Name.Contains("Armazenamento", StringComparison.OrdinalIgnoreCase);
        // Um dispositivo composto (ex.: Arduino Leonardo) gera vários registros: anuncia o mais descritivo.
        static UsbDevice? Best(List<UsbDevice> l) =>
            l.FirstOrDefault(d => d.Port != null) ?? l.FirstOrDefault(d => d.Maker != null) ??
            l.FirstOrDefault(d => !d.Name.Contains("Composite", StringComparison.OrdinalIgnoreCase) &&
                                  !d.Name.Contains("Hub", StringComparison.OrdinalIgnoreCase)) ?? l.FirstOrDefault();

        added = added.Where(d => !Storage(d)).ToList();
        removed = removed.Where(d => !Storage(d)).ToList();
        if (!volumeJustNow && Best(added) is { } a)
            Toast("Dispositivo USB conectado", a.Name + (a.Maker != null && !a.Name.Contains(a.Maker) ? $" · {a.Maker}" : ""), "");
        else if (!volumeJustNow && Best(removed) is { } r)
            Toast("Dispositivo USB desconectado", r.Name, "");
    }

    // ---------------- Placa de vídeo ----------------

    private void ShowGpu(GpuInfo g)
    {
        _gpu = g;
        GpuName.Text = g.Name;
        GpuSubtitle.Text = g.Subtitle;
        GpuVendor.Text = g.Vendor;
        GpuSections.ItemsSource = g.Sections;
        ShowGpuExtras(g);
    }

    /// <summary>Estado lido pelo driver NVIDIA (P-state, limitador, PCIe em uso). Sem leitura, o cartão some.</summary>
    private void ShowGpuExtras(GpuInfo g)
    {
        var extras = g.LiveExtras();
        GpuExtras.ItemsSource = extras;
        GpuExtrasCard.Visibility = extras.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateGpuLive()
    {
        // Barra lateral: GPU principal (dedicada = primeira da lista).
        if (_gpus.Count > 0)
        {
            var load = _monitor.Rows.FirstOrDefault(r => r.Hardware == _gpus[0].Name && r.Type == SensorType.Load
                                                         && r.Name == "GPU Core");
            SideGpuTemp.Text = MainGpuTemp() is float t ? $"{t:0.#} °C" : "—";
            SideGpuLoad.Text = load?.RawValue is float l ? $"{l:0} %" : "—";
        }
        if (_gpu != null && PageMyPc.IsVisible) ShowGpuExtras(_gpu);
    }

    // ---------------- Nome da CPU ----------------

    /// <summary>Lê o nome da CPU (WMI), usado na visão geral.</summary>
    private void InitCpuName()
    {
        try
        {
            using var s = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            foreach (System.Management.ManagementObject mo in s.Get()) { _cpuName = mo["Name"]?.ToString()?.Trim() ?? ""; break; }
        }
        catch { }
    }

    // ---------------- OTIMIZAR ----------------

    /// <summary>Carrega a página OTIMIZAR quando ela é aberta (os ajustes do Windows só na primeira vez).</summary>
    private void InitOptimize()
    {
        RefreshWorkflow();
        if (!_optInit)
        {
            _optInit = true;
            foreach (var t in _tweaks)
                try { t.Refresh(); } catch (Exception ex) { t.Status = $"Não foi possível ler: {ex.Message}"; }
            var tweaksById = _tweaks.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
            OptTweaks.ItemsSource = OptimizationPageState.GameModeTweakOrder
                .Where(tweaksById.ContainsKey)
                .Select(id => tweaksById[id])
                .ToList();
        }
        RefreshApps();
        UpdateRamStatus();
    }

    private void UpdateRamStatus()
    {
        var (total, avail) = Optimizer.MemoryStatus();
        if (total == 0) return;
        double used = total - avail;
        OptRamText.Text = $"{used / 1073741824.0:0.0} de {total / 1073741824.0:0.0} GB · {used / total:P0}";
        OptRamBar.ScaleX = used / total;
    }

    private void RefreshApps()
    {
        _apps = Optimizer.ListApps();
        OptApps.ItemsSource = _apps;
    }

    private void BtnRefreshApps_Click(object sender, RoutedEventArgs e) => RefreshApps();

    private async void BtnOptimize_Click(object sender, RoutedEventArgs e)
    {
        if (IsOptimizationTestMode)
        {
            var selected = _apps.Where(a => a.Selected).Select(a => a.Title).ToList();
            OptResult.Text = selected.Count == 0
                ? "SIMULAÇÃO: memória seria limpa; nenhum programa foi selecionado para fechar. Nenhuma ação real foi executada."
                : $"SIMULAÇÃO: memória seria limpa e estes programas receberiam o pedido para fechar: {string.Join(", ", selected)}. Nenhuma ação real foi executada.";
            return;
        }

        var toClose = _apps.Where(a => a.Selected).ToList();
        string list = toClose.Count == 0 ? "nenhum programa marcado"
                                         : string.Join("\n", toClose.Select(a => $"  • {a.Title}"));
        var r = MessageBox.Show("O Modo de Jogo vai preparar o PC agora:\n\n" +
                                "1. Limpar a memória em espera e enxugar a RAM dos programas.\n" +
                                $"2. Fechar os programas marcados:\n{list}\n\n" +
                                "Salve o que estiver aberto nesses programas antes. Continuar?",
                                "Preparar para jogar", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;

        // O Modo de Jogo roda uma vez por inicialização: o uso é gravado antes de agir,
        // e nada é executado se a gravação falhar.
        var previousWorkflow = _settings.OptimizationWorkflow;
        try
        {
            var lifecycle = previousWorkflow ?? new OptimizationLifecycle();
            var boot = ReadWorkflowBoot();
            if (string.IsNullOrWhiteSpace(boot))
                throw new InvalidOperationException("Não foi possível confirmar a inicialização atual do Windows.");
            _settings.OptimizationWorkflow = lifecycle.UseGameMode(boot, DateTimeOffset.UtcNow);
            _settings.Save();
        }
        catch (Exception ex)
        {
            // Nada foi executado: o uso não pode ficar marcado em memória nem ser salvo depois.
            _settings.OptimizationWorkflow = previousWorkflow;
            OptResult.Text = "Modo de Jogo não iniciado: " + ex.Message;
            RefreshWorkflow();
            return;
        }

        BtnOptimize.IsEnabled = false;
        BtnOptimize.Content = "OTIMIZANDO…";
        OptResult.Text = "";
        var closeResult = await Task.Run(() => Optimizer.CloseApps(toClose));
        var mem = await Task.Run(Optimizer.CleanMemory); // depois de fechar, para contar a memória liberada por eles também
        BtnOptimize.Content = "PREPARAR PARA JOGAR";
        RefreshWorkflow(); // mantém o botão bloqueado até o próximo reinício

        var parts = new List<string> { $"Memória liberada: {mem.FreedBytes / 1048576.0:N0} MB" };
        parts.Add(mem.StandbyPurged ? "memória em espera limpa" : $"memória em espera não limpa ({mem.StandbyError})");
        if (closeResult.Closed.Count > 0) parts.Add($"fechados: {string.Join(", ", closeResult.Closed)}");
        if (closeResult.NotClosed.Count > 0)
            parts.Add($"não fecharam (podem ter algo não salvo ou pedir confirmação): {string.Join(", ", closeResult.NotClosed)}");
        OptResult.Text = string.Join(" · ", parts) + ".";
        RefreshApps();
        UpdateRamStatus();
    }

    private void Tweak_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: Tweak t } box) return;
        bool turnOn = box.IsChecked == true;
        if (IsOptimizationTestMode)
        {
            t.IsOn = turnOn;
            t.Status = turnOn
                ? "Simulação: seria ativado; nenhuma alteração foi aplicada."
                : "Simulação: seria desativado; nenhuma alteração foi aplicada.";
            box.IsChecked = turnOn;
            return;
        }

        try
        {
            t.Write(turnOn, _settings);
            _settings.Save();
            t.Refresh();
            t.Status = t.IsOn == turnOn
                ? (turnOn ? "Aplicado." : "Desligado.") + (t.NeedsRestart ? " Reinicie o PC para valer." : "")
                : "O Windows não aceitou a mudança (pode exigir administrador).";
        }
        catch (Exception ex)
        {
            t.Refresh();
            t.Status = $"Falhou: {ex.Message}";
        }
        box.IsChecked = t.IsOn; // o binding é só leitura: volta ao estado real
    }

    private bool RequireAdmin()
    {
        if (SensorMonitor.IsElevated) return true;
        MessageBox.Show("Esta ação precisa do BLACK HOLE aberto como administrador.", "BLACK HOLE",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void BtnRestoreTweaks_Click(object sender, RoutedEventArgs e)
    {
        if (IsOptimizationTestMode)
        {
            foreach (var tweak in _tweaks)
            {
                try { tweak.Refresh(); tweak.Status = "Simulação restaurada; estado real não foi alterado."; }
                catch (Exception ex) { tweak.Status = "Não foi possível reler: " + ex.Message; }
            }
            OptResult.Text = "A prévia foi restaurada. Nenhum valor real precisou ser desfeito.";
            return;
        }

        if (_settings.TweakBackup.Count == 0)
        {
            MessageBox.Show("Nenhum ajuste foi alterado pelo BLACK HOLE ainda.", "OTIMIZAR",
                            MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var r = MessageBox.Show("Voltar todos os ajustes do Windows para como estavam antes do BLACK HOLE alterá-los?",
                                "OTIMIZAR", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        bool restart = _tweaks.Any(t => t.NeedsRestart && _settings.TweakBackup.ContainsKey(t.Id));
        try { WindowsTweaks.RestoreAll(_tweaks, _settings); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Restauração incompleta. Os backups foram preservados para tentar novamente.\n\n" + ex.Message, "Restaurar originais");
            foreach (var t in _tweaks) t.Refresh();
            return;
        }
        RefreshWorkflow();
        foreach (var t in _tweaks) { t.Refresh(); t.Status = "Restaurado."; }
        if (restart) MessageBox.Show("Alguns ajustes só voltam ao original depois de reiniciar o PC.", "OTIMIZAR");
    }

    // ---------------- Mensagens da janela (dispositivos conectados) ----------------

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        System.Windows.Interop.HwndSource.FromHwnd(hwnd)?.AddHook(WindowMessageHook);
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0219) // WM_DEVICECHANGE
            OnDeviceChange(wParam.ToInt32(), lParam);
        return IntPtr.Zero;
    }

    // ---------------- Leituras compartilhadas ----------------

    private static string? CheckedTag(Panel panel)
        => panel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string;

    /// <summary>Temperatura do núcleo da GPU principal (dedicada).</summary>
    private float? MainGpuTemp()
    {
        if (_gpus.Count == 0) return null;
        var temps = _monitor.Rows.Where(r => r.Hardware == _gpus[0].Name && r.Type == SensorType.Temperature).ToList();
        return (temps.FirstOrDefault(r => r.Name == "GPU Core") ?? temps.FirstOrDefault())?.RawValue;
    }

    /// <summary>Consumo da GPU principal: NVML quando disponível, senão LibreHardwareMonitor.</summary>
    private float? MainGpuPower()
    {
        if (_gpus.Count == 0) return null;
        var g = _gpus[0];
        if (g.NvmlHandle != IntPtr.Zero && Nvml.PowerUsageMw(g.NvmlHandle) is uint mw) return mw / 1000f;
        return _monitor.Rows.FirstOrDefault(r => r.Hardware == g.Name && r.Type == SensorType.Power)?.RawValue;
    }

    /// <summary>Barra lateral: temperatura e carga da CPU.</summary>
    private void UpdateSideCpu()
    {
        float? temp = _monitor.CpuTemperature;
        float? load = _monitor.CpuLoad;
        SideTemp.Text = temp == null ? "—" : $"{temp:0.#} °C";
        SideLoad.Text = load == null ? "—" : $"{load:0} %";
    }
}
