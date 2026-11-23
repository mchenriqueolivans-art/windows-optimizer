using System.IO;

namespace ResetExplode;

public partial class MainWindow
{
    // O cartão de DNS saiu da página Otimizar (META do dono, 22 Nov 2026): não há mais tela nem botões de DNS.
    // O motor (NexDnsOptimizationEngine) continua intacto. Estes campos ficam sem tela, como ponto de ligação
    // para quando o botão 1 passar a aplicar o DNS; _dnsBusy continua na trava única de operações.
#pragma warning disable CS0414, CS0649, IDE0052
    private readonly WindowsNexDnsBackend _dnsBackend = new();
    private readonly OptimizationRunSnapshotStore _dnsSnapshotStore =
        new(Path.Combine(AppSettings.Folder, "dns-snapshots"));
    private readonly NexDnsCacheEngine _dnsCacheEngine = new(new WindowsNexDnsCacheBackend());
    private bool _dnsBusy;
#pragma warning restore CS0414, CS0649, IDE0052
}
