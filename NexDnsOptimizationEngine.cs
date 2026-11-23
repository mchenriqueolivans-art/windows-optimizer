using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;

namespace ResetExplode;

public sealed record NexDnsAdapterState(string InterfaceAlias, IReadOnlyList<string> ServerAddresses);

public interface INexDnsBackend
{
    IReadOnlyList<NexDnsAdapterState> CaptureIpv4Adapters();
    void SetIpv4Servers(string interfaceAlias, IReadOnlyList<string> serverAddresses);
}

public enum NexDnsRunStatus { ConfirmationRequired, DryRun, Applied, Failed }

public sealed record NexDnsRun(
    NexDnsRunStatus Status,
    string ProviderId,
    string? SnapshotId,
    OptimizationTransactionResult? Transaction,
    string Message);

public enum NexDnsCacheRunStatus { ConfirmationRequired, TestModeBlocked, DryRun, Flushed, Failed }

public sealed record NexDnsCacheRun(NexDnsCacheRunStatus Status, string Message);

public interface INexDnsCacheBackend
{
    bool Flush();
}

/// <summary>Runs the transient DNS cache action without changing persistent adapter settings.</summary>
public sealed class NexDnsCacheEngine
{
    private readonly INexDnsCacheBackend _backend;

    public NexDnsCacheEngine(INexDnsCacheBackend backend) => _backend = backend;

    public NexDnsCacheRun Execute(bool confirmed, bool dryRun, bool testModeEnabled = false)
    {
        if (testModeEnabled)
            return new NexDnsCacheRun(NexDnsCacheRunStatus.TestModeBlocked,
                "Modo Teste ativo: o cache DNS não foi alterado.");
        if (!confirmed)
            return new NexDnsCacheRun(NexDnsCacheRunStatus.ConfirmationRequired,
                "Confirmação explícita necessária para limpar o cache DNS.");
        if (dryRun)
            return new NexDnsCacheRun(NexDnsCacheRunStatus.DryRun,
                "Prévia: o cache DNS local seria limpo. Nenhum comando foi executado.");

        try
        {
            if (!_backend.Flush())
                return new NexDnsCacheRun(NexDnsCacheRunStatus.Failed,
                    "O Windows não confirmou a limpeza do cache DNS.");
            return new NexDnsCacheRun(NexDnsCacheRunStatus.Flushed,
                "Cache DNS local limpo. O Windows o reconstruirá conforme necessário; isso não garante menor ping.");
        }
        catch (Exception ex)
        {
            return new NexDnsCacheRun(NexDnsCacheRunStatus.Failed,
                "Não foi possível limpar o cache DNS: " + ex.Message);
        }
    }
}

/// <summary>Invokes only the fixed Windows ipconfig DNS-cache operation and checks its exit code.</summary>
public sealed class WindowsNexDnsCacheBackend : INexDnsCacheBackend
{
    private readonly Func<ProcessStartInfo, int> _runProcess;

    public WindowsNexDnsCacheBackend() : this(RunIpconfig) { }

    public WindowsNexDnsCacheBackend(Func<ProcessStartInfo, int> runProcess) => _runProcess = runProcess;

    public bool Flush()
    {
        var executable = SystemTools.PathOf("ipconfig.exe");
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("/flushdns");
        return _runProcess(startInfo) == 0;
    }

    private static int RunIpconfig(ProcessStartInfo startInfo)
    {
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Não foi possível iniciar ipconfig.exe.");
        if (!process.WaitForExit(15000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("A limpeza do cache DNS excedeu 15 segundos.");
        }
        return process.ExitCode;
    }
}

/// <summary>IPv4 DNS changes are isolated, confirmed, snapshotted, verified, and reversible.</summary>
public sealed class NexDnsOptimizationEngine
{
    private static readonly IReadOnlyDictionary<string, string[]> Providers =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["cloudflare"] = ["1.1.1.1", "1.0.0.1"],
            ["google"] = ["8.8.8.8", "8.8.4.4"],
            ["opendns"] = ["208.67.222.222", "208.67.220.220"],
            ["quad9"] = ["9.9.9.9", "149.112.112.112"],
            ["adguard"] = ["94.140.14.14", "94.140.15.15"],
        };

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly INexDnsBackend _backend;
    private readonly OptimizationRunSnapshotStore _snapshotStore;
    private readonly ChangeRecorder? _recorder;

    public NexDnsOptimizationEngine(INexDnsBackend backend, OptimizationRunSnapshotStore snapshotStore)
        : this(backend, snapshotStore, recorder: null) { }

    /// <param name="recorder">Diário de alterações; nulo usa o do aplicativo (<see cref="ChangeRecorder.Ambient"/>).</param>
    public NexDnsOptimizationEngine(INexDnsBackend backend, OptimizationRunSnapshotStore snapshotStore, ChangeRecorder? recorder)
    {
        _backend = backend;
        _snapshotStore = snapshotStore;
        _recorder = recorder;
    }

    public static IReadOnlyCollection<string> ProviderIds => Providers.Keys.ToArray();

    public static IReadOnlyList<string>? GetProviderAddresses(string providerId) =>
        Providers.TryGetValue(providerId, out var servers) ? servers.ToArray() : null;

    public static bool IsRestorableSnapshot(OptimizationRunSnapshot? snapshot) =>
        snapshot is not null &&
        snapshot.Status is OptimizationSnapshotRunStatus.Completed or OptimizationSnapshotRunStatus.RolledBack &&
        snapshot.Actions.Count == 1 && snapshot.Actions[0].Id == "dns.ipv4" &&
        IsDnsSourceId(snapshot.Actions[0].SourceId);

    public NexDnsRun Apply(string providerId, bool confirmed, bool dryRun)
    {
        if (!Providers.TryGetValue(providerId, out var servers))
            return Failed(providerId, "Provedor DNS não reconhecido; nenhuma alteração foi feita.");
        if (!confirmed)
            return new NexDnsRun(NexDnsRunStatus.ConfirmationRequired, providerId, null, null,
                "Confirmação explícita necessária para alterar DNS IPv4.");
        if (dryRun)
            return new NexDnsRun(NexDnsRunStatus.DryRun, providerId, null, null,
                $"Prévia: DNS IPv4 seria definido para {string.Join(", ", servers)}. Nenhum adaptador foi alterado.");

        string captured = "";
        var step = new OptimizationTransactionStep(
            "dns.ipv4",
            $"set-dns-{providerId}",
            () =>
            {
                var adapters = Normalize(_backend.CaptureIpv4Adapters());
                if (adapters.Count == 0) throw new InvalidOperationException("Nenhum adaptador IPv4 ativo com gateway foi encontrado.");
                captured = JsonSerializer.Serialize(adapters);
                return captured;
            },
            () => Journaled(Deserialize(captured), restoring: false, () =>
            {
                foreach (var adapter in Deserialize(captured)) _backend.SetIpv4Servers(adapter.InterfaceAlias, servers);
            }),
            () => Matches(_backend.CaptureIpv4Adapters(), Deserialize(captured).Select(adapter =>
                adapter with { ServerAddresses = servers }).ToArray()),
            before => Journaled(Deserialize(before), restoring: true, () => RestoreState(before)),
            before => Matches(_backend.CaptureIpv4Adapters(), Deserialize(before)));

        return FromTransaction(providerId, OptimizationTransaction.Execute(new[] { step }, _snapshotStore, ChangeRecorder.Disabled));
    }

    public NexDnsRun Restore(string snapshotId, bool confirmed, bool dryRun)
    {
        if (!confirmed)
            return new NexDnsRun(NexDnsRunStatus.ConfirmationRequired, "restore", snapshotId, null,
                "Confirmação explícita necessária para restaurar o snapshot de DNS.");
        if (dryRun)
            return new NexDnsRun(NexDnsRunStatus.DryRun, "restore", snapshotId, null,
                "Prévia de restauração; nenhum adaptador foi alterado.");

        var source = _snapshotStore.Load(snapshotId);
        if (source is null || !IsRestorableSnapshot(source))
            return Failed("restore", "Snapshot DNS ausente, incompleto ou incompatível; nenhuma alteração foi feita.");

        IReadOnlyList<NexDnsAdapterState> previous;
        try { previous = Normalize(Deserialize(source.Actions[0].StateBefore)); }
        catch (Exception ex) { return Failed("restore", "Snapshot DNS inválido: " + ex.Message); }

        string current = "";
        var step = new OptimizationTransactionStep(
            "dns.ipv4",
            "set-dns-restore",
            () =>
            {
                var adapters = Normalize(_backend.CaptureIpv4Adapters());
                if (adapters.Count == 0) throw new InvalidOperationException("Nenhum adaptador IPv4 ativo com gateway foi encontrado.");
                current = JsonSerializer.Serialize(adapters);
                return current;
            },
            // O estado devolvido é o original conhecido: o diário não pode tomar o DNS do provedor como "antes".
            () => Journaled(previous, restoring: true, () => RestoreState(JsonSerializer.Serialize(previous))),
            () => Matches(_backend.CaptureIpv4Adapters(), previous),
            before => Journaled(previous, restoring: true, () => RestoreState(before)),
            before => Matches(_backend.CaptureIpv4Adapters(), Deserialize(before)));

        return FromTransaction("restore", OptimizationTransaction.Execute(new[] { step }, _snapshotStore, ChangeRecorder.Disabled));
    }

    /// <summary>Registra no diário o DNS anterior de cada adaptador antes de alterá-lo e confirma o resultado depois.</summary>
    private void Journaled(IReadOnlyList<NexDnsAdapterState> originals, bool restoring, Action action)
    {
        var recorder = _recorder ?? ChangeRecorder.Ambient;
        if (recorder is null)
        {
            action();
            return;
        }
        var changes = originals.Select(adapter => new PlannedChange(
            "dns", "DNS IPv4 · " + adapter.InterfaceAlias,
            DnsStateAccessor.TargetFor(adapter.InterfaceAlias),
            DnsStateAccessor.ValueOf(adapter.ServerAddresses))).ToArray();
        recorder.Run(changes, action, new DnsStateAccessor(_backend), restoring);
    }

    private void RestoreState(string serialized)
    {
        foreach (var adapter in Deserialize(serialized))
            _backend.SetIpv4Servers(adapter.InterfaceAlias, adapter.ServerAddresses);
    }

    private static NexDnsRun FromTransaction(string providerId, OptimizationTransactionResult result)
    {
        var recovery = result.RollbackFailures.Count > 0
            ? "A restauração precisa ser conferida manualmente."
            : result.RolledBackIds.Count > 0
                ? "As alterações tentadas foram restauradas e verificadas."
                : "Nenhuma alteração foi feita.";
        return new NexDnsRun(result.Succeeded ? NexDnsRunStatus.Applied : NexDnsRunStatus.Failed, providerId,
            result.Snapshot?.Id, result,
            result.Succeeded ? "DNS IPv4 aplicado e verificado." : $"Ação DNS não concluída. {result.Failure} {recovery}");
    }

    private static NexDnsRun Failed(string providerId, string message) =>
        new(NexDnsRunStatus.Failed, providerId, null, null, message);

    private static IReadOnlyList<NexDnsAdapterState> Normalize(IEnumerable<NexDnsAdapterState> adapters)
    {
        var result = adapters.OrderBy(adapter => adapter.InterfaceAlias, StringComparer.OrdinalIgnoreCase).ToArray();
        if (result.Any(adapter => string.IsNullOrWhiteSpace(adapter.InterfaceAlias)))
            throw new InvalidOperationException("Um adaptador retornou nome vazio; não é seguro continuar.");
        if (result.Select(adapter => adapter.InterfaceAlias).Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Length)
            throw new InvalidOperationException("Nomes de adaptador duplicados; não é seguro continuar.");
        foreach (var adapter in result)
        foreach (var address in adapter.ServerAddresses)
            if (!IPAddress.TryParse(address, out var parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                throw new InvalidOperationException($"Endereço DNS IPv4 inválido no adaptador {adapter.InterfaceAlias}.");
        return result.Select(adapter => adapter with { ServerAddresses = adapter.ServerAddresses.ToArray() }).ToArray();
    }

    private static IReadOnlyList<NexDnsAdapterState> Deserialize(string json) =>
        RequireAdapters(Normalize(JsonSerializer.Deserialize<NexDnsAdapterState[]>(json, JsonOptions)
            ?? throw new InvalidOperationException("Snapshot DNS sem adaptadores.")));

    private static IReadOnlyList<NexDnsAdapterState> RequireAdapters(IReadOnlyList<NexDnsAdapterState> adapters) =>
        adapters.Count == 0 ? throw new InvalidOperationException("Snapshot DNS sem adaptadores.") : adapters;

    private static bool IsDnsSourceId(string sourceId) => sourceId == "set-dns-restore" ||
        Providers.Keys.Any(providerId => sourceId == $"set-dns-{providerId}");

    private static bool Matches(IEnumerable<NexDnsAdapterState> actual, IReadOnlyList<NexDnsAdapterState> expected)
    {
        var normalized = Normalize(actual);
        return normalized.Count == expected.Count && normalized.Zip(expected).All(pair =>
            string.Equals(pair.First.InterfaceAlias, pair.Second.InterfaceAlias, StringComparison.OrdinalIgnoreCase) &&
            pair.First.ServerAddresses.SequenceEqual(pair.Second.ServerAddresses, StringComparer.OrdinalIgnoreCase));
    }
}

/// <summary>Reads and writes only IPv4 DNS on active interfaces that have an IPv4 default gateway.</summary>
public sealed class WindowsNexDnsBackend : INexDnsBackend
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly Func<string, string> _runPowerShell;
    private const string CaptureScript = @"
$ErrorActionPreference = 'Stop'
$items = @(Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway -ne $null } | ForEach-Object {
  $alias = [string]$_.InterfaceAlias
  $client = Get-DnsClientServerAddress -InterfaceAlias $alias -AddressFamily IPv4 -ErrorAction Stop
  [pscustomobject]@{ InterfaceAlias = $alias; ServerAddresses = @($client.ServerAddresses) }
})
ConvertTo-Json -InputObject $items -Compress -Depth 4";

    public WindowsNexDnsBackend() : this(RunPowerShell) { }

    public WindowsNexDnsBackend(Func<string, string> runPowerShell) => _runPowerShell = runPowerShell;

    public IReadOnlyList<NexDnsAdapterState> CaptureIpv4Adapters()
    {
        var output = _runPowerShell(CaptureScript);
        return JsonSerializer.Deserialize<NexDnsAdapterState[]>(output, JsonOptions) ?? Array.Empty<NexDnsAdapterState>();
    }

    public void SetIpv4Servers(string interfaceAlias, IReadOnlyList<string> serverAddresses)
    {
        if (string.IsNullOrWhiteSpace(interfaceAlias) || interfaceAlias.Length > 256)
            throw new ArgumentException("Nome de adaptador inválido.", nameof(interfaceAlias));
        foreach (var address in serverAddresses)
            if (!IPAddress.TryParse(address, out var parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                throw new ArgumentException("Apenas servidores DNS IPv4 são aceitos.", nameof(serverAddresses));

        var request = JsonSerializer.Serialize(new { interfaceAlias, serverAddresses });
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(request));
        var script = $@"
$ErrorActionPreference = 'Stop'
$request = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('{encoded}')) | ConvertFrom-Json
$active = Get-NetIPConfiguration -InterfaceAlias $request.interfaceAlias -ErrorAction Stop
if ($null -eq $active.IPv4DefaultGateway) {{ throw 'O adaptador não está ativo com gateway IPv4.' }}
$client = Get-DnsClientServerAddress -InterfaceAlias $request.interfaceAlias -AddressFamily IPv4 -ErrorAction Stop
if ($null -eq $client) {{ throw 'A configuração DNS IPv4 do adaptador não foi encontrada.' }}
if (@($request.serverAddresses).Count -eq 0) {{
  Set-DnsClientServerAddress -InputObject $client -ResetServerAddresses -ErrorAction Stop
}} else {{
  Set-DnsClientServerAddress -InputObject $client -ServerAddresses @($request.serverAddresses) -ErrorAction Stop
}}
'ok'";
        _runPowerShell(script);
    }

    private static string RunPowerShell(string script)
    {
        var encodedScript = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(SystemTools.SystemDirectory(), "WindowsPowerShell", "v1.0", "powershell.exe"),
            Arguments = $"-NoLogo -NoProfile -NonInteractive -EncodedCommand {encodedScript}",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("Não foi possível iniciar a leitura de configuração DNS.");
        if (!process.WaitForExit(15000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("A operação DNS excedeu 15 segundos.");
        }
        var output = process.StandardOutput.ReadToEnd().Trim();
        var error = process.StandardError.ReadToEnd().Trim();
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? output : error);
        return output;
    }
}
