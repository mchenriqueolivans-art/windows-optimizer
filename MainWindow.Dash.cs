using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// Dashboard do Hermes: saúde geral (a nota de AGORA, sem projeção), CPU e RAM ao vivo, disco C:, sistema, hardware,
/// recomendações vindas do diagnóstico real e a barra de status. Tudo é lido deste PC; o que não deu para ler aparece
/// como "Indisponível". O relógio de CPU/RAM só roda com o Dashboard na tela e a janela aberta.
/// </summary>
public partial class MainWindow
{
    private DashboardFacts? _facts;
    private bool _factsStarted;
    private readonly CpuLoadSampler _cpuSampler = new();
    private DispatcherTimer? _dashTimer;
    private int? _startupEnabled;
    private WindowsUpdateState _updateState = WindowsUpdateState.Unknown;
    /// <summary>Leituras guardadas (PcInfoCache) deste mesmo PC; nulo quando não há ou o PC mudou.</summary>
    private PcInfoCache? _pcCache;
    private readonly string _pcKey = PcInfoCache.ReadCurrentKey();

    /// <summary>GPUs para o Dashboard: as lidas agora, ou as guardadas enquanto a leitura não termina.</summary>
    private IReadOnlyList<CachedGpu> DashGpus =>
        _gpus.Count > 0 ? _gpus.Select(g => new CachedGpu(g.Name, g.Vendor, g.VramBytes)).ToList()
                        : (IReadOnlyList<CachedGpu>?)_pcCache?.Gpus ?? Array.Empty<CachedGpu>();

    /// <summary>Na abertura: com cache deste PC, o Dashboard já sai preenchido, sem esperar o WMI e a leitura das GPUs.</summary>
    private void PaintDashFromCache()
    {
        var cache = PcInfoCache.Load();
        if (cache is null || !cache.Matches(_pcKey)) return;
        _pcCache = cache;
        _facts ??= cache.Facts;
        UpdateDashboard();
    }

    /// <summary>Regrava o cache com o que já foi lido de verdade (fatos e GPUs).</summary>
    private void SavePcCache()
    {
        if (_facts is null) return;
        _pcCache = new PcInfoCache { SavedAt = DateTimeOffset.UtcNow, Key = _pcKey, Facts = _facts, Gpus = DashGpus.ToList() };
        var snapshot = _pcCache;
        _ = System.Threading.Tasks.Task.Run(() => PcInfoCache.Save(snapshot));
    }


    private Brush Res(string key) => (Brush)FindResource(key);

    /// <summary>Liga o relógio ao vivo e dispara as leituras lentas (uma vez por abertura).</summary>
    private void UpdateDashboard()
    {
        EnsureDashTimer();
        EnsureDashFacts();
        EnsureDiagnostics();
        RefreshDashLive();
        RefreshDashStatic();
        RefreshDashDisk();
        RefreshHealthScore();
    }

    private void EnsureDashTimer()
    {
        if (_dashTimer != null) return;
        _cpuSampler.Sample(); // primeira leitura: só abre o intervalo
        _dashTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _dashTimer.Tick += (_, _) =>
        {
            _dashTimer.Interval = TimeSpan.FromSeconds(2);
            RefreshDashLive();
            TickDashExtras();
        };
        PageDash.IsVisibleChanged += (_, _) => SyncDashTimer();
        StateChanged += (_, _) => SyncDashTimer();
        SyncDashTimer();
    }

    private void SyncDashTimer()
    {
        if (_dashTimer is null) return;
        bool live = PageDash.IsVisible && WindowState != WindowState.Minimized;
        if (live && !_dashTimer.IsEnabled) { _cpuSampler.Sample(); _dashTimer.Start(); }
        else if (!live && _dashTimer.IsEnabled) _dashTimer.Stop();
    }

    private async void EnsureDashFacts()
    {
        if (_factsStarted) return;
        _factsStarted = true;
        // Cache novo (mesmo PC, menos de 7 dias): dispensa a leitura lenta do WMI. Senão lê e regrava.
        if (_pcCache is { } cache && cache.IsFresh(_pcKey, DateTimeOffset.UtcNow))
        {
            _facts = cache.Facts;
        }
        else
        {
            try
            {
                _facts = await System.Threading.Tasks.Task.Run(DashboardFacts.Collect);
                SavePcCache();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Dashboard: leitura falhou: " + ex.Message);
                _facts = _pcCache?.Facts ?? new DashboardFacts();
            }
        }
        try
        {
            var (entries, update) = await System.Threading.Tasks.Task.Run(() =>
            {
                int? enabled = null;
                try { enabled = StartupManager.List().Count(s => s.Enabled && !s.FileMissing); } catch (Exception) { }
                return (enabled, WindowsUpdateStatus.Read());
            });
            _startupEnabled = entries;
            _updateState = update;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Dashboard: status não lido: " + ex.Message); }
        RefreshDashStatic();
        RefreshDashDisk();
    }

    /// <summary>CPU (GetSystemTimes), RAM (GlobalMemoryStatusEx) e tempo ligado — baratos, a cada 2 s.</summary>
    private void RefreshDashLive()
    {
        if (DashCpuValue is null) return;
        double? cpuNow = null, ramNow = null;
        if (_cpuSampler.Sample() is { } cpu)
        {
            cpuNow = cpu;
            DashCpuValue.Text = $"{cpu:0}%";
            DashCpuBar.Value = cpu;
        }

        var (total, available) = Optimizer.MemoryStatus();
        if (total > 0)
        {
            long used = total - available;
            double pct = 100.0 * used / total;
            ramNow = pct;
            DashRamValue.Text = $"{pct:0}%";
            DashRamBar.Value = pct;
            DashRamUsed.Text = $"{Gb(used)} em uso  •  {Gb(available)} livres";
            DashHwRamSub.Text = $"{Gb(used)} usados ({pct:0}%)";
        }

        var up = DashboardFacts.UptimeText(DashboardFacts.Uptime);
        DashSysUptime.Text = up;

        RefreshDashGpuLoad();
        var c = _drives.FirstOrDefault(d => d.Letter.StartsWith("C", StringComparison.OrdinalIgnoreCase));
        RecordDashSample(cpuNow, ramNow, _gpuSeen ? _gpuNow : null, c is { Total: > 0 } ? c.UsedFraction * 100 : null);
    }

    private double _gpuNow;

    private readonly GpuLoadSampler _gpuSampler = new();
    private bool _gpuSampling;
    private bool _gpuSeen;

    /// <summary>Uso da GPU: a leitura do contador vai para segundo plano (pode levar alguns ms com muitos processos).</summary>
    private async void RefreshDashGpuLoad()
    {
        if (DashGpuValue is null || _gpuSampling) return;
        _gpuSampling = true;
        try
        {
            var gpu = await System.Threading.Tasks.Task.Run(_gpuSampler.Sample);
            if (gpu is { } pct)
            {
                _gpuSeen = true;
                _gpuNow = pct;
                DashGpuValue.Text = $"{pct:0}%";
                DashGpuBar.Value = pct;
            }
            else if (!_gpuSeen && _dashTimer is { } t && t.Interval.TotalSeconds >= 2)
            {
                DashGpuValue.Text = "–";
                DashGpuValue.ToolTip = "O Windows não informou o uso da GPU neste PC.";
            }
        }
        finally { _gpuSampling = false; }
    }

    private static string Gb(long bytes) => $"{bytes / 1073741824.0:0.#} GB";

    /// <summary>Tudo o que não muda enquanto o app está aberto (sistema, hardware, status).</summary>
    private void RefreshDashStatic()
    {
        if (DashCpuName is null) return;
        var f = _facts;
        const string na = "Indisponível";
        string Or(string s, string fallback = na) => string.IsNullOrWhiteSpace(s) ? fallback : s;
        string reading = f is null ? "Lendo…" : na;

        // CPU
        var cpuName = !string.IsNullOrWhiteSpace(f?.CpuName) ? f!.CpuName : _cpuName;
        DashCpuName.Text = string.IsNullOrWhiteSpace(cpuName) ? reading : HardwareNames.ShortCpuName(cpuName);
        var cpuMeta = new List<string>();
        if (f is { Cores: > 0 }) cpuMeta.Add($"{f.Cores} núcleos");
        if (f is { Threads: > 0 }) cpuMeta.Add($"{f.Threads} threads");
        if (f is { MaxClockMhz: > 0 }) cpuMeta.Add($"base {f.MaxClockMhz / 1000.0:0.0#} GHz");
        DashCpuMeta.Text = string.Join("  •  ", cpuMeta);
        DashHwCpu.Text = string.IsNullOrWhiteSpace(cpuName) ? reading : HardwareNames.ShortCpuName(cpuName);
        DashHwCpuSub.Text = f is { Cores: > 0 } ? $"{f.Cores} núcleos / {f.Threads} threads" : "";

        // RAM
        var (total, _) = Optimizer.MemoryStatus();
        var ramKind = string.Join(" ", new[] { f?.RamType ?? "", f is { RamSpeedMts: > 0 } ? $"{f.RamSpeedMts} MT/s" : "" }.Where(s => s.Length > 0));
        DashRamMeta.Text = total > 0 ? $"Total {Math.Round(total / 1073741824.0):0} GB" + (ramKind.Length > 0 ? $"  •  {ramKind}" : "") : "";
        DashHwRam.Text = total > 0 ? $"{Math.Round(total / 1073741824.0):0} GB" + (f?.RamType is { Length: > 0 } t ? $" {t}" : "") : reading;
        // DashHwRamSub ("X GB usados (Y%)") é ao vivo, em RefreshDashLive.

        // GPU (já lida pela página Meu PC): integrada × dedicada pelo nome; VRAM só quando a placa informa.
        var gpus = DashGpus;
        if (gpus.Count > 0)
        {
            var gpu = gpus[0];
            DashHwGpu.Text = HardwareNames.ShortGpuName(gpu.Name);
            var gpuParts = new List<string>
            {
                HardwareNames.IsIntegratedGpu(gpu.Name) ? "Integrada" : gpu.VramBytes > 0 ? $"Dedicada  •  {Gb((long)gpu.VramBytes)}" : gpu.Vendor,
            };
            if (gpus.Count > 1) gpuParts.Add($"+ {gpus.Count - 1} {(gpus.Count == 2 ? "outra placa" : "outras placas")}");
            DashHwGpuSub.Text = string.Join("  •  ", gpuParts.Where(s => !string.IsNullOrWhiteSpace(s)));
            DashGpuName.Text = DashHwGpu.Text;
            DashGpuMeta.Text = DashHwGpuSub.Text;
        }
        else
        {
            DashHwGpu.Text = reading;
            DashHwGpuSub.Text = "";
            DashGpuName.Text = reading;
            DashGpuMeta.Text = "";
        }

        // Placa-mãe
        DashHwBoard.Text = f is null ? "Lendo…" : Or(f.BoardModel);
        DashHwBoardSub.Text = f?.BoardMaker is { Length: > 0 } maker ? "Fabricante: " + maker : "";

        // Sistema
        DashSysName.Text = f?.ComputerName ?? Environment.MachineName;
        DashSysOs.Text = f is null ? "Lendo…" : Or(f.OsName);
        DashSysVersion.Text = f is null ? "Lendo…" :
            f.OsDisplayVersion.Length > 0 && f.OsBuild.Length > 0 ? $"{f.OsDisplayVersion} (Build {f.OsBuild}{(f.OsRevision > 0 ? "." + f.OsRevision : "")})" :
            Or(f.OsBuild.Length > 0 ? $"Build {f.OsBuild}" : "");
        DashSysArch.Text = f is null ? "Lendo…" : Or(f.Architecture);

        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        DashFooter.Text = $"HIDRA Optimizer {version}  •  Tudo o que muda no Windows pede confirmação e pode ser desfeito em Restauração";
    }

    /// <summary>Disco principal = a unidade C: (lida por DriveMap, a mesma da página Meu PC).</summary>
    private void RefreshDashDisk()
    {
        if (DashDiskValue is null) return;
        var c = _drives.FirstOrDefault(d => d.Letter.StartsWith("C", StringComparison.OrdinalIgnoreCase));
        if (c is null || c.Total <= 0)
        {
            DashDiskValue.Text = "–";
            DashDiskFree.Text = "Lendo…";
            return;
        }
        double pct = c.UsedFraction * 100;
        DashDiskValue.Text = $"{pct:0}%";
        DashDiskBar.Value = pct;
        DashDiskFree.Text = $"{DriveCard.Fmt(c.Free)} livres de {DriveCard.Fmt(c.Total)}";
        var media = _facts?.MainDiskMedia ?? "";
        DashDiskMeta.Text = string.Join("  •  ", new[] { media, c.FileSystem }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var model = !string.IsNullOrWhiteSpace(_facts?.MainDiskModel) ? _facts!.MainDiskModel : c.Disk;
        DashHwDisk.Text = string.IsNullOrWhiteSpace(model) ? "Indisponível" : model;
        DashHwDiskSub.Text = string.Join("  •  ", new[] { media, DriveCard.Fmt(c.Total), $"{pct:0}% usado" }.Where(s => !string.IsNullOrWhiteSpace(s)));
        RefreshHealthScore(); // a recomendação de espaço depende do disco
    }

    // ---------------- Diagnóstico (página própria + recomendações do Dashboard) ----------------

    private bool _diagStarted;

    /// <summary>Roda o diagnóstico só uma vez por abertura (a leitura de hardware não muda enquanto o app está aberto).</summary>
    private void EnsureDiagnostics()
    {
        if (_diagStarted) return;
        _diagStarted = true;
        RefreshDiagnostics();
    }

    private void DiagRefresh_Click(object sender, RoutedEventArgs e) => RefreshDiagnostics(force: true);

    /// <summary>
    /// Lê o PC fora da UI, monta as linhas e colore cada achado pela gravidade. Honesto: só o que o PC realmente tem.
    /// Sem <paramref name="force"/>, reaproveita o diagnóstico guardado (24 h, mesmo PC) para não pesar o PC à toa.
    /// </summary>
    private async void RefreshDiagnostics(bool force = false)
    {
        DiagWhen.Text = "Analisando…";
        DiagRefresh.IsEnabled = false;
        IReadOnlyList<DiagnosticFinding> findings;
        DateTimeOffset readAt = DateTimeOffset.Now;
        try
        {
            (findings, readAt) = await System.Threading.Tasks.Task.Run(() =>
            {
                var now = DateTimeOffset.UtcNow;
                if (!force && DiagnosticsCache.Load() is { } cache && cache.IsFresh(_pcKey, now))
                    return ((IReadOnlyList<DiagnosticFinding>)cache.WithLive(PcDiagnosticsCollector.EnabledStartupCount(), PcDiagnosticsCollector.GameFindings()), cache.SavedAt);
                var fresh = PcDiagnosticsCollector.Collect();
                DiagnosticsCache.Save(new DiagnosticsCache { SavedAt = now, Key = _pcKey, Findings = fresh.ToList() });
                return (fresh, now);
            });
        }
        catch { findings = System.Array.Empty<DiagnosticFinding>(); }
        finally { DiagRefresh.IsEnabled = true; }
        var local = readAt.ToLocalTime();
        DiagWhen.Text = local.Date == DateTime.Today ? $"Lido hoje às {local:HH:mm}" : $"Lido em {ShortDate.Day(local)}, {local:HH:mm}";
        ShowFindings(findings);
        _lastFindings = findings;
        RefreshHealthScore();
        RefreshParts();
    }

    /// <summary>Listas do Diagnóstico (em ordem e com problema). Também chamada na troca de tema, com as cores novas.</summary>
    private void ShowFindings(IReadOnlyList<DiagnosticFinding> findings)
    {
        // Conferido e em ordem (Good): lista à parte, verde, sem botão (3 Dez 2026).
        // Não lido ou só informativo (ex.: gráficos do VALORANT): ícone de informação, sem o verde de "em ordem".
        static bool Info(DiagnosticFinding f) => f.Id.EndsWith("-unread") || PcDiagnostics.IsInfoOnly(f);
        DiagOkList.ItemsSource = findings.Where(f => f.Severity == DiagnosticSeverity.Good)
            .Select(f => new RecRow(f.Title, f.Detail,
                (Geometry)FindResource(Info(f) ? "Ico.Info" : "Ico.CheckCircle"),
                Res(Info(f) ? "Muted" : "Ok"), Res(Info(f) ? "VioletWash" : "OkWash"))).ToList();
        DiagOkSection.Visibility = DiagOkList.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var rows = findings.Where(f => f.Severity != DiagnosticSeverity.Good).Select(f => new DiagRow(
            f.Title, f.Detail,
            Res(f.Severity == DiagnosticSeverity.Critical ? "Danger" : "Warn"),
            Res(f.Severity == DiagnosticSeverity.Critical ? "DangerWash" : "WarnWash"),
            (Geometry)FindResource(f.Severity == DiagnosticSeverity.Critical ? "Ico.AlertOctagon" : "Ico.Alert"),
            f.Severity == DiagnosticSeverity.Critical ? "CRÍTICO" : "ATENÇÃO",
            f.Id == PcDiagnostics.BitLockerId ? "RESOLVER" : f.Fix == DiagnosticFix.AutoFix || QuickFixes.CanFix(f.Id) ? "CORRIGIR" : "COMO RESOLVER",
            f)).OrderByDescending(r => r.Finding.Id == PcDiagnostics.BitLockerId).ToList();

        DiagList.ItemsSource = rows;
        DiagEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private IReadOnlyList<DiagnosticFinding>? _lastFindings;

    /// <summary>Depois de otimizar, o Dashboard mostra "em dia" por este tempo e então volta a recomendar.</summary>
    private static readonly TimeSpan OptimizationRecommendAgain = TimeSpan.FromDays(10);

    /// <summary>Se as 2 otimizações já estão aplicadas (estágio Modo de Jogo = janela de 10 dias ativa).</summary>
    private bool OptimizationApplied()
    {
        try { return CurrentPageState().Stage == OptimizationStage.GameMode; }
        catch { return false; }
    }

    /// <summary>
    /// Saúde geral: só a nota de AGORA (a mesma conta honesta do diagnóstico), com a faixa em texto. Sem "depois".
    /// Também preenche as recomendações (até 4 achados, do mais grave ao mais leve).
    /// </summary>
    private void RefreshHealthScore()
    {
        if (DashHealthValue is null) return; // XAML ainda não carregou
        if (_lastFindings is null)
        {
            DashHealthValue.Text = "–";
            DashHealthSub.Text = "Analisando o PC…";
            DashHealthRing.Value = 0;
            DashRecs.ItemsSource = new[] { new RecRow("Analisando o PC…", "Lendo os pontos que custam desempenho.",
                (Geometry)FindResource("Ico.Search"), Res("Violet"), Res("VioletWash")) };
            return;
        }

        var s = PcDiagnostics.ScoreHealth(OptimizationApplied(), _lastFindings);
        DashHealthValue.Text = s.Now.ToString();
        DashHealthRing.Value = s.Now;
        DashHealthSub.Text = s.Band switch
        {
            PcDiagnostics.HealthBand.Weak => "Fraco  •  Precisa de atenção",
            PcDiagnostics.HealthBand.Fair => "Razoável  •  Há o que melhorar",
            PcDiagnostics.HealthBand.Good => "Bom  •  Poucos pontos de atenção",
            _ => "Excelente  •  Sistema saudável",
        };
        PaintHealthTone(s.Now);

        // Guarda a nota medida (só quando muda, ou a cada 6 h). O cartão com a linha saiu (virou GPU, 3 Dez 2026);
        // o histórico continua sendo gravado para quando voltar a ser mostrado.
        _healthHistory ??= HealthHistory.Load();
        var updated = HealthHistory.Add(_healthHistory, DateTime.Now, s.Now);
        if (!ReferenceEquals(updated, _healthHistory))
        {
            _healthHistory = updated;
            HealthHistory.Save(updated);
        }

        // Ordem: achados do diagnóstico (pior primeiro) → espaço em disco → "tudo certo" → otimização pendente →
        // dicas lidas deste PC (inicialização, gráficos integrados). As dicas não mexem na nota; só informam.
        var recs = _lastFindings
            .Where(f => f.Severity != DiagnosticSeverity.Good)
            .OrderByDescending(f => f.Severity)
            .Select(f => new RecRow(f.Title, f.Detail,
                (Geometry)FindResource(f.Severity == DiagnosticSeverity.Critical ? "Ico.AlertOctagon" : "Ico.Alert"),
                Res(f.Severity == DiagnosticSeverity.Critical ? "Danger" : "Warn"),
                Res(f.Severity == DiagnosticSeverity.Critical ? "DangerWash" : "WarnWash")))
            .ToList();
        var c = _drives.FirstOrDefault(d => d.Letter.StartsWith("C", StringComparison.OrdinalIgnoreCase));
        if (c is { Total: > 0 } && c.UsedFraction >= 0.85)
            recs.Add(new RecRow("Pouco espaço no disco C:",
                $"Só {DriveCard.Fmt(c.Free)} livres de {DriveCard.Fmt(c.Total)}. Com o disco quase cheio, o Windows demora mais para atualizar e gravar cache.",
                (Geometry)FindResource("Ico.Disk"), Res("Warn"), Res("WarnWash")));
        if (recs.Count == 0)
            recs.Add(new RecRow("Sistema saudável", "O diagnóstico não encontrou nada que custe desempenho neste PC.",
                (Geometry)FindResource("Ico.CheckCircle"), Res("Ok"), Res("OkWash")));
        // Pedido do dono (3 Dez 2026): depois de otimizar, o item fica verde ("em dia") e volta a recomendar após 10 dias.
        var now = DateTimeOffset.UtcNow;
        var done = IsOptimizationTestMode ? null : _settings.OptimizationWorkflow?.CompletedAtUtc;
        bool upToDate = done is { } d && d <= now && now - d < OptimizationRecommendAgain;
        if (upToDate)
            recs.Insert(0, new RecRow("Otimização do Windows em dia",
                $"Aplicada em {ShortDate.Day(done!.Value.ToLocalTime())}. Volta a recomendar em {ShortDate.Day(done.Value.Add(OptimizationRecommendAgain).ToLocalTime())}.",
                (Geometry)FindResource("Ico.CheckCircle"), Res("Ok"), Res("OkWash")));
        else if (IsOptimizationTestMode && OptimizationApplied())
            recs.Insert(0, new RecRow("Otimização do Windows em dia", "Modo teste: as 2 etapas foram simuladas. Nada foi alterado.",
                (Geometry)FindResource("Ico.CheckCircle"), Res("Ok"), Res("OkWash")));
        else
            recs.Add(new RecRow("Otimização do Windows",
                done is null ? "As 2 etapas ainda não foram aplicadas neste PC. Abra a aba Otimização."
                             : $"A última foi em {ShortDate.Day(done.Value.ToLocalTime())}, há mais de 10 dias. Abra a aba Otimização para refazer.",
                (Geometry)FindResource("Ico.Zap"), Res("Violet"), Res("VioletWash")));
        if (_startupEnabled is int startup and > 0 && !_lastFindings.Any(f => f.Id == "startup-heavy"))
            recs.Add(new RecRow(startup == 1 ? "1 programa na inicialização" : $"{startup} programas na inicialização",
                "Abrem junto com o Windows. Revise em Inicialização o que não precisa.",
                (Geometry)FindResource("Ico.Power"), Res("Info"), InfoWash));
        if (DashGpus is { Count: 1 } onlyGpu && HardwareNames.IsIntegratedGpu(onlyGpu[0].Name))
            recs.Add(new RecRow("Gráficos integrados",
                "A GPU usa a memória do sistema. Em jogos, qualidade gráfica no médio ou baixo rende mais FPS.",
                (Geometry)FindResource("Ico.Gpu"), Res("Purple"), PurpleWash));
        DashRecs.ItemsSource = recs.Take(4).ToList();
    }

    /// <summary>
    /// Cores do cartão Saúde geral pela nota (pedido do dono, 3 Dez 2026): 65+ verde, 50–64 amarelo,
    /// 35–49 laranja, abaixo de 35 vermelho. Anel (degradê), escudo, raios e número mudam juntos.
    /// </summary>
    internal static (Color Light, Color Main, Color Dark, Color Wash, Color Edge) HealthTone(int score) => score switch
    {
        >= 65 => (Color.FromRgb(0x4A, 0xDE, 0x80), Color.FromRgb(0x16, 0xA3, 0x4A), Color.FromRgb(0x15, 0x80, 0x3D), Color.FromRgb(0xE8, 0xF8, 0xEE), Color.FromRgb(0xAE, 0xE5, 0xC2)),
        >= 50 => (Color.FromRgb(0xFD, 0xE0, 0x47), Color.FromRgb(0xEA, 0xB3, 0x08), Color.FromRgb(0xA1, 0x62, 0x07), Color.FromRgb(0xFE, 0xF8, 0xE1), Color.FromRgb(0xF5, 0xDD, 0x8A)),
        >= 35 => (Color.FromRgb(0xFD, 0xBA, 0x74), Color.FromRgb(0xF9, 0x73, 0x16), Color.FromRgb(0xC2, 0x41, 0x0C), Color.FromRgb(0xFF, 0xF0, 0xE4), Color.FromRgb(0xFB, 0xC9, 0x9E)),
        _ => (Color.FromRgb(0xF8, 0x71, 0x71), Color.FromRgb(0xDC, 0x26, 0x26), Color.FromRgb(0xB9, 0x1C, 0x1C), Color.FromRgb(0xFD, 0xEB, 0xEB), Color.FromRgb(0xF5, 0xB5, 0xB5)),
    };

    private void PaintHealthTone(int score)
    {
        var t0 = HealthTone(score);
        var t = (Light: ThemeManager.Tint(t0.Light, ColorRole.Foreground), Main: ThemeManager.Tint(t0.Main, ColorRole.Foreground),
                 Dark: ThemeManager.Tint(t0.Dark, ColorRole.Foreground), Wash: ThemeManager.Tint(t0.Wash, ColorRole.Background),
                 Edge: ThemeManager.Tint(t0.Edge, ColorRole.Border));
        var ring = new LinearGradientBrush(t.Light, t.Dark, new Point(0, 0), new Point(1, 1));
        ring.Freeze();
        DashHealthRing.RingBrush = ring;
        DashHealthRing.TrackBrush = Frozen(t.Wash);
        var main = Frozen(t.Main);
        DashHealthRingZap.Foreground = main;
        DashHealthShieldZap.Foreground = main;
        DashHealthShieldFill.Foreground = Frozen(t.Wash);
        DashHealthShieldEdge.Foreground = Frozen(t.Edge);
        var dark = Frozen(t.Dark);
        DashHealthValue.Foreground = dark;
    }

    private IReadOnlyList<HealthHistory.Sample>? _healthHistory;

    private static Brush InfoWash => ThemeManager.Brush("#E6F6FA", ColorRole.Background);
    private static Brush PurpleWash => ThemeManager.Brush("#F3EEFF", ColorRole.Background);
    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Botão do achado: "Corrigir" leva à aba que resolve; "Como resolver" abre o passo a passo (hardware/BIOS).</summary>
    private void DiagAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DiagRow row }) return;
        var f = row.Finding;
        if (f.Id == PcDiagnostics.BitLockerId)
        {
            RunBitLockerOff(f);
            return;
        }
        if (QuickFixes.CanFix(f.Id))
        {
            RunQuickFix(f);
            return;
        }
        if (f.Fix == DiagnosticFix.AutoFix)
        {
            if (f.Id == "startup-heavy") NavStartup.IsChecked = true;
            else NavOptimizeMain.IsChecked = true;
        }
        else
            ShowHowTo(f);
    }

    // ---------------- Como resolver: painel no meio com passo a passo + atalho do Windows ----------------

    private DiagnosticShortcut? _howToShortcut;
    private bool _howToKeysHooked;

    private sealed record HowToStep(int Number, string Text);

    private void ShowHowTo(DiagnosticFinding f)
    {
        bool critical = f.Severity == DiagnosticSeverity.Critical;
        HowToTitle.Text = f.Title;
        HowToDetail.Text = f.Detail;
        HowToIcon.Data = (Geometry)FindResource(critical ? "Ico.AlertOctagon" : "Ico.Alert");
        HowToIcon.Foreground = Res(critical ? "Danger" : "Warn");
        HowToIconWash.Background = Res(critical ? "DangerWash" : "WarnWash");
        HowToSteps.ItemsSource = DiagnosticShortcuts.Steps(f.HowTo).Select((s, i) => new HowToStep(i + 1, s)).ToList();

        _howToShortcut = DiagnosticShortcuts.For(f);
        HowToOpen.Visibility = HowToCommand.Visibility = _howToShortcut is null ? Visibility.Collapsed : Visibility.Visible;
        if (_howToShortcut is { } s)
        {
            HowToOpenText.Text = s.ButtonText;
            HowToCommand.Text = $"Abre: {s.Where}\nComando: {s.Command}";
        }

        if (!_howToKeysHooked)
        {
            _howToKeysHooked = true;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape && HowToSheet.Visibility == Visibility.Visible)
                {
                    HowToSheet.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                }
            };
        }
        HowToSheet.Visibility = Visibility.Visible;
        if (IsLoaded) Entrance.Play(HowToCard);
    }

    private void HowToClose_Click(object sender, RoutedEventArgs e) => HowToSheet.Visibility = Visibility.Collapsed;
    private void HowToBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => HowToSheet.Visibility = Visibility.Collapsed;

    /// <summary>Só abre a tela do Windows (ou o site oficial); nada é alterado pelo app.</summary>
    private void HowToOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_howToShortcut is not { } s) return;
        try
        {
            System.Diagnostics.Process.Start(DiagnosticShortcuts.StartInfo(s))?.Dispose();
            HowToSheet.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            HowToCommand.Text = $"Não abriu ({ex.Message}). Digite no Executar (Win + R): {s.Command}";
        }
    }

    /// <summary>Uma linha do painel de diagnóstico, já pronta para a UI (cor, ícone, rótulo e ação).</summary>
    private sealed record DiagRow(string Title, string Detail, Brush Accent, Brush Wash, Geometry Icon,
        string SeverityText, string ActionText, DiagnosticFinding Finding);

    /// <summary>Uma recomendação do Dashboard (ícone num círculo colorido + título + texto).</summary>
    private sealed record RecRow(string Title, string Detail, Geometry Icon, Brush Accent, Brush Wash);

    // ---------------- Etapas (cartão Otimização, botão OTIMIZAR AGORA e Modo de Jogo da lateral) ----------------

    /// <summary>Desenha o estado da otimização a partir dos mesmos três botões da página Otimizações.</summary>
    private void UpdateDashStage(OptimizationPageState state, StageButtons buttons)
    {
        var running = buttons.RunningAction;
        var available = buttons.AvailableAction;

        bool gameModeUsed = state.Stage == OptimizationStage.GameMode && buttons.GameMode == StageButtonState.WaitingRestart;


        PaintGameLock(state, buttons, gameModeUsed);

        // A otimização mudou → a nota também muda (reusa o último diagnóstico, sem reler o hardware).
        RefreshHealthScore();
    }

    /// <summary>Por que o Modo Gamer está bloqueado agora (título e texto do aviso); nulo = liberado.</summary>
    private (string Title, string Text)? _gameLock = ("Otimize primeiro", "");

    /// <summary>
    /// Pedido do dono (3 Dez 2026): o Modo de Jogo fica só no item Modo Gamer do menu. Sem as 2 etapas, o item mostra um
    /// cadeado e o clique abre um aviso pequeno no meio da tela em vez da página. A trava é a mesma da página Otimizações.
    /// </summary>
    private void PaintGameLock(OptimizationPageState state, StageButtons buttons, bool used)
    {
        // Janela do Modo de Jogo aberta (ou ativando): a trava de operações segura o resto, mas o cartão não é "Bloqueado".
        if (_gameModePlanning || _gameModeRunning) buttons = buttons with { GameMode = StageButtonState.Running };
        bool free = buttons.GameMode is StageButtonState.Available or StageButtonState.Running or StageButtonState.Done || used;
        _unlockSteps = free ? Array.Empty<GameModeUnlockStep>() : GameModePanelText.UnlockSteps(state.Stage);
        _gameLock = free ? null : buttons.RunningAction is StageAction.Prepare or StageAction.Finish
            ? ("Uma etapa está rodando", "Espere a etapa da otimização terminar. O Modo de Jogo libera depois das 2 etapas e do reinício.")
            : state.Stage switch
            {
                OptimizationStage.AwaitingFirstRestart => ("Reinicie o PC",
                    "A etapa 1 já foi feita. Reinicie o PC para liberar a etapa 2. Depois dela e de mais um reinício, o Modo de Jogo libera aqui."),
                OptimizationStage.Finish => ("Falta a etapa 2",
                    "A etapa 1 está pronta. Rode a etapa 2 em Otimizações e reinicie o PC para liberar o Modo de Jogo."),
                OptimizationStage.AwaitingSecondRestart => ("Só falta reiniciar",
                    "As 2 etapas estão feitas. Reinicie o PC e o Modo de Jogo libera aqui."),
                OptimizationStage.Prepare => ("Otimize primeiro",
                    "O Modo de Jogo usa o Windows já otimizado. Faça as 2 etapas em Otimizações (com um reinício entre elas) e ele libera aqui."),
                _ => ("Ainda bloqueado", "Abra Otimizações para ver o que falta para liberar o Modo de Jogo."),
            };
        PaintSideGameMode(buttons.GameMode, used);
    }

    /// <summary>Cartão "Modo de Jogo" do rodapé: o estado real (cadeado quando bloqueado; o clique abre a tela ou o aviso).</summary>
    private void PaintSideGameMode(StageButtonState state, bool used)
    {
        if (SideGameModeState is null) return;
        (string title, string hint, bool on) = state switch
        {
            StageButtonState.Running when _gameModePlanning && !_gameModeRunning => ("Pronto", "Escolhendo o jogo…", false),
            StageButtonState.Running => ("Ativando…", "Abrindo o jogo escolhido", true),
            StageButtonState.Available => ("Pronto", "Clique para escolher o jogo", false),
            StageButtonState.WaitingRestart when used => ("Online", "Ativo até reiniciar o PC", true),
            StageButtonState.Done => ("Online", "Ativo até reiniciar o PC", true),
            _ => ("Bloqueado", "Veja o que falta", false),
        };
        // Bloqueado: o próximo passo que falta, em vez do genérico "Veja o que falta".
        if (_gameLock is not null && state is not (StageButtonState.Running or StageButtonState.Available or StageButtonState.Done)
            && GameModePanelText.NextStep(_unlockSteps) is { } next)
            hint = "Falta: " + next;
        SideGameModeState.Text = title;
        SideGameModeHint.Text = hint;
        // Online (pedido do dono, 3 Dez 2026): chave e título em verde enquanto o Modo de Jogo vale nesta sessão.
        bool online = title == "Online";
        SideGameModeDot.Background = online ? ThemeManager.Brush("#22C55E", ColorRole.Foreground) : on ? Res("VioletFill") : ThemeManager.Brush("#E5EAF1", ColorRole.Background);
        SideGameModeDot.BorderBrush = online ? ThemeManager.Brush("#16A34A", ColorRole.Foreground) : on ? Res("Violet") : ThemeManager.Brush("#CBD5E1", ColorRole.Border);
        if (online) SideGameModeState.Foreground = ThemeManager.Brush("#16A34A", ColorRole.Foreground);
        else SideGameModeState.ClearValue(TextBlock.ForegroundProperty);
        SideGameModeKnob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        SideGameModeLockIcon.Visibility = _gameLock is null ? Visibility.Collapsed : Visibility.Visible;
        SideGameMode.ToolTip = _gameLock is not null ? "Bloqueado: libera depois das 2 etapas" : online ? "Ver o resultado do Modo de Jogo" : "Abrir o Modo de Jogo";
        PaintGameHub(state, used, online);
    }

    /// <summary>Painel de vidro do Modo de Jogo na aba Otimização: só aparece com as 2 etapas feitas (pedido do dono, 11 Dez 2026).</summary>
    private void PaintGameHub(StageButtonState state, bool used, bool online)
    {
        if (GameHub is null) return;
        // HIDRA_PREVIEW_GAMEHUB=1: só mostra o painel para conferência visual (não libera nada).
        bool show = OptimizationApplied() || Environment.GetEnvironmentVariable("HIDRA_PREVIEW_GAMEHUB") == "1";
        GameHub.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // Com as 2 etapas feitas, os cartões das etapas somem e fica só o Modo de Jogo (voltam quando a janela de 10 dias acaba).
        if (StageCards is not null) StageCards.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (!show) return;
        var done = IsOptimizationTestMode ? null : _settings.OptimizationWorkflow?.CompletedAtUtc;
        GameHubBody.Text = done is { } d
            ? $"As 2 etapas foram aplicadas em {ShortDate.Day(d.ToLocalTime())}. Antes de jogar, ative o Modo de Jogo: ele deixa o Windows no ponto e abre o seu jogo."
            : "As 2 etapas foram aplicadas neste PC. Antes de jogar, ative o Modo de Jogo: ele deixa o Windows no ponto e abre o seu jogo.";
        GameHubRenew.Text = done is { } r
            ? $"Etapas 1 e 2 liberam de novo em {ShortDate.Day(r.Add(OptimizationLifecycle.GameAccessWindow).ToLocalTime())}"
            : "Etapas 1 e 2 liberam de novo em 10 dias";
        (string text, bool enabled, string hint) = state switch
        {
            StageButtonState.Running => ("Ativando…", false, ""),
            StageButtonState.Available => ("Ativar Modo de Jogo", true, ""),
            _ when online => ("Ver resultado", true, "Online · ativo até reiniciar o PC"),
            StageButtonState.WaitingRestart => ("Reinicie para ativar", false, "Já usado nesta inicialização"),
            _ => ("Ativar Modo de Jogo", false, ""),
        };
        GameHubButtonText.Text = text;
        GameHubButton.IsEnabled = enabled || !OptimizationApplied();
        bool live = GameHubButton.IsEnabled;
        var fg = live ? Brushes.White : Res("Muted");
        GameHubButtonText.Foreground = fg;
        GameHubButtonIcon.Foreground = fg;
        GameHubButton.Background = live ? CtaBlue : CtaMuted;
        GameHubButton.BorderBrush = live ? CtaBlue : CtaMutedEdge;
        GameHubState.Text = hint;
        GameHubState.Visibility = hint.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

}
