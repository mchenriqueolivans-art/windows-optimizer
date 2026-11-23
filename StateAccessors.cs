using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>
/// DNS IPv4 de um adaptador (alvo = nome do adaptador; valor = DNS FIXO separado por vírgula, vazio = automático/DHCP).
/// O adaptador é lido pela configuração dele, mesmo desconectado; um adaptador que não existe mais lança
/// <see cref="TargetUnavailableException"/> (o restaurador guarda o registro para depois).
/// </summary>
public sealed class DnsStateAccessor : ISystemStateAccessor
{
    private readonly INexDnsBackend _backend;

    public DnsStateAccessor(INexDnsBackend backend) => _backend = backend;

    public static ChangeTarget TargetFor(string interfaceAlias) => new(ChangeKind.Dns, interfaceAlias);

    public static ChangeValue ValueOf(IEnumerable<string> serverAddresses) =>
        ChangeValue.Of(string.Join(",", serverAddresses), ChangeDataKinds.DnsIpv4);

    public ChangeValue Read(ChangeTarget target)
    {
        var adapter = _backend.ReadAdapter(target.Location)
            ?? throw new TargetUnavailableException($"O adaptador {target.Location} não existe neste PC agora.");
        return ValueOf(adapter.ServerAddresses);
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        var servers = value.Exists && !string.IsNullOrWhiteSpace(value.Data)
            ? value.Data.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : Array.Empty<string>();
        _backend.SetIpv4Servers(target.Location, servers);
    }
}

/// <summary>
/// Quando um caminho do Registro não pode ser lido com segurança: o perfil de outro usuário que não está carregado
/// (HKEY_USERS\&lt;SID&gt; ausente) ou HKEY_CURRENT_USER num processo SYSTEM (seria o perfil do SYSTEM, não o da pessoa).
/// Nesses casos o leitor LANÇA em vez de responder "não existia" (BUGS 3), e o restaurador tenta de novo depois.
/// </summary>
public static class RegistryHiveGuard
{
    private const string Users = @"HKEY_USERS\";
    private const string CurrentUser = "HKEY_CURRENT_USER";

    public static string? Problem(string location, Func<string, bool> userHiveLoaded, bool runningAsSystem)
    {
        if (string.IsNullOrEmpty(location)) return "Caminho do Registro vazio.";
        if (location.Equals(CurrentUser, StringComparison.OrdinalIgnoreCase) || location.StartsWith(CurrentUser + @"\", StringComparison.OrdinalIgnoreCase))
            return runningAsSystem ? "Valor do perfil do usuário: o restaurador roda como SYSTEM e só o lê pelo perfil exato (HKEY_USERS)." : null;
        if (!location.StartsWith(Users, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = location[Users.Length..];
        var slash = rest.IndexOf('\\');
        var sid = slash < 0 ? rest : rest[..slash];
        return sid.Length == 0 || !userHiveLoaded(sid)
            ? $"O perfil do usuário {sid} não está carregado agora (a pessoa não está conectada); o valor não pôde ser lido."
            : null;
    }
}

/// <summary>Preferências por jogo no Registro do usuário, lidas e gravadas pelo mesmo armazenamento do lançador.</summary>
public sealed class GamePreferenceStateAccessor : ISystemStateAccessor
{
    private const string CurrentUser = @"HKEY_CURRENT_USER\";
    private const string Users = @"HKEY_USERS\";
    private readonly IGamePreferenceStore _store;

    public GamePreferenceStateAccessor(IGamePreferenceStore store) => _store = store;

    public static ChangeTarget TargetFor(string keyPath, string executablePath) =>
        new(ChangeKind.RegistryValue, CurrentUser + keyPath, executablePath);

    public static ChangeValue ValueOf(GamePreferenceRegistryValue value) =>
        !value.Exists ? ChangeValue.Missing
        : ChangeValue.Of(value.Value ?? "", value.Kind == 2 ? ChangeDataKinds.ExpandString : ChangeDataKinds.String);

    public ChangeValue Read(ChangeTarget target) => ValueOf(_store.Read(KeyPath(target), target.Name ?? ""));

    public void Write(ChangeTarget target, ChangeValue value) =>
        _store.Write(KeyPath(target), target.Name ?? "", value.Exists
            ? new GamePreferenceRegistryValue(true, value.Data ?? "",
                string.Equals(value.DataKind, ChangeDataKinds.ExpandString, StringComparison.OrdinalIgnoreCase) ? 2 : 1)
            : GamePreferenceRegistryValue.Missing);

    private static string KeyPath(ChangeTarget target)
    {
        var location = target.Location;
        if (location.StartsWith(CurrentUser, StringComparison.OrdinalIgnoreCase)) return location[CurrentUser.Length..];
        if (location.StartsWith(Users, StringComparison.OrdinalIgnoreCase))
        {
            var afterSid = location.IndexOf('\\', Users.Length);
            if (afterSid > 0) return location[(afterSid + 1)..];
        }
        throw new InvalidOperationException("A preferência de jogo não está no Registro do usuário.");
    }
}

/// <summary>Quarentena de versões anteriores (alvo = pasta + id do snapshot). "Restaurar" esvazia: apaga os temporários guardados, nunca os move de volta (I4).</summary>
public sealed class QuarantineStateAccessor : ISystemStateAccessor
{
    private readonly Func<DateTimeOffset> _clock;

    public QuarantineStateAccessor(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public ChangeValue Read(ChangeTarget target) =>
        ChangeValue.Of(Engine(target).SnapshotState(target.Name ?? ""), ChangeDataKinds.Quarantine);

    public void Write(ChangeTarget target, ChangeValue value)
    {
        if (!value.Exists || value.Data != NexCleanQuarantineEngine.StateInPlace)
            throw new InvalidOperationException("A quarentena antiga só pode ser esvaziada.");
        var run = Engine(target).Restore(target.Name ?? "", confirmed: true, _clock());
        if (run.Warnings.Count > 0) throw new InvalidOperationException(string.Join(" ", run.Warnings));
    }

    // O motor é criado sem diário: quem chama já está restaurando a partir dele.
    private static NexCleanQuarantineEngine Engine(ChangeTarget target) => new(target.Location, ChangeRecorder.Disabled);
}

public sealed record ServiceStartConfig(int Start, bool DelayedAutoStart);

/// <summary>
/// Tipo de início de um serviço do Windows (alvo = nome do serviço). A leitura e o processo que grava são
/// injetados: aqui só há a regra, os nomes aceitos e a linha de comando fixa do sc.exe.
/// </summary>
public sealed class ServiceStartTypeAccessor : ISystemStateAccessor
{
    public const string Boot = "boot";
    public const string System = "system";
    public const string Auto = "auto";
    public const string DelayedAuto = "delayed-auto";
    public const string Demand = "demand";
    public const string Disabled = "disabled";

    private static readonly Regex SafeName = new(@"^[A-Za-z0-9_.\-]{1,256}$", RegexOptions.CultureInvariant);
    private static readonly string[] Writable = { Auto, DelayedAuto, Demand, Disabled };
    private readonly Func<string, ServiceStartConfig?> _readConfig;
    private readonly Func<ProcessStartInfo, int> _runProcess;

    public ServiceStartTypeAccessor(Func<string, ServiceStartConfig?> readConfig, Func<ProcessStartInfo, int> runProcess)
    {
        _readConfig = readConfig;
        _runProcess = runProcess;
    }

    public static ChangeTarget TargetFor(string serviceName) => new(ChangeKind.ServiceStartType, serviceName);

    public ChangeValue Read(ChangeTarget target)
    {
        var config = _readConfig(RequireSafeName(target.Location));
        if (config is null) return ChangeValue.Missing;
        var name = config.Start switch
        {
            0 => Boot,
            1 => System,
            2 => config.DelayedAutoStart ? DelayedAuto : Auto,
            3 => Demand,
            4 => Disabled,
            _ => throw new InvalidOperationException($"Tipo de início desconhecido ({config.Start}) no serviço {target.Location}."),
        };
        return ChangeValue.Of(name, ChangeDataKinds.ServiceStart);
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        var service = RequireSafeName(target.Location);
        if (!value.Exists)
            throw new InvalidOperationException($"O serviço {service} não existia antes; não há tipo de início para restaurar.");
        if (!Writable.Contains(value.Data, StringComparer.Ordinal))
            throw new InvalidOperationException($"Tipo de início não aceito para o serviço {service}.");

        var startInfo = new ProcessStartInfo
        {
            FileName = SystemTools.PathOf("sc.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("config");
        startInfo.ArgumentList.Add(service);
        startInfo.ArgumentList.Add("start=");
        startInfo.ArgumentList.Add(value.Data!);
        var exitCode = _runProcess(startInfo);
        if (exitCode != 0)
            throw new InvalidOperationException($"O Windows recusou a mudança do serviço {service} (código {exitCode}).");
    }

    private static string RequireSafeName(string serviceName) =>
        SafeName.IsMatch(serviceName ?? "")
            ? serviceName!
            : throw new ArgumentException("Nome de serviço inválido.", nameof(serviceName));
}
