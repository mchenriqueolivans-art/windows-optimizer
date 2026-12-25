using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Painel Otimizações no estilo NEX (pedido do dono, 3 Dez 2026): cartão "DNS do jogador" e os dois cartões de etapa.
/// Clicar num provedor guarda a escolha para a etapa 1 (AppSettings.DnsProvider; Automático = mede os 5 e usa o mais
/// rápido) e aplica na hora, com confirmação, diário e desfazer. No modo teste nada é gravado nem aplicado.
/// </summary>
public partial class MainWindow
{
    private readonly WindowsNexDnsBackend _dnsBackend = new();
    private readonly OptimizationRunSnapshotStore _dnsSnapshotStore =
        new(Path.Combine(AppSettings.Folder, "dns-snapshots"));
    private readonly NexDnsCacheEngine _dnsCacheEngine = new(new WindowsNexDnsCacheBackend());
    private bool _dnsBusy;

    // Curvas vetoriais estáticas, compartilhadas entre as instâncias da janela.
    public static Geometry OptimizerWave { get; } = CreateWave();

    private static Geometry CreateWave()
    {
        var wave = new StreamGeometry();
        using (var ctx = wave.Open())
        {
            for (int i = 0; i <= 24; i++)
            {
                double t = i / 24d;
                ctx.BeginFigure(new Point(0, 50 + 65 * t), false, false);
                ctx.BezierTo(new Point(180, 320 - 360 * t), new Point(290, -90 + 255 * t),
                    new Point(600, 98), true, true);
                ctx.BezierTo(new Point(850, 295 - 305 * t), new Point(1060, -120 + 420 * t),
                    new Point(1200, 135 - 90 * t), true, true);
            }
        }
        wave.Freeze();
        return wave;
    }

    private void DnsTiles_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.UniformGrid tiles)
            tiles.Columns = e.NewSize.Width >= 870 ? 6 : 3;
    }

    private bool _dnsCardReady;
    private bool _dnsCardLoading;
    /// <summary>Escolha feita no modo teste: só na memória (o modo teste não grava nada).</summary>
    private string? _testDnsChoice;

    private static readonly Dictionary<string, string> DnsNames = new(StringComparer.Ordinal)
    {
        ["cloudflare"] = "Cloudflare", ["google"] = "Google", ["opendns"] = "OpenDNS", ["quad9"] = "Quad9", ["adguard"] = "AdGuard",
    };

    private string? CurrentDnsChoice()
    {
        var choice = IsOptimizationTestMode ? _testDnsChoice : _settings.DnsProvider;
        return NexDnsOptimizationEngine.IsProvider(choice) ? choice : null;
    }

    /// <summary>Marca no cartão a escolha salva (uma vez, na primeira pintura da página).</summary>
    private void EnsureDnsCard()
    {
        if (_dnsCardReady || DnsAuto is null) return;
        _dnsCardReady = true;
        _dnsCardLoading = true;
        try
        {
            var choice = CurrentDnsChoice() ?? "";
            var options = ((Panel)DnsAuto.Parent).Children.OfType<RadioButton>();
            foreach (var option in options) option.IsChecked = (option.Tag as string ?? "") == choice;
        }
        finally { _dnsCardLoading = false; }
    }

    /// <summary>Clicar num provedor (pedido do dono, sem botão separado): guarda a escolha para a etapa 1 e aplica na hora.</summary>
    private void DnsOption_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string id }) return;
        DnsSelectedName.Text = DnsNames.GetValueOrDefault(id, "Automático");
        if (_dnsCardLoading) return;
        var previous = CurrentDnsChoice();
        if (AnySystemOperationInProgress || (!IsOptimizationTestMode && !RequireAdmin()))
        {
            SelectDnsOption(previous);
            return;
        }
        var choice = NexDnsOptimizationEngine.IsProvider(id) ? id : null;
        if (!SaveDnsChoice(choice)) { SelectDnsOption(previous); return; }
        ApplyDnsNow(choice, previous);
    }

    private bool SaveDnsChoice(string? choice)
    {
        if (IsOptimizationTestMode) { _testDnsChoice = choice; return true; }
        if (_settings.DnsProvider == choice) return true;
        var previous = _settings.DnsProvider;
        _settings.DnsProvider = choice;
        try { _settings.Save(); return true; }
        catch (Exception ex)
        {
            _settings.DnsProvider = previous;
            DnsNote.Text = "Escolha não salva: " + ex.Message;
            return false;
        }
    }

    /// <summary>Marca a opção sem disparar a aplicação (volta à escolha anterior quando o clique foi cancelado).</summary>
    private void SelectDnsOption(string? choice)
    {
        if (DnsAuto?.Parent is not Panel panel) return;
        _dnsCardLoading = true;
        try
        {
            foreach (var option in panel.Children.OfType<RadioButton>())
                option.IsChecked = (option.Tag as string ?? "") == (choice ?? "");
        }
        finally { _dnsCardLoading = false; }
    }

    private async void ApplyDnsNow(string? chosen, string? previous)
    {
        _dnsBusy = true;
        RefreshOptimizationPageState();
        DnsNote.Text = chosen is null ? "Medindo os 5 provedores…" : "Preparando…";
        try
        {
            var provider = await Task.Run(() => NexDnsOptimizationEngine.ChooseProvider(chosen, MeasureDnsProviders));
            if (provider is null)
            {
                DnsNote.Text = "Nenhum provedor respondeu. Nada foi alterado.";
                return;
            }
            var name = DnsNames[provider];
            var addresses = string.Join(" e ", NexDnsOptimizationEngine.GetProviderAddresses(provider)!);
            if (IsOptimizationTestMode)
            {
                var preview = new NexDnsOptimizationEngine(_dnsBackend, _dnsSnapshotStore, ChangeRecorder.Disabled)
                    .Apply(provider, confirmed: true, dryRun: true);
                DnsNote.Text = preview.Status == NexDnsRunStatus.DryRun
                    ? $"Modo teste: {name} ({addresses}) seria aplicado. Nada foi alterado."
                    : preview.Message;
                return;
            }

            var recorder = RequireJournal();
            if (!GlassDialog.Ask(this, "Aplicar DNS",
                    $"O DNS da rede passa para {name} ({addresses}). O atual é salvo antes e pode ser desfeito no Perfil.", "APLICAR"))
            {
                SaveDnsChoice(previous);
                SelectDnsOption(previous);
                DnsNote.Text = "Nada foi alterado.";
                return;
            }
            DnsNote.Text = $"Aplicando {name}…";
            var run = await Task.Run(() => new NexDnsOptimizationEngine(_dnsBackend, _dnsSnapshotStore, recorder)
                .Apply(provider, confirmed: true, dryRun: false));
            if (run.Status == NexDnsRunStatus.Applied)
            {
                await Task.Run(() => _dnsCacheEngine.Execute(confirmed: true, dryRun: false));
                DnsNote.Text = $"{name} aplicado. Pode ser desfeito no Perfil.";
            }
            else DnsNote.Text = "Não aplicado: " + run.Message;
        }
        catch (Exception ex)
        {
            DnsNote.Text = "Não aplicado: " + ex.Message;
        }
        finally
        {
            _dnsBusy = false;
            RefreshOptimizationPageState();
        }
    }

    /// <summary>Mediana de 3 pings ao primeiro endereço de cada provedor (null = não respondeu). Mesma régua da etapa 1.</summary>
    private static IReadOnlyDictionary<string, double?> MeasureDnsProviders()
    {
        var result = new Dictionary<string, double?>(StringComparer.Ordinal);
        using var ping = new Ping();
        foreach (var provider in NexDnsOptimizationEngine.ProviderIds)
        {
            var address = NexDnsOptimizationEngine.GetProviderAddresses(provider)?.FirstOrDefault();
            var times = new List<long>();
            for (var attempt = 0; address is not null && attempt < 3; attempt++)
            {
                try
                {
                    var reply = ping.Send(address, 1000);
                    if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
                }
                catch (PingException) { }
            }
            result[provider] = times.Count == 0 ? null : times.OrderBy(time => time).ElementAt(times.Count / 2);
        }
        return result;
    }

    // ---------------- Cartões das etapas ----------------

    // Cores dos cartões das etapas: seguem o tema (HIDRA) na hora de pintar.
    private static Brush CtaBlue => Frozen(new LinearGradientBrush(
        ThemeManager.Tint("#2563EB", ColorRole.Background), ThemeManager.Tint("#3B82F6", ColorRole.Background), 0));
    private static Brush CtaBlueSoft => ThemeManager.Brush("#5B8DEF", ColorRole.Background);
    private static Brush CtaMuted => ThemeManager.Brush("#EEF2F8", ColorRole.Background);
    private static Brush CtaMutedEdge => ThemeManager.Brush("#DCE3EE", ColorRole.Border);
    private static Brush CtaDone => ThemeManager.Brush("#ECFDF3", ColorRole.Background);
    private static Brush CtaDoneEdge => ThemeManager.Brush("#BBF7D0", ColorRole.Border);
    private static Brush PillWhite => ThemeManager.Brush("#FFFFFF", ColorRole.Background);
    private static Brush PillEdge => ThemeManager.Brush("#D9E2EF", ColorRole.Border);

    private static Brush Frozen(Brush brush) { brush.Freeze(); return brush; }

    /// <summary>Painel NEX × visão clássica, os dois cartões de etapa e o cartão de status.</summary>
    private void PaintStageCards(OptimizationPageState state, StageButtons buttons)
    {
        EnsureDnsCard();
        bool running = _runningStage is StageAction.Prepare or StageAction.Finish;
        bool panel = !_gameView && !running;
        OptPanel.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
        OptClassic.Visibility = panel ? Visibility.Collapsed : Visibility.Visible;
        OptClassicButtons.Visibility = _gameView ? Visibility.Visible : Visibility.Collapsed;

        bool retry = state.FinishFailedItems > 0 && buttons.Finish == StageButtonState.Available;
        var resume = state.Stage is OptimizationStage.Finish or OptimizationStage.AwaitingFirstRestart;
        var current = state.RestartPending ? StageButtonState.WaitingRestart : resume ? buttons.Finish : buttons.Prepare;
        PaintStageButton(BtnWorkflowPrepare, current);
        PaintStage(current, PrepPill, PrepPillIcon, PrepPillText, BtnWorkflowPrepare, PrepCtaIcon, PrepCtaText,
            retry ? "Tentar de novo" : resume ? "Continuar otimização" : "Otimizar", "Otimizando…", "Ico.Rocket");
        System.Windows.Automation.AutomationProperties.SetName(BtnWorkflowPrepare, PrepCtaText.Text);
        ActionHint.Text = state.RestartPending ? "Reinicie quando estiver pronto para continuar." :
            IsOptimizationTestMode ? "Simulação. Nenhuma alteração será feita no Windows." :
            retry ? "Confira as pendências antes de continuar." : "Ao concluir, o PC reinicia em 10 segundos. Você pode adiar.";
        bool busy = AnySystemOperationInProgress;
        if (DnsAuto?.Parent is UIElement options) options.IsEnabled = !busy;

        (OptStatusTitle.Text, OptStatusIcon.Data) =
            buttons.RunningAction != StageAction.None || busy ? ("Em andamento", (Geometry)FindResource("Ico.Activity")) :
            buttons.Prepare == StageButtonState.Available ? ("Pronto para começar", (Geometry)FindResource("Ico.Zap")) :
            buttons.Finish == StageButtonState.WaitingRestart ? ("Aguardando reinício", (Geometry)FindResource("Ico.Refresh")) :
            buttons.Finish == StageButtonState.Available ? ("Preparação salva", (Geometry)FindResource("Ico.Rocket")) :
            buttons.Prepare == StageButtonState.Done && buttons.Finish == StageButtonState.Done
                ? ("Otimização concluída", (Geometry)FindResource("Ico.CheckCircle"))
                : ("Bloqueado", (Geometry)FindResource("Ico.Lock"));
        OptStatusLine.Text = WorkflowStatus.Text.Length > 0 ? WorkflowStatus.Text : DefaultStatusLine(buttons);
    }

    private static string DefaultStatusLine(StageButtons buttons) =>
        buttons.Prepare == StageButtonState.Available ? "O HIDRA executa as duas etapas em sequência." :
        buttons.Finish == StageButtonState.Available ? "Clique em Otimizar tudo para concluir." :
        buttons.Prepare == StageButtonState.Done && buttons.Finish == StageButtonState.Done ? "Clique em Modo de Jogo, no menu ao lado." :
        "";

    private void PaintStage(StageButtonState state, Border pill, LineIcon pillIcon, TextBlock pillText,
        Button cta, LineIcon ctaIcon, TextBlock ctaText, string label, string runningLabel, string icon)
    {
        Brush violet = Res("Violet"), ok = Res("Ok"), muted = Res("Muted");
        (string pillLabel, string pillGeometry, Brush pillFg, Brush pillBg, Brush pillBorder) = state switch
        {
            StageButtonState.Available => ("Pronto", "Ico.Zap", violet, PillWhite, PillEdge),
            StageButtonState.Running => ("Em andamento", "Ico.Activity", violet, PillWhite, PillEdge),
            StageButtonState.Done => ("Concluído", "Ico.Check", ok, CtaDone, CtaDoneEdge),
            StageButtonState.WaitingRestart => ("Reinicie o PC", "Ico.Refresh", muted, PillWhite, PillEdge),
            _ => ("Bloqueado", "Ico.Lock", muted, PillWhite, PillEdge),
        };
        pillText.Text = pillLabel;
        pillText.Foreground = pillFg;
        pillIcon.Data = (Geometry)FindResource(pillGeometry);
        pillIcon.Foreground = pillFg;
        pill.Background = pillBg;
        pill.BorderBrush = pillBorder;

        (string text, string geometry, Brush fg, Brush bg, Brush edge) = state switch
        {
            StageButtonState.Available => (label, icon, Frozen(new SolidColorBrush(Color.FromRgb(4, 32, 28))),
                Frozen(new LinearGradientBrush(Color.FromRgb(60, 244, 183), Color.FromRgb(22, 213, 167), 0)), Brushes.Transparent),
            StageButtonState.Running => (runningLabel, "Ico.Activity", Brushes.White, CtaBlueSoft, CtaBlueSoft),
            StageButtonState.Done => ("Concluído", "Ico.Check", ok, CtaDone, CtaDoneEdge),
            StageButtonState.WaitingRestart => ("Aguardando reinício", "Ico.Lock", muted, CtaMuted, CtaMutedEdge),
            _ => ("Bloqueado", "Ico.Lock", muted, CtaMuted, CtaMutedEdge),
        };
        ctaText.Text = text;
        ctaText.Foreground = fg;
        ctaIcon.Data = (Geometry)FindResource(geometry);
        ctaIcon.Foreground = fg;
        cta.Background = bg;
        cta.BorderBrush = edge;
        cta.Cursor = state == StageButtonState.Available ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
    }
}
