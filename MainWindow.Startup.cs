using System.Windows;
using System.Windows.Controls;

namespace ResetExplode;

/// <summary>
/// Aba RESET FERRAMENTAS · Inicialização: programas que abrem junto com o Windows.
/// Só o liga/desliga (pedido do dono): desativar já impede o programa de iniciar e é reversível (religar). Sem
/// "Remover" — evita apagar a entrada e todo o mecanismo de backup/restaurar que isso exigia. O motor de remoção
/// (<see cref="StartupManager"/>/<see cref="StartupRemoval"/>) continua no código, só não é mais exposto na tela.
/// </summary>
public partial class MainWindow
{
    private void ScanStartup()
    {
        List<StartupEntry> list;
        try { list = StartupManager.List(); }
        catch (Exception ex) { StartupResult.Text = $"Não foi possível listar: {ex.Message}"; return; }

        StartupList.ItemsSource = list;
        int on = list.Count(e => e.Enabled);
        StartupSummary.Text = list.Count == 0 ? "NENHUM PROGRAMA NA INICIALIZAÇÃO"
                            : $"{list.Count} PROGRAMAS · {on} ATIVADOS · {list.Count - on} DESATIVADOS";
    }

    private void BtnStartupScan_Click(object sender, RoutedEventArgs e)
    {
        StartupResult.Text = "";
        ScanStartup();
    }

    private void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: StartupEntry item } box) return;
        bool turnOn = box.IsChecked == true;
        if (item.Machine && !RequireAdmin()) { box.IsChecked = item.Enabled; return; }
        try
        {
            StartupManager.SetEnabled(item, turnOn);
            StartupResult.Text = $"{item.Name}: {(turnOn ? "ativado" : "desativado")}. Vale na próxima inicialização do Windows.";
        }
        catch (Exception ex) { StartupResult.Text = $"{item.Name}: falhou ({ex.Message})."; }
        ScanStartup();
    }
}
