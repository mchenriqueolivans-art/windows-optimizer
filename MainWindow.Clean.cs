using System.ComponentModel;
using System.IO;
using System.Windows;

namespace ResetExplode;

public partial class MainWindow
{
    public sealed class CleanCandidateRow : INotifyPropertyChanged
    {
        private bool _selected;
        public NexCleanCandidate Candidate { get; }
        public string Name => Candidate.Name;
        public string Location => Candidate.LocationId switch
        {
            "user-temp" => "TEMP do usuário",
            "directx-cache" => "Cache DirectX",
            "nvidia-dx-cache" => "Cache NVIDIA DirectX",
            "nvidia-gl-cache" => "Cache NVIDIA OpenGL",
            _ => Candidate.LocationId,
        };
        public string Size => FormatBytes(Candidate.Bytes);
        public string Modified => Candidate.LastWriteTimeUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
        public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); } }
        public event PropertyChangedEventHandler? PropertyChanged;

        public CleanCandidateRow(NexCleanCandidate candidate) => Candidate = candidate;
    }

    public sealed record CleanSnapshotRow(string SnapshotId, DateTimeOffset CreatedAtUtc, int FilesAvailableToRestore, long BytesAvailableToRestore)
    {
        public string Label => $"{CreatedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm} · {FilesAvailableToRestore} arquivo(s) · {FormatBytes(BytesAvailableToRestore)}";
    }

    private readonly NexCleanQuarantineEngine _cleanEngine = new(Path.Combine(AppSettings.Folder, "quarantine", "clean"));
    private NexCleanScan? _cleanScan;
    private bool _cleanBusy;

    private async void CleanScan_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        _cleanBusy = true;
        RefreshWorkflow();
        CleanStatus.Text = "Lendo apenas as pastas permitidas…";
        try
        {
            _cleanScan = await Task.Run(() => _cleanEngine.Scan(DateTimeOffset.UtcNow));
            CleanCandidates.ItemsSource = _cleanScan.Candidates.Select(candidate => new CleanCandidateRow(candidate)).ToArray();
            RefreshCleanSnapshots();
            var bytes = FormatBytes(_cleanScan.TotalBytes);
            CleanStatus.Text = _cleanScan.Candidates.Count == 0
                ? "Nenhum arquivo antigo elegível foi encontrado. Nenhum arquivo foi alterado."
                : $"{_cleanScan.Candidates.Count} arquivo(s) · {bytes} elegíveis. Nada foi movido nesta leitura.";
            if (_cleanScan.Warnings.Count > 0) CleanStatus.Text += $" { _cleanScan.Warnings.Count } aviso(s) de leitura.";
        }
        catch (Exception ex)
        {
            CleanStatus.Text = "Não foi possível ler as pastas temporárias: " + ex.Message;
        }
        finally
        {
            _cleanBusy = false;
            RefreshWorkflow();
        }
    }

    private async void CleanQuarantine_Click(object sender, RoutedEventArgs e)
    {
        if (IsOptimizationTestMode)
        {
            CleanStatus.Text = "Modo Teste ativo: mover arquivos está bloqueado.";
            return;
        }
        if (AnySystemOperationInProgress || _cleanScan is null) return;

        var selectedRows = (CleanCandidates.ItemsSource as IEnumerable<CleanCandidateRow> ?? Array.Empty<CleanCandidateRow>())
            .Where(row => row.Selected).ToArray();
        if (selectedRows.Length == 0)
        {
            CleanStatus.Text = "Marque ao menos um arquivo para continuar.";
            return;
        }

        var total = FormatBytes(selectedRows.Sum(row => row.Candidate.Bytes));
        if (MessageBox.Show(this,
                $"Mover {selectedRows.Length} arquivo(s) ({total}) para a quarentena local?\n\nOs arquivos não serão apagados e poderão ser restaurados pelo snapshot.",
                "Confirmar quarentena", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        _cleanBusy = true;
        RefreshWorkflow();
        try
        {
            var run = await Task.Run(() => _cleanEngine.Quarantine(
                _cleanScan, selectedRows.Select(row => row.Candidate.Id).ToArray(), confirmed: true, dryRun: false, DateTimeOffset.UtcNow));
            var moved = run.Actions.Count(action => action.Status == NexCleanActionStatus.Quarantined);
            var failed = run.Actions.Count(action => action.Status == NexCleanActionStatus.Failed);
            CleanStatus.Text = moved > 0
                ? $"{moved} arquivo(s) enviados à quarentena. Snapshot: {run.SnapshotId}." + (failed > 0 ? $" {failed} falha(s); consulte os arquivos selecionados novamente." : "")
                : "Nenhum arquivo foi movido. " + string.Join(" ", run.Actions.Select(action => action.Message).Distinct());
            RefreshCleanSnapshots(run.SnapshotId);
            _cleanScan = null;
            CleanCandidates.ItemsSource = null;
        }
        catch (Exception ex)
        {
            CleanStatus.Text = "A quarentena não foi concluída: " + ex.Message;
        }
        finally
        {
            _cleanBusy = false;
            RefreshWorkflow();
        }
    }

    private async void CleanRestore_Click(object sender, RoutedEventArgs e)
    {
        if (IsOptimizationTestMode)
        {
            CleanStatus.Text = "Modo Teste ativo: restauração de arquivos está bloqueada.";
            return;
        }
        if (AnySystemOperationInProgress || CleanSnapshotPicker.SelectedItem is not CleanSnapshotRow snapshot || snapshot.FilesAvailableToRestore == 0) return;
        if (MessageBox.Show(this,
                $"Restaurar {snapshot.FilesAvailableToRestore} arquivo(s) do snapshot {snapshot.CreatedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}?\n\nArquivos existentes no caminho original nunca serão sobrescritos.",
                "Confirmar restauração", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _cleanBusy = true;
        RefreshWorkflow();
        try
        {
            var run = await Task.Run(() => _cleanEngine.Restore(snapshot.SnapshotId, confirmed: true, DateTimeOffset.UtcNow));
            var restored = run.Actions.Count(action => action.Status == NexCleanActionStatus.Restored);
            var failed = run.Actions.Count(action => action.Status == NexCleanActionStatus.Failed);
            CleanStatus.Text = $"{restored} arquivo(s) restaurados." + (failed > 0 ? $" {failed} falha(s); nenhum destino ocupado foi sobrescrito." : "");
            RefreshCleanSnapshots(snapshot.SnapshotId);
        }
        catch (Exception ex)
        {
            CleanStatus.Text = "A restauração não foi concluída: " + ex.Message;
        }
        finally
        {
            _cleanBusy = false;
            RefreshWorkflow();
        }
    }

    private void RefreshCleanSnapshots(string? preferredId = null)
    {
        var rows = _cleanEngine.ListSnapshots().Select(snapshot => new CleanSnapshotRow(
            snapshot.SnapshotId, snapshot.CreatedAtUtc, snapshot.FilesAvailableToRestore, snapshot.BytesAvailableToRestore)).ToArray();
        CleanSnapshotPicker.ItemsSource = rows;
        CleanSnapshotPicker.SelectedItem = rows.FirstOrDefault(row => row.SnapshotId == preferredId) ?? rows.FirstOrDefault(row => row.FilesAvailableToRestore > 0);
        RefreshCleanControls();
    }

    private void CleanSnapshotPicker_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => RefreshCleanControls();

    private void RefreshCleanControls()
    {
        if (BtnCleanScan is null) return;
        bool operationIdle = !AnySystemOperationInProgress;
        BtnCleanScan.IsEnabled = operationIdle;
        BtnCleanQuarantine.IsEnabled = operationIdle && !IsOptimizationTestMode;
        BtnCleanRestore.IsEnabled = operationIdle && !IsOptimizationTestMode &&
            CleanSnapshotPicker.SelectedItem is CleanSnapshotRow { FilesAvailableToRestore: > 0 };
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = Math.Max(0, bytes);
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.##} {units[unit]}";
    }
}
