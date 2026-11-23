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
    private readonly List<Tweak> _tweaks = WindowsTweaks.All(); // definições usadas por "Desfazer otimização"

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
        // Sensores: abertos uma vez (LoadHardwareAsync) e lidos só quando alguém pede — ao abrir Meu PC,
        // em ATUALIZAR e no relatório. Não há mais leitura a cada segundo.
        _monitor = new SensorMonitor();
        // Só o "estado da placa" (driver NVIDIA) continua ao vivo: o relógio roda apenas com Meu PC na tela
        // e a janela não minimizada (SyncLiveTimer).
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => { if (_gpu != null) ShowGpuExtras(_gpu); };
        PageMyPc.IsVisibleChanged += (_, _) => SyncLiveTimer();

        RefreshOptimizationPageState();
        ShowPage("PageDash");
        SystemSub.Text = "Lendo…";

        SnapshotUsb();
        RefreshDrives();
        TitlePage.Text = "Visão geral";
        SideVersion.Text = "v" + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "");
        RefreshAccount();
        UpdateDashboard();

        if (App.StartInOptimizationTestMode)
        {
            _optimizationTestSession = _optimizationTestSession.Enable();
            RefreshTestModeIsolation();
            RefreshWorkflow();
            NavOptimizeMain.IsChecked = true;
        }

        // A janela aparece já; as coletas pesadas (WMI, sensores, GPU) rodam em paralelo fora da thread da janela.
        Loaded += async (_, _) =>
        {
            ShowPreviewDialogs();
            await LoadHardwareAsync();
        };

        StateChanged += (_, _) =>
        {
            // Sem borda nativa, a janela maximizada vaza ~7 px para fora da tela.
            bool max = WindowState == WindowState.Maximized;
            Root.Margin = max ? new Thickness(7) : new Thickness(0);
            SyncLiveTimer();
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
                ShowSystemInfo(info);
                SystemSub.Text = $"{Environment.MachineName} · {info.Count} categorias";
            }
            catch (Exception ex) { SystemSub.Text = $"Não foi possível ler as informações do sistema: {ex.Message}"; }
        }

        async Task LoadSensors()
        {
            try { await _monitor.OpenAsync(); }
            catch (Exception ex)
            {
                // Sem sensores, discos e energia ficam sem temperatura e consumo.
                System.Diagnostics.Debug.WriteLine("Sensores indisponíveis: " + ex.Message);
                return;
            }
            _monitor.Refresh(); // primeira leitura; as próximas só a pedido (Meu PC, ATUALIZAR, relatório)
            if (PageMyPc.IsVisible) RefreshMyPc();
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
            SyncLiveTimer();

            // Dependem do nome da GPU/CPU
            InitCpuName();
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

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageMyPc == null) return; // disparado durante InitializeComponent
        var item = (FrameworkElement)sender;
        string page = (string)item.Tag;
        ShowPage(page);

        // O nome do item do menu aparece na barra de título, ao lado da marca.
        TitlePage.Text = ReferenceEquals(item, NavAccount) ? "Conta"
            : item is ContentControl { Content: Panel panel } ? panel.Children.OfType<TextBlock>().LastOrDefault()?.Text ?? "" : "";

        // Algumas páginas carregam dados só quando abertas.
        switch (page)
        {
            case "PageDash": UpdateDashboard(); break;
            case "PageMyPc": RefreshMyPc(); break;
            case "PageStartup": ScanStartup(); break;
            case "PageOptimize": InitOptimize(); break;
            case "PageAccount": RefreshAccount(); break;
        }
    }

    private FrameworkElement[] ContentPages => new FrameworkElement[]
    {
        PageDash, PageAntiCheat, PageDefender, PageMyPc, PageAccount,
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
        // Uma leitura dos sensores por abertura da página (temperatura dos discos, consumo, relatório).
        if (_monitor.IsOpen) _monitor.Refresh();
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
        _drives = await Task.Run(DriveMap.Read);
        DriveCards.ItemsSource = _drives;
        long total = _drives.Sum(d => d.Total), free = _drives.Sum(d => d.Free);
        DrivesSummary.Text = $"{_drives.Count} unidades · {DriveCard.Fmt(free)} livres de {DriveCard.Fmt(total)}";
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

    /// <summary>Página Otimizar aberta: só redesenha os três botões (nada de listas para ler).</summary>
    private void InitOptimize() => RefreshWorkflow();

    /// <summary>
    /// Programas que o Modo de Jogo fecha. Sem lista na tela: vale a sugestão do próprio motor
    /// (<see cref="BackgroundApp.Selected"/> nasce marcado só nos programas sugeridos).
    /// </summary>
    private void RefreshApps() => _apps = Optimizer.ListApps();

    private async void BtnOptimize_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            // Simulação: só a animação de carregamento; nada é fechado nem limpo.
            _gameModeRunning = true;
            BeginStage(StageAction.GameMode);
            try
            {
                foreach (var step in new[] { "Fechando programas", "Liberando memória", "Pronto para jogar" })
                {
                    ReportStageText(step);
                    await Task.Delay(700);
                }
                _optimizationTestSession = _optimizationTestSession.UseGameMode();
            }
            catch (InvalidOperationException ex) { SetWorkflowStatus(ex.Message); }
            finally
            {
                await EndStageAsync(true);
                _gameModeRunning = false;
                RefreshWorkflow();
            }
            return;
        }

        RefreshApps();
        var toClose = _apps.Where(a => a.Selected).ToList();
        string list = toClose.Count == 0 ? "Nenhum programa para fechar."
                                         : "Fecha: " + string.Join(", ", toClose.Select(a => a.Title)) + ".";
        var r = MessageBox.Show(this, list + "\n\nSalve o que estiver aberto. Continuar?",
                                "Modo de Jogo", MessageBoxButton.YesNo, MessageBoxImage.Question);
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
            SetWorkflowStatus("Modo de Jogo não iniciado: " + ex.Message);
            RefreshWorkflow();
            return;
        }

        _gameModeRunning = true;
        BeginStage(StageAction.GameMode);
        CloseResult closeResult;
        CleanupResult mem;
        try
        {
            ReportStageText("Fechando programas");
            closeResult = await Task.Run(() => Optimizer.CloseApps(toClose));
            ReportStageText("Liberando memória");
            mem = await Task.Run(Optimizer.CleanMemory); // depois de fechar, para contar a memória liberada por eles também
        }
        finally
        {
            await EndStageAsync(true);
            _gameModeRunning = false;
            RefreshWorkflow(); // mantém o botão bloqueado até o próximo reinício
        }

        // Uma linha curta: memória liberada e, se houver, quem não fechou.
        var line = $"{mem.FreedBytes / 1048576.0:N0} MB liberados";
        if (closeResult.Closed.Count > 0) line += $" · {closeResult.Closed.Count} fechados";
        if (closeResult.NotClosed.Count > 0) line += $" · não fecharam: {string.Join(", ", closeResult.NotClosed)}";
        SetWorkflowStatus(line + ".");
        WorkflowStatus.ToolTip = mem.StandbyPurged ? null : "Memória em espera não limpa: " + mem.StandbyError;
        RefreshApps();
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
        MessageBox.Show("Esta ação precisa do BLACK HOLE aberto como administrador.", "BLACK HOLE",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void BtnRestoreTweaks_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            // Simulação: o ciclo simulado volta ao botão 1; nenhum valor real é tocado.
            _optimizationTestSession = _optimizationTestSession.Disable().Enable();
            RefreshWorkflow();
            ShowAccountStatus("Simulação: ciclo voltou à etapa 1.");
            return;
        }

        if (_settings.TweakBackup.Count == 0)
        {
            ShowAccountStatus("Nada para desfazer.");
            return;
        }
        var r = MessageBox.Show(this, "Voltar os ajustes do Windows ao original?",
                                "Desfazer otimização", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        bool restart = _tweaks.Any(t => t.NeedsRestart && _settings.TweakBackup.ContainsKey(t.Id));
        try { WindowsTweaks.RestoreAll(_tweaks, _settings); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Restauração incompleta. Os backups foram preservados para tentar novamente.\n\n" + ex.Message, "Desfazer otimização");
            foreach (var t in _tweaks) t.Refresh();
            return;
        }
        RefreshWorkflow();
        foreach (var t in _tweaks) { t.Refresh(); t.Status = "Restaurado."; }
        ShowAccountStatus(restart ? "Desfeito. Reinicie o PC para concluir." : "Desfeito.");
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

}
