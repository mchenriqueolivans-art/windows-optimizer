using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>Saúde dos discos e exportação de relatório.</summary>
public partial class MainWindow
{
    // ================= Saúde dos discos =================

    private bool _diskHealthBusy;

    private async void RefreshDiskHealth()
    {
        if (_diskHealthBusy) return;
        _diskHealthBusy = true;
        BtnDiskRefresh.IsEnabled = false;
        DiskHealthStatus.Text = "Lendo os discos…";
        try
        {
            var sensors = _monitor.Rows.ToList();
            var cards = await Task.Run(() => DiskHealth.Read(sensors));
            DiskCards.ItemsSource = cards;
            int bad = cards.Count(c => c.Verdict is DiskVerdict.Warning or DiskVerdict.Critical);
            DiskHealthStatus.Text = cards.Count == 0
                ? "Nenhum disco encontrado."
                : bad == 0
                    ? $"{cards.Count} disco(s) · nenhum problema encontrado · lido às {DateTime.Now:HH:mm:ss}"
                    : $"{cards.Count} disco(s) · {bad} precisa(m) de atenção · lido às {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex) { DiskHealthStatus.Text = "Falhou: " + ex.Message; }
        finally
        {
            _diskHealthBusy = false;
            BtnDiskRefresh.IsEnabled = true;
        }
    }

    private void BtnDiskRefresh_Click(object sender, RoutedEventArgs e) => RefreshDiskHealth();

    // ================= Relatório exportável =================

    private async void BtnReport_Click(object sender, RoutedEventArgs e)
    {
        // PDF primeiro (pedido do dono, 3 Dez 2026); o TXT continua para colar numa IA.
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Exportar relatório"),
            Filter = $"{Loc.T("Relatório em PDF")} (*.pdf)|*.pdf|{Loc.T("Texto simples para IA")} (*.txt)|*.txt|{Loc.T("Página HTML")} (*.html)|*.html|{Loc.T("Dados JSON")} (*.json)|*.json",
            FilterIndex = 1,
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = $"Hermes-relatorio-{DateTime.Now:yyyyMMdd-HHmm}",
        };
        // Para testar sem a janela de salvar: HERMES_REPORT_TO="C:\pasta\relatorio.pdf". Só no build de desenvolvimento
        // (DEBUG): o app publicado é administrador e só grava onde a pessoa escolheu na janela de salvar.
#if DEBUG
        var testPath = Environment.GetEnvironmentVariable("HERMES_REPORT_TO");
#else
        string? testPath = null;
#endif
        if (string.IsNullOrWhiteSpace(testPath) && dlg.ShowDialog(this) != true) return;
        string path = string.IsNullOrWhiteSpace(testPath) ? dlg.FileName : testPath;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        bool json = ext == ".json";
        bool pdf = ext == ".pdf";
        bool html = ext is ".html" or ".htm";

        BtnReport.IsEnabled = false;
        BtnReport.Content = "GERANDO…";
        try
        {
            // Dados que vivem na interface são copiados aqui (thread da tela); a leitura dos discos roda em segundo plano.
            var sensorsSnapshot = _monitor.Rows.ToList();
            var peripherals = await Task.Run(PeripheralsCollector.Read);
            var data = new ReportData
            {
                Date = DateTime.Now,
                Machine = Environment.MachineName,
                AppVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "",
                LogoBase64 = LoadLogoBase64(),
                System = _systemInfo.Select(ReportBuilder.ToNode).Where(n => n != null).Cast<ReportNode>().ToList(),
                Gpus = _gpus.Select(ReportGpuOf).ToList(),
                // "OTIMIZAÇÃO APLICADA": o que o diário de alterações tem aplicado (antes, depois, quando). O diário fica
                // na pasta só de administradores: no modo de teste ou sem administrador, sai "nada aplicado ainda".
                Optimizations = IsOptimizationTestMode || !SensorMonitor.IsElevated
                    ? new()
                    : JournalReportMapper.From(await Task.Run(RestoreRuntime.JournalEntries)),
                HealthScore = _lastFindings is null ? null : PcDiagnostics.ScoreHealth(OptimizationApplied(), _lastFindings).Now,
                HealthBand = _lastFindings is null ? null : HealthBandText(PcDiagnostics.ScoreHealth(OptimizationApplied(), _lastFindings).Band),
                Findings = (_lastFindings ?? Array.Empty<DiagnosticFinding>()).Select(ReportFindingOf).ToList(),
                Parts = _lastParts is null ? null : ReportPartsOf(_lastParts),
                Peripherals = Peripherals.ToNodes(peripherals),
                Serial = Peripherals.SerialOf(peripherals.Pc),
            };
            var disks = await Task.Run(() => DiskHealth.Read(sensorsSnapshot));
            data.Disks.AddRange(disks.Select(d => new ReportDisk(d.Title, d.Meta, d.VerdictText, d.Reasons, d.Metrics)));
            var power = await Task.Run(() => BatteryInfo.Read(sensorsSnapshot));
            data.Power.AddRange(power.Select(d => new ReportDisk(d.Title, d.Meta, d.VerdictText, d.Reasons, d.Metrics)));
            if (_lastNet != null)
                data.Network.AddRange(_lastNet.Select(d => new ReportDisk(d.Title, d.Meta, d.VerdictText, d.Reasons, d.Metrics)));

            if (pdf)
            {
                if (!await PdfExport.SaveAsync(ReportBuilder.Html(data), path))
                {
                    // Sem Edge/Chrome para imprimir: entrega a mesma página em HTML (abre em qualquer navegador e imprime).
                    path = Path.ChangeExtension(path, ".html");
                    await File.WriteAllTextAsync(path, ReportBuilder.Html(data), new UTF8Encoding(true));
                    GlassDialog.Tell(this, "PDF não gerado", "Não encontramos o Microsoft Edge para criar o PDF. O relatório foi salvo como página HTML no mesmo lugar.");
                }
            }
            else
            {
                string text = json ? ReportBuilder.Json(data) : html ? ReportBuilder.Html(data) : ReportBuilder.Text(data);
                await File.WriteAllTextAsync(path, text, new UTF8Encoding(true));
            }

            SystemSub.Text = $"Relatório salvo em {path}";
            // Auditoria I6: nunca ShellExecute elevado (leria HKCU\Software\Classes, que a conta muda). O explorer.exe
            // por caminho completo entrega a abertura ao Explorer da sessão, sem administrador.
            try { using var opened = Process.Start(ReportOpener.StartInfo(path)); } catch { }
        }
        catch (Exception ex)
        {
            GlassDialog.Tell(this, "Relatório não gerado", ex.Message);
        }
        finally
        {
            BtnReport.Content = "EXPORTAR RELATÓRIO";
            BtnReport.IsEnabled = true;
        }
    }

    /// <summary>A placa como no Meu PC, com o "Estado da placa" (lido do driver na hora) quando houver.</summary>
    private static ReportGpu ReportGpuOf(GpuInfo g)
    {
        var sections = g.Sections.Select(ReportBuilder.ToNode).Where(n => n != null).Cast<ReportNode>().ToList();
        try
        {
            var live = g.LiveExtras();
            if (live.Count > 0) sections.Insert(0, new ReportNode("ESTADO DA PLACA", null, live.Select(k => new ReportNode(k.Key, k.Value, null)).ToList()));
        }
        catch (Exception) { }
        return new ReportGpu(g.Name, g.Subtitle, sections);
    }

    private static ReportFinding ReportFindingOf(DiagnosticFinding f) => new(f.Title, f.Detail,
        f.Severity switch
        {
            DiagnosticSeverity.Critical => ReportBuilder.Critical,
            DiagnosticSeverity.Warning => ReportBuilder.Warning,
            _ => f.Id.EndsWith("-unread") ? ReportBuilder.Unread : PcDiagnostics.IsInfoOnly(f) ? ReportBuilder.Info : ReportBuilder.Ok,
        },
        f.Severity == DiagnosticSeverity.Good ? null : ReportHowTo(f.HowTo));

    /// <summary>
    /// No relatório não há o botão do app: "Clique no botão abaixo (abre X)" vira "Abra X". Traduz antes de trocar,
    /// para o texto traduzido continuar sendo achado (o relatório chama Loc.T de novo, que devolve o mesmo texto).
    /// </summary>
    internal static string? ReportHowTo(string? howTo)
    {
        if (howTo is null) return null;
        var text = Loc.T(howTo);
        foreach (var (find, put) in ButtonSteps)
            text = System.Text.RegularExpressions.Regex.Replace(text, find, put);
        return text;
    }

    private static readonly (string Find, string Put)[] ButtonSteps =
    {
        (@"Clique no botão abaixo \(abre ([^)]+)\)", "Abra $1"),
        (@"Click the button below \(opens ([^)]+)\)", "Open $1"),
        (@"Haz clic en el botón de abajo \(abre ([^)]+)\)", "Abre $1"),
        (@"नीचे दिए बटन पर क्लिक करें \(([^)]+) खुलेगा\)", "$1 खोलें"),
        (@"下のボタンをクリックします \(([^)]+) が開きます\)", "$1 を開きます"),
        (@"아래 버튼을 클릭하세요\(([^)]+?)(?:이|가) 열립니다\)", "$1을(를) 여세요"),
    };

    private static ReportParts ReportPartsOf(PartsAdvisor.Report r)
    {
        static ReportPick Pick(PartsAdvisor.Suggestion s) =>
            new(s.Name, s.Label, s.Fit, s.Note, s.GainPct is > 0 ? PartsAdvisor.GainText(s.GainPct) : null);
        return new ReportParts(PartsPill(r.Verdict), r.Headline, r.Detail, PartsFootnoteText(r),
            string.IsNullOrWhiteSpace(r.CpuName) ? "Indisponível" : r.CpuName, string.IsNullOrWhiteSpace(r.GpuName) ? "Indisponível" : r.GpuName,
            r.CpuPicks.Select(Pick).ToList(), r.GpuPicks.Select(Pick).ToList(), r.Extras.Select(Pick).ToList(),
            PartsCompared(r) && r.CpuPicks.Count == 0 && r.CpuEmpty.Length > 0 ? r.CpuEmpty : null,
            PartsCompared(r) && r.GpuPicks.Count == 0 && r.GpuEmpty.Length > 0 ? r.GpuEmpty : null);
    }

    private static string HealthBandText(PcDiagnostics.HealthBand band) => band switch
    {
        PcDiagnostics.HealthBand.Weak => "Fraco  •  Precisa de atenção",
        PcDiagnostics.HealthBand.Fair => "Razoável  •  Há o que melhorar",
        PcDiagnostics.HealthBand.Good => "Bom  •  Poucos pontos de atenção",
        _ => "Excelente  •  Sistema saudável",
    };

    private static string? LoadLogoBase64()
    {
        try
        {
            // Logo do Hermes reduzida (a original tem ~250 KB; no relatório basta 160 px).
            var img = new System.Windows.Media.Imaging.BitmapImage();
            img.BeginInit();
            img.UriSource = new Uri("pack://application:,,,/Assets/hermes-logo.png");
            img.DecodePixelWidth = 160;
            img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            img.EndInit();
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return Convert.ToBase64String(ms.ToArray());
        }
        catch { return null; }
    }
}
