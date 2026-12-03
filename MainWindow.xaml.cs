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
    private bool _closeRefusedOpen;
    // Bandeja (área de notificação): o app roda em segundo plano. Fechar recolhe; só "Sair" encerra de verdade.
    private TrayIcon? _tray;
    private IDisposable? _exitListen;
    private bool _exiting;
    private bool _trayHinted;
    /// <summary>Tempo máximo de uma leitura de WMI ou de sensores feita fora da tela.</summary>
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(8);

    // Placa de vídeo
    private List<GpuInfo> _gpus = new();
    private GpuInfo? _gpu;

    // Configurações e nome da CPU
    private readonly AppSettings _settings = AppSettings.Load();
    private GamePreferenceRestoreService _gamePreferenceRestore = null!;
    private string _cpuName = "";

    // OTIMIZAR
    private readonly List<Tweak> _tweaks = WindowsTweaks.All(); // definições usadas por "Desfazer otimização"

    private Brush Fg => (Brush)FindResource("Fg");

    public MainWindow()
    {
        InitializeComponent();
        // Abre proporcional ao monitor e escala o conteúdo para caber em qualquer tamanho (MainWindow.Scale).
        InitUiScale();
        _gamePreferenceRestore = new GamePreferenceRestoreService(
            GameLauncher.CreatePreferenceStore(), _settings.GamePreferenceBackups, _settings.Save);
        var pendingGamePreferenceFailures = App.StartInOptimizationTestMode
            ? Array.Empty<string>()
            : _gamePreferenceRestore.RestoreAll();
        if (pendingGamePreferenceFailures.Count > 0)
            GlassDialog.Tell(this, "Restauração pendente",
                "Algumas preferências de jogos não voltaram e continuam salvas para nova tentativa:\n" +
                string.Join("\n", pendingGamePreferenceFailures));
        // Sensores: abertos uma vez (LoadHardwareAsync) e lidos só quando alguém pede — ao abrir Meu PC,
        // em ATUALIZAR e no relatório. Não há mais leitura a cada segundo.
        _monitor = new SensorMonitor();
        // Só o "estado da placa" (driver NVIDIA) continua ao vivo: o relógio roda apenas com Meu PC na tela
        // e a janela não minimizada (SyncLiveTimer).
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => { if (_gpu != null) ShowGpuExtras(_gpu); };
        PageMyPc.IsVisibleChanged += (_, _) => SyncLiveTimer();

        ReconcileCycleWithJournal();
        RefreshOptimizationPageState();
        ShowPage("PageDash");
        SystemSub.Text = "Lendo…";

        SnapshotUsb();
        RefreshDrives();
        TitlePage.Text = "Visão geral";
        SideVersion.Text = "v" + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "");
        RefreshAccount();
        StartLicenseWatch();
        InitThemeToggle();
        UpdateDashboard();

        if (App.StartInOptimizationTestMode)
        {
            _optimizationTestSession = _optimizationTestSession.Enable();
            RefreshTestModeIsolation();
            RefreshWorkflow();
        }

        // A janela aparece já; as coletas pesadas (WMI, sensores, GPU) rodam em paralelo fora da thread da janela.
        Loaded += async (_, _) =>
        {
            try
            {
                ShowPreviewDialogs();
                // settings.json danificado foi guardado à parte e recuperado (ou recomeçado): avisa uma vez.
                if (_settings.RecoveryNote is { } recovered && !App.StartInOptimizationTestMode) Toast("Configurações", recovered, "");
                PaintDashFromCache();
                FinishUpdateCleanup();
                await LoadHardwareAsync();
            }
            catch (Exception ex) { App.ReportUnexpected(ex, "Abertura da janela"); }
        };

        StateChanged += (_, _) =>
        {
            // Maximizada, a janela ocupa exatamente a área de trabalho (FitMaximizedToWorkArea): sem vazar
            // para fora da tela e sem ficar embaixo da barra de tarefas. A borda de luz some, como em apps nativos.
            bool max = WindowState == WindowState.Maximized;
            Root.BorderThickness = max ? new Thickness(0) : new Thickness(1);
            SyncLiveTimer();
            BtnMax.Content = max ? "" : "";
        };
        // Fechar (X, Alt+F4) não encerra: recolhe para a bandeja e o app segue rodando em segundo plano.
        // Só "Sair" no menu da bandeja (RequestExit) encerra — e aí, com uma etapa rodando, ainda é segurado.
        Closing += (_, e) =>
        {
            // Saída de verdade pedida pela bandeja: deixa fechar (passa pelo Closed → limpeza).
            if (_exiting) return;
            // App normal: o X recolhe para a área de notificação.
            if (_tray != null)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            // Sem bandeja (modo de teste/preview): regra antiga — só fecha parado.
            if (!CloseGuard.ShouldBlock(StepRunning)) return;
            e.Cancel = true;
            if (_closeRefusedOpen) return;
            _closeRefusedOpen = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { GlassDialog.Tell(this, "Aguarde terminar", "Uma etapa está em andamento. Feche depois que ela terminar."); }
                finally { _closeRefusedOpen = false; }
            }));
        };
        Closed += (_, _) =>
        {
            _exitListen?.Dispose();
            _timer.Stop();
            _toast?.Close();
            if (!App.StartInOptimizationTestMode)
            {
                var restoreFailures = _gamePreferenceRestore.RestoreAll();
                if (restoreFailures.Count > 0) System.Diagnostics.Debug.WriteLine("Game preference restore pending: " + string.Join("; ", restoreFailures));
            }
            _monitor.Dispose();
            _tray?.Dispose();
        };

        // Ícone na área de notificação em todas as versões, inclusive no modo teste (pedido do dono, 3 Dez 2026: o teste
        // tem que se portar igual ao app de verdade — o X recolhe para a bandeja, "Sair" no menu encerra).
        // Se falhar (área de notificação indisponível), _tray fica nulo e o X volta a fechar como antes.
        try { _tray = new TrayIcon(onOpen: RestoreFromTray, onExit: RequestExit); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Bandeja indisponível: " + ex); }

        // Instalador ou atualização pedindo para sair (o app na bandeja não tem janela para receber o WM_CLOSE).
        // Etapa rodando: não sai; o instalador pede de novo por até 2 minutos.
        _exitListen = AppExitSignal.Listen(() => Dispatcher.BeginInvoke(() =>
        {
            if (_exiting || CloseGuard.ShouldBlock(StepRunning)) return;
            _exiting = true;
            Close();
        }));

        // Se a otimização já ligou o timer fino, segura de novo a cada abertura (sobrevive ao reinício).
        if (!App.StartInOptimizationTestMode && _settings.HighTimerResolution)
            TimerTuning.Apply(true);

        // Manutenção Programada: relógio de 1 minuto (roda mesmo com a janela só na bandeja).
        StartMaintenanceScheduler();

        // Modo leve: minimizado ou na bandeja, o Hermes para as animações e entra no modo de eficiência do Windows.
        InitBackgroundMode();
    }

    /// <summary>Coletas lentas da abertura, em paralelo e fora da thread da janela; cada parte preenche a tela quando fica pronta.</summary>
    private async Task LoadHardwareAsync()
    {
        async Task LoadInfo()
        {
            try
            {
                var info = await Task.Run(SystemInfoCollector.Collect);
                ShowSystemInfo(info);
                SystemSub.Text = $"{Environment.MachineName} · {info.Count} categorias";
            }
            catch (Exception ex) { SystemSub.Text = $"Não foi possível ler as informações do sistema: {ex.Message}"; }
        }

        async Task LoadSensors()
        {
            try
            {
                await _monitor.OpenAsync();
                // Primeira leitura, fora da tela e com tempo limite; as próximas só a pedido (Meu PC, ATUALIZAR, relatório).
                await RefreshSensorsAsync();
            }
            catch (Exception ex)
            {
                // Sem sensores, discos e energia ficam sem temperatura e consumo.
                System.Diagnostics.Debug.WriteLine("Sensores indisponíveis: " + ex.Message);
                return;
            }
            if (PageMyPc.IsVisible) RefreshMyPc();
        }

        async Task LoadGpu()
        {
            try { _gpus = await Task.Run(GpuInfoCollector.Collect); }
            catch { _gpus = new(); }
            // GPUs mudaram em relação ao guardado (troca de placa, driver novo): regrava o cache.
            if (_gpus.Count > 0 && _facts is not null &&
                !(_pcCache?.Gpus ?? new()).Select(g => g.Name).SequenceEqual(_gpus.Select(g => g.Name)))
                SavePcCache();
            for (int i = 0; i < _gpus.Count && _gpus.Count > 1; i++)
            {
                var g = _gpus[i];
                var chip = new RadioButton { Content = g.Name, GroupName = "Gpu", Style = (Style)FindResource("Chip"), IsChecked = i == 0 };
                chip.Checked += (_, _) => ShowGpu(g);
                GpuChips.Children.Add(chip);
            }
            if (_gpus.Count > 0) ShowGpu(_gpus[0]);
            SyncLiveTimer();

            // Dependem do nome da GPU/CPU
            await InitCpuNameAsync();
            UpdateDashboard();
        }

        await Task.WhenAll(LoadInfo(), LoadSensors(), LoadGpu());
    }

    // ---------------- Janela / navegação ----------------

    /// <summary>O relógio do "estado da placa" só roda com Meu PC na tela e a janela aberta.</summary>
    private void SyncLiveTimer()
    {
        bool live = PageMyPc.IsVisible && WindowState != WindowState.Minimized && _gpu != null;
        if (live && !_timer.IsEnabled) _timer.Start();
        else if (!live && _timer.IsEnabled) _timer.Stop();
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Recolhe a janela para a bandeja (área de notificação) — o app continua rodando em segundo plano.</summary>
    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
        if (TrayBehavior.ShouldShowFirstHideHint(_trayHinted))
        {
            _trayHinted = true;
            try { _tray?.ShowHint(); } catch (Exception) { /* sem balão: tudo bem, o ícone já está lá */ }
        }
    }

    /// <summary>Clique no ícone da bandeja ou "Abrir": traz a janela de volta à frente.</summary>
    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false; // garante que venha para a frente
    }

    /// <summary>"Sair" no menu da bandeja: encerra de verdade — mas segura se uma etapa estiver rodando.</summary>
    private void RequestExit()
    {
        if (CloseGuard.ShouldBlock(StepRunning))
        {
            RestoreFromTray();
            GlassDialog.Tell(this, "Aguarde terminar", "Uma etapa está em andamento. Saia depois que ela terminar.");
            return;
        }
        _exiting = true;
        Close();
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageMyPc == null) return; // disparado durante InitializeComponent
        var item = (FrameworkElement)sender;
        string page = (string)item.Tag;
        // Otimizações e Modo Gamer são a mesma página (o núcleo animado é um só); muda a visão.
        if (page is "PageOptimize" or "PageGame")
        {
            bool game = page == "PageGame";
            bool switching = game != _gameView && PageOptimize.Visibility == Visibility.Visible;
            _gameView = game;
            ApplyOptimizeView();
            page = "PageOptimize";
            if (switching && IsLoaded) Entrance.Play(PageOptimize);
        }
        ShowPage(page);

        // O nome do item do menu aparece na barra de título, ao lado da marca.
        TitlePage.Text = ReferenceEquals(item, NavAccount) ? "Conta"
            : item is ContentControl { Content: Panel panel } ? panel.Children.OfType<TextBlock>().LastOrDefault()?.Text ?? "" : "";

        // Algumas páginas carregam dados só quando abertas.
        switch (page)
        {
            case "PageDash": UpdateDashboard(); break;
            case "PageDiag": EnsureDiagnostics(); break;
            case "PageAntiCheat": EnsureAntiCheat(); break;
            case "PageMaintenance": PaintMaintenance(); break;
            case "PageBench": EnsureBench(); break;
            case "PageMyPc": RefreshMyPc(); break;
            case "PageStartup": ScanStartup(); break;
            case "PageOptimize": InitOptimize(); break;
            case "PageAccount":
            case "PageRestore": RefreshAccount(); break;
        }
    }

    private FrameworkElement[] ContentPages => new FrameworkElement[]
    {
        PageDash, PageDefender, PageMyPc, PageAccount, PageRestore,
        PageOptimize,
        PageDiag,
        PageAntiCheat,
        PageBench,
        PageStartup,
        PageMaintenance
    };

    private void ShowPage(string name)
    {
        foreach (var p in ContentPages)
        {
            bool show = p.Name == name;
            bool appearing = show && p.Visibility != Visibility.Visible;
            p.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            // Troca de página: entra com um fade curto subindo 8 px (só no evento; nada fica rodando).
            if (appearing && IsLoaded) Entrance.Play(p);
        }
    }

    // ---------------- Meu PC (Sistema, Placa de vídeo, Discos, Energia e Rede em uma página) ----------------

    /// <summary>
    /// Releitura das seções quando a página Meu PC é aberta. Sistema e Placa de vídeo já chegam prontos da
    /// abertura do app (LoadHardwareAsync); Discos e Energia são lidos aqui, em segundo plano; Rede só roda no botão TESTAR.
    /// Nenhum temporizador é criado: o estado da placa usa o temporizador geral e só enquanto a página está visível.
    /// </summary>
    private async void RefreshMyPc()
    {
        // Uma leitura dos sensores por abertura da página (temperatura dos discos, consumo, relatório), fora da tela.
        try { await RefreshSensorsAsync(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Sensores não lidos: " + ex.Message); }
        try
        {
            RefreshDiskHealth();
            RefreshEnergy();
        }
        catch (Exception ex) { App.ReportUnexpected(ex, "Meu PC"); }
    }

    private Task _sensorRefresh = Task.CompletedTask;

    /// <summary>Lê os sensores fora da tela, uma leitura por vez e com tempo limite (sem resposta, fica a anterior).</summary>
    private async Task RefreshSensorsAsync()
    {
        if (!_monitor.IsOpen) return;
        if (_sensorRefresh.IsCompleted) _sensorRefresh = Task.Run(_monitor.Refresh);
        try { await _sensorRefresh.WaitAsync(ReadTimeout); }
        catch (TimeoutException) { }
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

    // ---------------- Sistema ----------------

    /// <summary>Categorias lidas na abertura (seção Sistema e relatório exportado).</summary>
    private List<InfoNode> _systemInfo = new();

    private InfoNode? StorageNode => _systemInfo.FirstOrDefault(c => c.Header == "Armazenamento");

    /// <summary>Um cartão por categoria; Armazenamento vai no cartão próprio, com as unidades e os discos físicos.</summary>
    private void ShowSystemInfo(List<InfoNode> info)
    {
        _systemInfo = info;
        var storage = StorageNode;
        SystemCards.ItemsSource = info.Where(n => n != storage).ToList();
        if (storage == null) return;
        StorageTitle.Text = storage.HeaderUpper;
        StorageDetails.ItemsSource = storage.Children;
        StorageCard.Visibility = Visibility.Visible;
        RefreshDrives();
    }

    // ---------------- Unidades e dispositivos conectados ----------------

    private List<DriveCard> _drives = new();
    private Dictionary<string, UsbDevice> _usbPresent = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastVolumeEvent = DateTime.MinValue;
    private DispatcherTimer? _usbDebounce;
    private ToastWindow? _toast;

    private async void RefreshDrives()
    {
        List<DriveCard> drives;
        try { drives = await Task.Run(DriveMap.Read); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Unidades não lidas: " + ex.Message); return; }
        _drives = drives;
        DriveCards.ItemsSource = _drives;
        long total = _drives.Sum(d => d.Total), free = _drives.Sum(d => d.Free);
        DrivesSummary.Text = $"{_drives.Count} unidades · {DriveCard.Fmt(free)} livres de {DriveCard.Fmt(total)}";
        RefreshDashDisk();
    }

    private void Toast(string title, string text, string icon)
    {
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
        if (StorageNode is { } storage)
        {
            await Task.Run(() => SystemInfoCollector.RefreshDisks(storage));
            StorageDetails.ItemsSource = null;
            StorageDetails.ItemsSource = storage.Children;
        }
        RefreshDrives();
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

    // ---------------- Nome da CPU ----------------

    /// <summary>Lê o nome da CPU (WMI, fora da tela e com tempo limite), usado na visão geral.</summary>
    private async Task InitCpuNameAsync()
    {
        static string Read()
        {
            using var s = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            using var results = s.Get();
            foreach (System.Management.ManagementObject mo in results)
                using (mo) return mo["Name"]?.ToString()?.Trim() ?? "";
            return "";
        }
        try { _cpuName = await Task.Run(Read).WaitAsync(ReadTimeout); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Nome da CPU não lido: " + ex.Message); }
    }

    // ---------------- OTIMIZAR ----------------

    /// <summary>Página Otimizar aberta: só redesenha os três botões (nada de listas para ler).</summary>
    private void InitOptimize()
    {
        ReconcileCycleWithJournal();
        RefreshWorkflow();
    }

    /// <summary>
    /// Ajuste individual. A lista de interruptores saiu da página Otimizar (META, 22 Nov 2026), então nada chama
    /// este método hoje; ele fica intacto para não mexer no caminho que aplica e grava.
    /// </summary>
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
        if (!GlassDialog.Ask(this, "Precisa de administrador",
                "Esta ação altera o Windows. O Hermes Optimizer vai reabrir como administrador (o Windows pede a confirmação); " +
                "depois é só clicar de novo.", "REABRIR COMO ADM", "AGORA NÃO"))
            return false;
        if (!Elevation.TryRelaunchElevated())
        {
            GlassDialog.Tell(this, "Continua sem administrador", "O Windows não liberou a elevação. Nada foi alterado.");
            return false;
        }
        // A cópia elevada assume (outra trava de instância); esta sai de verdade, sem ir para a bandeja.
        _exiting = true;
        Close();
        Application.Current.Shutdown();
        return false;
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
        else if (msg == 0x0024) // WM_GETMINMAXINFO
            FitMaximizedToWorkArea(hwnd, lParam);
        return IntPtr.Zero;
    }

    // ---------------- Janela maximizada (só desenho) ----------------

    /// <summary>
    /// Sem borda nativa, a janela maximizada ocupava o monitor inteiro e a barra de tarefas cobria os três botões.
    /// Aqui o tamanho maximizado vira a área de trabalho do monitor onde a janela está. O WPF continua cuidando
    /// do tamanho mínimo (o gancho não marca a mensagem como tratada).
    /// </summary>
    private static void FitMaximizedToWorkArea(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;
        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        mmi.MaxPosition = new NativePoint { X = info.Work.Left - info.Monitor.Left, Y = info.Work.Top - info.Monitor.Top };
        mmi.MaxSize = new NativePoint { X = info.Work.Right - info.Work.Left, Y = info.Work.Bottom - info.Work.Top };
        Marshal.StructureToPtr(mmi, lParam, false);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

}
