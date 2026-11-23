using System.Windows;
using System.Windows.Controls;

namespace ResetExplode;

/// <summary>Aba RESET FERRAMENTAS · Inicialização: programas que abrem junto com o Windows.</summary>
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
        BtnStartupRestore.IsEnabled = _settings.StartupRemoved.Count > 0;
        BtnStartupRestore.Content = _settings.StartupRemoved.Count > 0
            ? $"RESTAURAR REMOVIDOS ({_settings.StartupRemoved.Count})" : "RESTAURAR REMOVIDOS";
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

    private void StartupRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: StartupEntry item }) return;
        if (item.Machine && !RequireAdmin()) return;
        if (!GlassDialog.Ask(this, $"Remover {item.Name}?",
                "Continua instalado; só deixa de abrir com o Windows. Volta em Restaurar removidos.", "REMOVER")) return;
        // O backup é gravado antes de remover: sem gravar, nada sai da inicialização.
        var provisional = new StartupBackup
        {
            Kind = item.Kind, Machine = item.Machine, Name = item.Name,
            Command = item.Kind == "Folder" ? null : item.Command,
            Original = item.Kind == "Folder" ? item.FilePath : null,
        };
        var removedNow = false;
        try
        {
            StartupRemoval.Run(_settings.StartupRemoved, provisional, () =>
            {
                var backup = StartupManager.Remove(item);
                removedNow = true;
                return backup;
            }, _settings.Save);
            StartupResult.Text = $"{item.Name} removido da inicialização.";
        }
        catch (Exception ex)
        {
            // Removido, mas a última gravação falhou: o backup segue na memória e vai na próxima gravação.
            StartupResult.Text = removedNow
                ? $"{item.Name} removido; o backup não pôde ser gravado agora ({ex.Message})."
                : $"{item.Name}: não foi possível remover ({ex.Message}).";
        }
        ScanStartup();
    }

    /// <summary>
    /// Atalho da pasta Inicializar cujo backup ficou só com o provisório (o app fechou entre remover e gravar):
    /// a cópia é a mais recente com o mesmo nome na pasta de backup.
    /// </summary>
    private static void ResolveFolderBackup(StartupBackup backup)
    {
        if (backup.Kind != "Folder" || backup.Backup is not null || backup.Original is null) return;
        try
        {
            var name = System.IO.Path.GetFileName(backup.Original);
            backup.Backup = System.IO.Directory.Exists(StartupManager.BackupFolder)
                ? System.IO.Directory.GetFiles(StartupManager.BackupFolder, "*-" + name).OrderByDescending(path => path, StringComparer.Ordinal).FirstOrDefault()
                : null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    private void BtnStartupRestore_Click(object sender, RoutedEventArgs e)
    {
        var removed = _settings.StartupRemoved;
        if (removed.Count == 0) return;
        if (removed.Any(b => b.Machine) && !RequireAdmin()) return;
        string names = string.Join(" · ", removed.Take(12).Select(b => b.Name))
                       + (removed.Count > 12 ? $" e mais {removed.Count - 12}" : "");
        if (!GlassDialog.Ask(this, $"Restaurar {removed.Count} na inicialização?", names, "RESTAURAR")) return;

        var failed = new List<string>();
        foreach (var b in removed.ToList())
        {
            try
            {
                ResolveFolderBackup(b);
                StartupManager.Restore(b);
                removed.Remove(b);
            }
            catch (Exception ex) { failed.Add($"{b.Name} ({ex.Message})"); }
        }
        string? saveFailure = null;
        try { _settings.Save(); }
        catch (Exception ex) { saveFailure = ex.Message; }
        StartupResult.Text = (failed.Count == 0 ? "Programas restaurados." : $"Não restaurados: {string.Join("; ", failed)}")
                             + (saveFailure is null ? "" : $" A lista não pôde ser gravada ({saveFailure}).");
        ScanStartup();
    }
}
