using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Configurações > Ativar Telemetria (dono, 14 Dez 2026). Desligada por padrão. Ligada: ao abrir, de hora em hora
/// (manda no máximo de 6 em 6 h) e logo ao ligar, envia os erros novos do HIDRA, as mudanças novas e o resumo do PC.
/// O texto é limpo em <see cref="Telemetry.Scrub"/> antes de sair. Modo de teste nunca envia.
/// </summary>
public partial class MainWindow
{
    DispatcherTimer? _telemetryTimer;
    bool _telemetrySending;
    bool _telemetryPainting;

    void TelemetryToggle_Loaded(object sender, RoutedEventArgs e) => PaintTelemetry();

    void PaintTelemetry()
    {
        _telemetryPainting = true;
        try
        {
            TelemetryToggle.IsChecked = _settings.Telemetry;
            TelemetryState.Text = !_settings.Telemetry ? Loc.T("Desligada")
                : _settings.TelemetryLastSentUtc is { } last
                    ? string.Format(Loc.T("Ligada · último envio em {0}"), last.ToLocalTime().ToString("dd/MM HH:mm"))
                    : Loc.T("Ligada · ainda não enviou");
        }
        finally { _telemetryPainting = false; }
    }

    async void TelemetryToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_telemetryPainting) return;
        bool on = TelemetryToggle.IsChecked == true;
        if (on && !GlassDialog.Ask(this, Loc.T("Ativar telemetria?"),
                Loc.T("O HIDRA vai enviar para a equipe BLACK HOLE:\n• os erros do próprio HIDRA\n• a lista do que ele mudou no seu PC (sem os valores)\n• o modelo do processador, da placa de vídeo, a memória e a versão do Windows\n\nCada envio fica ligado à sua conta do Discord no HIDRA, para a equipe saber de qual PC veio. Não envia arquivos, senhas, nome do PC nem seu usuário do Windows. Fica guardado 30 dias. Você desliga quando quiser."),
                Loc.T("ATIVAR")))
        {
            PaintTelemetry();
            return;
        }
        var previousLast = _settings.TelemetryLastSentUtc;
        _settings.Telemetry = on;
        if (!on) _settings.TelemetryLastSentUtc = null; // ao ligar de novo, começa do zero
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Desligar vale na hora mesmo sem salvar (nada mais sai nesta sessão). Ligar sem salvar: volta a desligada.
            if (on) { _settings.Telemetry = false; _settings.TelemetryLastSentUtc = previousLast; }
            PaintTelemetry();
            GlassDialog.Tell(this, Loc.T("Configurações"), Loc.T("Não deu para salvar a escolha. Tente de novo."));
            return;
        }
        PaintTelemetry();
        Toast(Loc.T("Telemetria"), on ? Loc.T("Ligada. Obrigado por ajudar a melhorar o HIDRA!") : Loc.T("Desligada. Nada mais é enviado."), "");
        if (on) await SendTelemetryAsync(force: true);
    }

    /// <summary>Chamado na abertura da janela: confere agora e depois de hora em hora.</summary>
    void StartTelemetry()
    {
        if (App.StartInOptimizationTestMode) return;
        _telemetryTimer ??= new DispatcherTimer(TimeSpan.FromHours(1), DispatcherPriority.Background, async (_, _) => await SendTelemetryAsync(force: false), Dispatcher);
        _telemetryTimer.Start();
        _ = SendTelemetryAsync(force: false);
    }

    async Task SendTelemetryAsync(bool force)
    {
        if (App.StartInOptimizationTestMode || _telemetrySending) return;
        if (!Telemetry.Due(_settings.Telemetry, _settings.TelemetryLastSentUtc, DateTime.UtcNow, force)) return;
        _telemetrySending = true;
        try
        {
            var started = DateTime.UtcNow;
            var since = _settings.TelemetryLastSentUtc;
            if (since > started) since = null; // relógio estava adiantado e foi corrigido: recomeça do zero
            var report = await Task.Run(() => Telemetry.Build(TelemetrySummaryNow(), ReadTelemetryErrors(), RestoreRuntime.JournalEntries(),
                since, Environment.UserName, Environment.MachineName, HermesAuth.AppVersion));
            if (report is null) return; // nada novo
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (!await HermesAuth.SendTelemetryAsync(report, cts.Token)) return; // sem internet/site recusou: tenta depois
            if (!_settings.Telemetry) return; // desligou enquanto enviava
            _settings.TelemetryLastSentUtc = started;
            try { _settings.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            PaintTelemetry();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("telemetria: " + ex.Message); }
        finally { _telemetrySending = false; }
    }

    /// <summary>Últimos erros da pasta do HIDRA, lidos sem seguir link (o app roda como administrador).</summary>
    static List<TelemetryErrorFile> ReadTelemetryErrors()
    {
        var list = new List<TelemetryErrorFile>();
        try
        {
            using var folder = SafeUserFiles.OpenFolder(CrashLog.DefaultFolder, create: false);
            foreach (var entry in folder.List()
                         .Where(f => !f.IsDirectory && !f.IsReparsePoint && f.Name.StartsWith("erro-", StringComparison.OrdinalIgnoreCase)
                                     && f.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(f => f.LastWriteTimeUtc).Take(Telemetry.MaxErrors))
            {
                try
                {
                    var bytes = folder.ReadAllBytes(entry.Name, 256 * 1024);
                    list.Add(new TelemetryErrorFile(entry.Name, entry.LastWriteTimeUtc, new UTF8Encoding(false).GetString(bytes).TrimStart('﻿')));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return list;
    }

    /// <summary>Resumo leve (registro + cache do painel): nada de WMI aqui.</summary>
    static TelemetrySummary TelemetrySummaryNow()
    {
        string windows = "", build = "", cpu = "";
        try
        {
            using var v = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var product = v?.GetValue("ProductName") as string ?? "Windows";
            var display = v?.GetValue("DisplayVersion") as string ?? "";
            var current = v?.GetValue("CurrentBuild") as string ?? "";
            var ubr = v?.GetValue("UBR") is int u ? "." + u : "";
            // A partir do build 22000 é Windows 11 (o registro ainda diz "Windows 10").
            if (int.TryParse(current, out var b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11");
            windows = (product + " " + display).Trim();
            build = current + ubr;
            using var c = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpu = (c?.GetValue("ProcessorNameString") as string ?? "").Trim();
        }
        catch (Exception) { }
        var gpus = new List<string>();
        try { if (PcInfoCache.Load() is { } cache) gpus.AddRange(cache.Gpus.Select(g => g.Name).Where(n => !string.IsNullOrWhiteSpace(n))); }
        catch (Exception) { }
        var ram = (int)Math.Round(Optimizer.MemoryStatus().Total / 1073741824.0);
        return new TelemetrySummary(windows, build, cpu, gpus, ram, Loc.Current);
    }
}
