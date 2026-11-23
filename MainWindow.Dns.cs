using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ResetExplode;

public partial class MainWindow
{
    private readonly WindowsNexDnsBackend _dnsBackend = new();
    private readonly OptimizationRunSnapshotStore _dnsSnapshotStore =
        new(Path.Combine(AppSettings.Folder, "dns-snapshots"));
    private readonly NexDnsCacheEngine _dnsCacheEngine = new(new WindowsNexDnsCacheBackend());
    private bool _dnsBusy;

    private async void ApplyDns_Click(object sender, RoutedEventArgs e)
    {
        if (IsOptimizationTestMode)
        {
            DnsStatus.Text = "Modo Teste ativo: mudanças de DNS estão bloqueadas.";
            return;
        }
        if (AnySystemOperationInProgress || DnsProviderPicker.SelectedItem is not ComboBoxItem choice || choice.Tag is not string providerId) return;
        var servers = NexDnsOptimizationEngine.GetProviderAddresses(providerId);
        if (servers is null) return;

        _dnsBusy = true;
        RefreshWorkflow();
        try
        {
            var adapters = await Task.Run(_dnsBackend.CaptureIpv4Adapters);
            if (adapters.Count == 0)
            {
                DnsStatus.Text = "Nenhum adaptador IPv4 ativo com gateway foi encontrado.";
                return;
            }

            var adapterList = string.Join("\n", adapters.Select(adapter => "• " + adapter.InterfaceAlias));
            var confirmed = MessageBox.Show(this,
                $"Definir DNS IPv4 para {choice.Content}: {string.Join(", ", servers)}?\n\nAdaptadores ativos:\n{adapterList}\n\nO DNS pode afetar a resolução de nomes e não garante menor ping. O estado atual será salvo para restauração.",
                "Confirmar alteração de DNS", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
            if (!confirmed) return;

            DnsStatus.Text = "Salvando o estado anterior e aplicando DNS IPv4…";
            var run = await Task.Run(() => new NexDnsOptimizationEngine(_dnsBackend, _dnsSnapshotStore)
                .Apply(providerId, confirmed: true, dryRun: false));
            DnsStatus.Text = run.Message + (run.SnapshotId is null ? "" : $" Snapshot: {run.SnapshotId}.");
        }
        catch (Exception ex)
        {
            DnsStatus.Text = "DNS não foi alterado: " + ex.Message;
        }
        finally
        {
            _dnsBusy = false;
            RefreshWorkflow();
        }
    }

    private async void RestoreDns_Click(object sender, RoutedEventArgs e)
    {
        if (IsOptimizationTestMode)
        {
            DnsStatus.Text = "Modo Teste ativo: restauração de DNS está bloqueada.";
            return;
        }
        if (AnySystemOperationInProgress) return;
        var snapshot = _dnsSnapshotStore.Latest();
        if (!NexDnsOptimizationEngine.IsRestorableSnapshot(snapshot))
        {
            DnsStatus.Text = "Nenhum snapshot DNS compatível está disponível para restauração.";
            RefreshDnsControls();
            return;
        }
        if (MessageBox.Show(this,
                $"Restaurar o DNS IPv4 salvo em {snapshot!.CreatedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}?\n\nO estado IPv4 dos adaptadores capturados será restaurado. IPv6 não será alterado.",
                "Confirmar restauração de DNS", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _dnsBusy = true;
        RefreshWorkflow();
        try
        {
            DnsStatus.Text = "Restaurando e verificando DNS IPv4…";
            var run = await Task.Run(() => new NexDnsOptimizationEngine(_dnsBackend, _dnsSnapshotStore)
                .Restore(snapshot.Id, confirmed: true, dryRun: false));
            DnsStatus.Text = run.Message + (run.SnapshotId is null ? "" : $" Snapshot: {run.SnapshotId}.");
        }
        catch (Exception ex)
        {
            DnsStatus.Text = "DNS anterior não foi restaurado: " + ex.Message;
        }
        finally
        {
            _dnsBusy = false;
            RefreshWorkflow();
        }
    }

    private async void FlushDnsCache_Click(object sender, RoutedEventArgs e)
    {
        if (IsOptimizationTestMode)
        {
            DnsCacheStatus.Text = "Modo Teste ativo: o cache DNS não foi alterado.";
            return;
        }
        if (AnySystemOperationInProgress) return;
        if (MessageBox.Show(this,
                "Limpar o cache DNS local agora? O Windows consultará novamente os endereços conforme necessário. Isso não altera os DNS dos adaptadores nem garante menor ping.",
                "Limpar cache DNS", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _dnsBusy = true;
        RefreshWorkflow();
        DnsCacheStatus.Text = "Executando e verificando ipconfig /flushdns…";
        try
        {
            var run = await Task.Run(() => _dnsCacheEngine.Execute(
                confirmed: true, dryRun: false, testModeEnabled: IsOptimizationTestMode));
            DnsCacheStatus.Text = run.Message;
        }
        finally
        {
            _dnsBusy = false;
            RefreshWorkflow();
        }
    }

    private void RefreshDnsControls()
    {
        if (BtnApplyDns is null) return;
        bool operationIdle = !AnySystemOperationInProgress;
        BtnApplyDns.IsEnabled = operationIdle && !IsOptimizationTestMode;
        DnsProviderPicker.IsEnabled = operationIdle && !IsOptimizationTestMode;
        BtnRestoreDns.IsEnabled = operationIdle && !IsOptimizationTestMode &&
            NexDnsOptimizationEngine.IsRestorableSnapshot(_dnsSnapshotStore.Latest());
        BtnFlushDnsCache.IsEnabled = operationIdle && !IsOptimizationTestMode;
    }
}
