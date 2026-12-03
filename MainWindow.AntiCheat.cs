using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Página Anti-Cheat (pedido do dono, 3 Dez 2026, a partir da tela do NEX): lê o PC fora da UI (<see cref="AntiCheatCollector"/>),
/// mostra nota, estado, o que o Hermes diz e cada item. "Como resolver" usa o mesmo painel central do Diagnóstico.
/// Só leitura: nada é ligado nem alterado pelo app.
/// </summary>
public partial class MainWindow
{
    private bool _acStarted;

    private sealed record AcRow(string Title, string Status, string Detail, Brush Accent, Brush Wash, Geometry Icon,
        string ActionText, Visibility ActionVisibility, AntiCheatItem Item);

    private void EnsureAntiCheat()
    {
        if (_acStarted) return;
        _acStarted = true;
        RefreshAntiCheat();
    }

    private void AcRefresh_Click(object sender, RoutedEventArgs e) => RefreshAntiCheat();

    private async void RefreshAntiCheat()
    {
        AcRefresh.IsEnabled = false;
        AcWhen.Text = "Analisando…";
        AntiCheatReport? report = null;
        try { report = await Task.Run(AntiCheatCollector.Read); }
        catch (Exception ex) { AcSummary.Text = "Não deu para ler o PC agora: " + ex.Message; }
        finally { AcRefresh.IsEnabled = true; }
        AcWhen.Text = $"Lido hoje às {DateTime.Now:HH:mm}";
        if (report is null) return;

        var (accent, wash) = report.Status switch
        {
            "Pronto" => (Res("Ok"), Res("OkWash")),
            "Pode melhorar" => (Res("Warn"), Res("WarnWash")),
            "Pode bloquear jogos" => (Res("Danger"), Res("DangerWash")),
            _ => (Res("Muted"), Res("VioletWash")),
        };
        AcStatusText.Text = report.Status;
        AcStatusText.Foreground = accent;
        AcStatusPill.Background = wash;
        AcIcon.Foreground = accent;
        AcIconWash.Background = wash;
        AcIcon.Data = (Geometry)FindResource(report.Status == "Pronto" ? "Ico.ShieldCheck" : "Ico.Lock");
        AcScore.Text = report.Score?.ToString() ?? "—";
        int score = report.Score ?? 0;
        AcBarDone.Width = new GridLength(score, GridUnitType.Star);
        AcBarLeft.Width = new GridLength(100 - score, GridUnitType.Star);
        AcBarFill.Background = accent;
        AcSummary.Text = report.Summary;

        AcSystemList.ItemsSource = report.System.Select(ToRow).ToList();
        AcGamesList.ItemsSource = report.Games.Select(ToRow).ToList();
    }

    private AcRow ToRow(AntiCheatItem item)
    {
        var (accent, wash, icon) = item.Level switch
        {
            AntiCheatLevel.Ok => (Res("Ok"), Res("OkWash"), "Ico.CheckCircle"),
            AntiCheatLevel.Warning => (Res("Warn"), Res("WarnWash"), "Ico.Alert"),
            AntiCheatLevel.Blocking => (Res("Danger"), Res("DangerWash"), "Ico.AlertOctagon"),
            _ => (Res("Muted"), Res("VioletWash"), "Ico.Info"),
        };
        bool action = item.HowTo is not null;
        var text = item.Level == AntiCheatLevel.Info ? "COMO LIGAR" : "COMO RESOLVER";
        return new AcRow(item.Label, item.Status, item.Detail, accent, wash, (Geometry)FindResource(icon),
            text, action ? Visibility.Visible : Visibility.Collapsed, item);
    }

    private void AcAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is AcRow row) ShowHowTo(AntiCheatRules.ToFinding(row.Item));
    }
}
