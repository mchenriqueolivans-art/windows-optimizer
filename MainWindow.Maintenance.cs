using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// Manutenção Programada (pedido do dono, 3 Dez 2026, a partir do item do NEX, "mais organizado e prático, para leigo"):
/// 1) QUANDO (frequência, dia, horário), 2) O QUE FAZER (três tarefas com explicação).
/// Um relógio de 1 minuto confere <see cref="MaintenanceRules.IsDue"/>; o app abre com o Windows na bandeja
/// (<see cref="AutoStart"/>) para o horário valer. Cada resultado é medido na hora; nada é estimado.
/// </summary>
public partial class MainWindow
{
    private DispatcherTimer? _mtTimer;
    private bool _mtRunning;
    private bool _mtPainting;

    private MaintenanceSettings Mt => _settings.Maintenance;
    private bool _openGameOnLoad;
    private bool WaitingForGameBoot => _settings.OptimizationWorkflow is { OpenAfterRestart: true, UnifiedRun: true } cycle &&
        cycle.HasGameAccess(DateTimeOffset.UtcNow);

    /// <summary>Aberto com --tray: fica só no ícone perto do relógio (sem bandeja, a janela abre normal).</summary>
    public bool StartsInTray
    {
        get
        {
            if (_tray is null || _openGameOnLoad) return false;
            ShowInTaskbar = false;
            return true;
        }
    }

    private sealed record MtTaskRow(MaintenanceTask Task, string Title, string Explain, Geometry Icon, bool On);

    /// <summary>Chamado no fim do construtor: liga o relógio e garante a abertura com o Windows se a manutenção está ligada.</summary>
    private void StartMaintenanceScheduler()
    {
        if (Mt.Enabled && Mt.ChosenTasks().Count == 0) Mt.Enabled = false;
        if (App.StartInOptimizationTestMode) return; // modo de teste: nunca roda sozinho
        if (WaitingForGameBoot && _settings.LoadFailure == null)
        {
            var cycle = _settings.OptimizationWorkflow;
            _openGameOnLoad = cycle.ShouldOpenGamePage(ReadWorkflowBoot(), DateTimeOffset.UtcNow);
            if (_openGameOnLoad)
            {
                _settings.OptimizationWorkflow = cycle with { OpenAfterRestart = false };
                try { _settings.Save(); }
                catch (Exception ex) { LogWorkflowError("Abertura após reiniciar", ex); }
            }
        }
        AutoStart.Sync(Mt.Enabled || WaitingForGameBoot); // cria ou apaga a tarefa de logon e tira a entrada antiga da chave Run
        _mtTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _mtTimer.Tick += (_, _) =>
        {
            CheckMaintenanceDue();
            SyncBackgroundMode(); // uma etapa que terminou com a janela escondida: volta ao modo leve
        };
        _mtTimer.Start();
    }

    private bool _mtCheckingGame;

    /// <summary>
    /// Dono (14 Dez 2026): a manutenção automática nunca roda por cima de jogo. Na hora marcada, se houver jogo aberto ou
    /// algo em tela cheia, ela espera; o relógio de 1 minuto confere de novo e ela roda quando o jogo fechar.
    /// </summary>
    private async void CheckMaintenanceDue()
    {
        if (_mtRunning || _mtCheckingGame || AnySystemOperationInProgress || IsOptimizationTestMode) return;
        if (!MaintenanceRules.IsDue(Mt, DateTime.Now)) return;
        _mtCheckingGame = true;
        try
        {
            var fullScreen = GameOrFullScreenRunning();
            var game = fullScreen ? null : await Task.Run(DetectRunningGameName);
            if (MaintenanceRules.WaitForGame(fullScreen, game)) return;
        }
        catch (Exception) { return; } // sem conseguir conferir, não arrisca: tenta no próximo minuto
        finally { _mtCheckingGame = false; }
        // A conferência levou alguns segundos: a pessoa pode ter desligado a manutenção ou começado outra coisa.
        if (_mtRunning || AnySystemOperationInProgress || IsOptimizationTestMode || !MaintenanceRules.IsDue(Mt, DateTime.Now)) return;
        _ = RunMaintenanceAsync(automatic: true);
    }

    /// <summary>Nome do jogo aberto agora (biblioteca + nomes conhecidos, só com janela e fora dos "fecháveis"), ou nulo. Só leitura.</summary>
    private string? DetectRunningGameName()
    {
        List<LibGame> library;
        try { library = GameLibrary.Scan(CustomGamesForScan()); }
        catch (Exception) { library = new(); }
        return RunningGameDetector.Candidates(new WindowsProcessSource().Snapshot(), library.Select(g => g.ToIdentity()).ToList(),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows)).FirstOrDefault(MaintenanceRules.CountsAsGame)?.Name;
    }

    // ---------------- Tela ----------------

    private void PaintMaintenance()
    {
        _mtPainting = true;
        try
        {
            var now = DateTime.Now;
            MtEnabled.IsChecked = Mt.Enabled;
            MtFreqDaily.IsChecked = Mt.Frequency == MaintenanceFrequency.Daily;
            MtFreqWeekly.IsChecked = Mt.Frequency == MaintenanceFrequency.Weekly;
            MtFreqMonthly.IsChecked = Mt.Frequency == MaintenanceFrequency.Monthly;
            MtFreqTenDays.IsChecked = Mt.Frequency == MaintenanceFrequency.TenDays;
            MtHourMorning.IsChecked = Mt.Hour == MaintenanceSettings.Morning;
            MtHourAfternoon.IsChecked = Mt.Hour == MaintenanceSettings.Afternoon;
            MtHourNight.IsChecked = Mt.Hour == MaintenanceSettings.Night;

            if (MtDays.Children.Count == 0)
            {
                // Semana começando na segunda, como no calendário brasileiro do dia a dia.
                foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
                             DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
                {
                    var chip = new RadioButton
                    {
                        Content = MaintenanceRules.DayShortName(day), GroupName = "MtDay", Tag = day,
                        Style = (Style)MtDays.FindResource("MtChoice"),
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                    };
                    System.Windows.Automation.AutomationProperties.SetName(chip, MaintenanceRules.DayName(day));
                    chip.Checked += MtDay_Checked;
                    MtDays.Children.Add(chip);
                }
            }
            foreach (RadioButton chip in MtDays.Children) chip.IsChecked = (DayOfWeek)chip.Tag == Mt.Day;
            MtDayBlock.Visibility = Mt.Frequency == MaintenanceFrequency.Weekly ? Visibility.Visible : Visibility.Collapsed;
            MtMonthNote.Visibility = Mt.Frequency == MaintenanceFrequency.Monthly ? Visibility.Visible : Visibility.Collapsed;
            MtTenDaysNote.Visibility = Mt.Frequency == MaintenanceFrequency.TenDays ? Visibility.Visible : Visibility.Collapsed;

            MtTasks.ItemsSource = MaintenanceRules.Catalog.Select(info => new MtTaskRow(info.Task, info.Title, info.Explain,
                (Geometry)FindResource(info.Icon), Mt.IsOn(info.Task))).ToList();

            int count = Mt.ChosenTasks().Count;
            string tasks = count == 0 ? "nenhuma tarefa escolhida" : count == 1 ? "1 tarefa" : $"{count} tarefas";
            if (Mt.Enabled && count > 0)
            {
                bool late = MaintenanceRules.IsDue(Mt, now);
                MtNext.Text = late ? "Em breve" : MaintenanceRules.WhenText(MaintenanceRules.NextSlot(Mt, now), now);
                MtSchedule.Text = MaintenanceRules.ScheduleText(Mt) + "  ·  " + tasks;
                MtHeroWash.Background = Res("VioletWash");
                MtHeroIcon.Foreground = Res("Violet");
            }
            else
            {
                MtNext.Text = "Desligada";
                MtSchedule.Text = count == 0 ? "Escolha pelo menos uma tarefa." : MaintenanceRules.ScheduleText(Mt) + "  ·  " + tasks;
                MtHeroWash.Background = Res("GlassWell");
                MtHeroIcon.Foreground = Res("Muted");
            }

            if (!_mtRunning)
            {
                bool needsApp = Mt.Enabled && !AutoStart.IsRegistered() && AutoStart.InstalledLauncher() is null;
                MtStatusBox.Visibility = needsApp ? Visibility.Visible : Visibility.Collapsed;
                MtStatus.Text = needsApp ? "Mantenha o HIDRA aberto. Esta cópia não inicia com o Windows." : "";
                MtStatusIcon.Data = (Geometry)FindResource("Ico.Info");
            }
        }
        finally { _mtPainting = false; }
    }

    // ---------------- Escolhas ----------------

    private void MtEnabled_Click(object sender, RoutedEventArgs e)
    {
        bool on = MtEnabled.IsChecked == true;
        if (on && Mt.ChosenTasks().Count == 0)
        {
            MtEnabled.IsChecked = false;
            GlassDialog.Tell(this, "Escolha o que fazer", "Ligue ao menos uma tarefa em \"O que fazer\" antes de ligar a manutenção automática.");
            return;
        }
        Mt.Enabled = on;
        if (on) Mt.EnabledAt = DateTime.Now;
        string? autoStartProblem = IsOptimizationTestMode ? null : AutoStart.Set(on || WaitingForGameBoot);
        SaveMaintenance();
        PaintMaintenance();
        if (on)
            Toast("Manutenção ligada", MaintenanceRules.ScheduleText(Mt) +
                (autoStartProblem is null ? ". O HIDRA abre com o Windows, escondido perto do relógio." : ". " + Loc.T(autoStartProblem)), "");
    }

    private void MtFreq_Checked(object sender, RoutedEventArgs e)
    {
        if (_mtPainting || sender is not FrameworkElement { Tag: string tag }) return;
        Mt.Frequency = Enum.Parse<MaintenanceFrequency>(tag);
        ScheduleChanged();
    }

    private void MtDay_Checked(object sender, RoutedEventArgs e)
    {
        if (_mtPainting || sender is not FrameworkElement { Tag: DayOfWeek day }) return;
        Mt.Day = day;
        ScheduleChanged();
    }

    private void MtHour_Checked(object sender, RoutedEventArgs e)
    {
        if (_mtPainting || sender is not FrameworkElement { Tag: string tag }) return;
        Mt.Hour = int.Parse(tag);
        ScheduleChanged();
    }

    /// <summary>Mudou o horário: conta a partir de agora (não dispara na hora por um horário que já passou hoje).</summary>
    private void ScheduleChanged()
    {
        if (Mt.Enabled) Mt.EnabledAt = DateTime.Now;
        SaveMaintenance();
        PaintMaintenance();
    }

    private void MtTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: MaintenanceTask task } box) return;
        Mt.Set(task, box.IsChecked == true);
        // Sem nenhuma tarefa não há o que agendar: desliga junto, para a tela não mentir "ligada".
        if (Mt.Enabled && Mt.ChosenTasks().Count == 0)
        {
            Mt.Enabled = false;
            if (!IsOptimizationTestMode) AutoStart.Set(WaitingForGameBoot);
        }
        SaveMaintenance();
        PaintMaintenance();
    }

    private void SaveMaintenance()
    {
        if (IsOptimizationTestMode) return; // modo de teste: nada é gravado
        try { _settings.Save(); }
        catch (Exception ex) { Toast("Configurações", "Não deu para salvar a manutenção: " + ex.Message, ""); }
    }

    // ---------------- Execução ----------------

    private async Task RunMaintenanceAsync(bool automatic)
    {
        var tasks = Mt.ChosenTasks();
        if (tasks.Count == 0 || _mtRunning) return;
        _mtRunning = true;
        SyncBackgroundMode(); // a manutenção roda em velocidade normal, mesmo com a janela na bandeja
        var run = new MaintenanceRunRecord { At = DateTime.Now, Automatic = automatic };
        try
        {
            for (int i = 0; i < tasks.Count; i++)
            {
                var info = MaintenanceRules.Info(tasks[i]);

                MtStatusBox.Visibility = Visibility.Visible;
                MtStatusIcon.Data = (Geometry)FindResource(info.Icon);
                MtStatusIcon.Foreground = Res("Violet");
                MtStatus.Text = $"Fazendo agora ({i + 1} de {tasks.Count}): {info.Title}…";
                MaintenanceStepRecord step;
                try { step = await Task.Run(() => RunMaintenanceTask(tasks[i])); }
                catch (Exception ex) { step = new MaintenanceStepRecord { Task = tasks[i], Ok = false, Text = info.Title + ": não deu (" + ex.Message + ")" }; }
                run.Steps.Add(step);
            }
        }
        finally
        {
            _mtRunning = false;
            SyncBackgroundMode();
            Mt.Record(run);
            SaveMaintenance();
            PaintMaintenance();
        }

        var title = run.Steps.All(step => step.Ok) ? "Manutenção feita" : "Manutenção feita com avisos";
        var body = MaintenanceRules.Summary(run);
        if (automatic && !IsVisible)
        {
            try { _tray?.ShowBalloon(title, body); }
            catch (Exception) { /* sem balão: o histórico já guardou */ }
        }
        else Toast(title, body, "");
    }

    /// <summary>Uma tarefa, fora da tela. O texto devolvido é o que aconteceu de verdade.</summary>
    private MaintenanceStepRecord RunMaintenanceTask(MaintenanceTask task)
    {
        var step = new MaintenanceStepRecord { Task = task };
        switch (task)
        {
            case MaintenanceTask.CleanTemp:
            {
                var now = DateTimeOffset.UtcNow;
                var scan = _cleanEngine.Scan(now);
                if (scan.Candidates.Count == 0)
                {
                    step.Ok = true;
                    step.Text = "Temporários: já estava limpo";
                    break;
                }
                // Sem administrador, apaga só a Temp da própria conta (o único lugar que este motor limpa).
                var result = _cleanEngine.DeleteTemporary(scan, scan.Candidates.Select(c => c.Id).ToArray(), confirmed: true,
                    dryRun: false, now, ownAccountOnly: !SensorMonitor.IsElevated);
                var deleted = result.Actions.Where(a => a.Status == NexCleanActionStatus.Deleted).Select(a => a.CandidateId)
                    .ToHashSet(StringComparer.Ordinal);
                step.Bytes = scan.Candidates.Where(c => deleted.Contains(c.Id)).Sum(c => c.Bytes);
                int left = result.Actions.Count(a => a.Status is NexCleanActionStatus.Failed or NexCleanActionStatus.Skipped);
                // Recusado por inteiro antes de começar (ex.: modo de teste): mostra o motivo, não "em uso".
                bool refused = result.SnapshotId is null && result.Actions.Count > 0 &&
                               result.Actions.All(a => a.Status == NexCleanActionStatus.Failed);
                step.Ok = deleted.Count > 0 || left == 0;
                step.Text = refused
                    ? "Temporários: " + result.Actions[0].Message
                    : deleted.Count == 0
                        ? $"Temporários: nada apagado ({left} em uso)"
                        : $"Temporários: {deleted.Count:N0} apagados ({MaintenanceRules.FormatBytes(step.Bytes)})" + (left > 0 ? $", {left} em uso ficaram" : "");
                break;
            }
            case MaintenanceTask.FlushDns:
            {
                var result = _dnsCacheEngine.Execute(confirmed: true, dryRun: false, testModeEnabled: false);
                step.Ok = result.Status == NexDnsCacheRunStatus.Flushed;
                step.Text = step.Ok ? "Internet: cache de DNS renovado" : "Internet: " + result.Message;
                break;
            }
            case MaintenanceTask.HealthCheck:
            {
                var findings = PcDiagnosticsCollector.Collect();
                DiagnosticsCache.Save(new DiagnosticsCache { SavedAt = DateTimeOffset.UtcNow, Key = _pcKey, Findings = findings.ToList() });
                int attention = findings.Count(f => f.Severity != DiagnosticSeverity.Good);
                step.Ok = true;
                step.Text = attention == 0 ? "Saúde: tudo em ordem"
                    : $"Saúde: {attention} {(attention == 1 ? "ponto" : "pontos")} de atenção (veja em Diagnóstico)";
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(task));
        }
        return step;
    }
}
