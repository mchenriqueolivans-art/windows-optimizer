using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ResetExplode;

// Só no aplicativo: estes leitores e gravadores tocam o Windows de verdade e nunca são executados pelos testes.

/// <summary>
/// Valores do Registro (RegistryValue, PolicyValue, IfeoPerfOptions e StartupItem). Alvo = caminho completo com o
/// hive (HKEY_LOCAL_MACHINE, HKEY_USERS\&lt;SID&gt; ou HKEY_CURRENT_USER) + nome do valor; sempre na visão de 64 bits,
/// então WOW6432Node aparece literal no caminho. DWORD/QWORD em decimal com sinal (como o backup antigo),
/// binário em hexadecimal, várias linhas separadas por \0.
/// </summary>
public sealed class WindowsRegistryAccessor : ISystemStateAccessor
{
    public ChangeValue Read(ChangeTarget target)
    {
        var (hive, path) = Split(target.Location);
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        RegistryReadRules.RequireLoadedHive(target.Location, sid =>
        {
            using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
            using var loaded = users.OpenSubKey(sid, writable: false);
            return loaded is not null;
        });
        using var key = root.OpenSubKey(path, writable: false);
        var name = target.Name ?? "";
        if (key is null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return ChangeValue.Missing;
        var kind = key.GetValueKind(name);
        var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return kind switch
        {
            RegistryValueKind.DWord => ChangeValue.Of(((int)data!).ToString(), ChangeDataKinds.DWord),
            RegistryValueKind.QWord => ChangeValue.Of(((long)data!).ToString(), ChangeDataKinds.QWord),
            RegistryValueKind.String => ChangeValue.Of((string)data!, ChangeDataKinds.String),
            RegistryValueKind.ExpandString => ChangeValue.Of((string)data!, ChangeDataKinds.ExpandString),
            RegistryValueKind.MultiString => ChangeValue.Of(string.Join('\0', (string[])data!), ChangeDataKinds.MultiString),
            RegistryValueKind.Binary => ChangeValue.Of(Convert.ToHexString((byte[])data!), ChangeDataKinds.Binary),
            _ => throw new InvalidOperationException($"Tipo de valor do Registro não suportado ({kind}) em {target.Describe()}."),
        };
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        var (hive, path) = Split(target.Location);
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        var name = target.Name ?? "";
        if (!value.Exists)
        {
            using var existing = root.OpenSubKey(path, writable: true);
            existing?.DeleteValue(name, throwOnMissingValue: false);
            return;
        }
        using var key = root.CreateSubKey(path, writable: true);
        var data = value.Data ?? "";
        switch (value.DataKind)
        {
            case ChangeDataKinds.DWord: key.SetValue(name, int.Parse(data), RegistryValueKind.DWord); break;
            case ChangeDataKinds.QWord: key.SetValue(name, long.Parse(data), RegistryValueKind.QWord); break;
            case ChangeDataKinds.String: key.SetValue(name, data, RegistryValueKind.String); break;
            case ChangeDataKinds.ExpandString: key.SetValue(name, data, RegistryValueKind.ExpandString); break;
            case ChangeDataKinds.MultiString: key.SetValue(name, data.Split('\0'), RegistryValueKind.MultiString); break;
            case ChangeDataKinds.Binary: key.SetValue(name, Convert.FromHexString(data), RegistryValueKind.Binary); break;
            default: throw new InvalidOperationException($"Tipo de valor do Registro não aceito: {value.DataKind}.");
        }
    }

    private static (RegistryHive Hive, string Path) Split(string location)
    {
        var slash = location.IndexOf('\\');
        var hiveName = slash < 0 ? location : location[..slash];
        var path = slash < 0 ? "" : location[(slash + 1)..];
        var hive = hiveName.ToUpperInvariant() switch
        {
            "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            "HKEY_USERS" => RegistryHive.Users,
            "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            _ => throw new InvalidOperationException("Hive do Registro não aceito: " + hiveName),
        };
        if (path.Length == 0) throw new InvalidOperationException("Caminho do Registro vazio.");
        return (hive, path);
    }
}

/// <summary>Plano de energia ativo: leitura pelo Registro, escrita por <c>powercfg /setactive &lt;GUID&gt;</c>.</summary>
public sealed class WindowsPowerSchemeAccessor : ISystemStateAccessor
{
    private static readonly Regex Guid = new(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.CultureInvariant);

    public ChangeValue Read(ChangeTarget target)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
        // Todo Windows tem um plano ativo: sem ele, é falha de leitura, não "não existe".
        return ChangeValue.Of(PowerCommands.ActiveScheme(key?.GetValue("ActivePowerScheme") as string), ChangeDataKinds.PowerScheme);
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        var scheme = value.Data?.ToLowerInvariant() ?? "";
        if (!value.Exists || !Guid.IsMatch(scheme)) throw new InvalidOperationException("Plano de energia original inválido.");
        WindowsProcess.Run("powercfg.exe", "/setactive", scheme);
    }
}

/// <summary>
/// Configurações do powercfg: hibernação (HibernateEnabled) e índices AC/DC por plano. A leitura usa o Registro
/// (valor do plano ou o padrão do Windows); a escrita usa <c>powercfg</c> com argumentos fixos.
/// </summary>
public sealed class WindowsPowerSettingAccessor : ISystemStateAccessor
{
    public ChangeValue Read(ChangeTarget target)
    {
        if (target.Location == CatalogTargets.HibernateLocation)
        {
            using var power = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            return ChangeValue.Of(PowerCommands.HibernateState(power?.GetValue("HibernateEnabled") as int?, power?.GetValue("HibernateEnabledDefault") as int?));
        }
        var (scheme, subgroup, setting) = Parts(target);
        var valueName = target.Name == "DC" ? "DCSettingIndex" : "ACSettingIndex";
        using var own = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\{scheme}\{subgroup}\{setting}");
        if (own?.GetValue(valueName) is int index) return ChangeValue.Of(((uint)index).ToString());
        using var defaults = Registry.LocalMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Control\Power\PowerSettings\{subgroup}\{setting}\DefaultPowerSchemeValues\{scheme}");
        return defaults?.GetValue(valueName) is int fallback ? ChangeValue.Of(((uint)fallback).ToString()) : ChangeValue.Missing;
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        if (target.Location == CatalogTargets.HibernateLocation)
        {
            if (value.Data is not ("on" or "off")) throw new InvalidOperationException("Estado de hibernação inválido.");
            using var power = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            var type = power?.GetValue("HiberFileType") is int hiberFileType ? hiberFileType : (int?)null;
            foreach (var arguments in PowerCommands.Hibernate(value.Data, type)) WindowsProcess.Run("powercfg.exe", arguments);
            return;
        }
        if (!value.Exists || !uint.TryParse(value.Data, out var number))
            throw new InvalidOperationException("Valor original de energia inválido.");
        var (scheme, subgroup, setting) = Parts(target);
        foreach (var arguments in PowerCommands.SetIndex(scheme, subgroup, setting, target.Name == "DC", number))
            WindowsProcess.Run("powercfg.exe", arguments);
    }

    private static (string, string, string) Parts(ChangeTarget target)
    {
        var parts = target.Location.Split('\\');
        if (parts.Length != 3 || parts.Any(part => !System.Guid.TryParse(part, out _)))
            throw new InvalidOperationException("Configuração de energia fora do formato.");
        return (parts[0], parts[1], parts[2]);
    }
}

/// <summary>Leitura do tipo de início de serviço pelo Registro e execução fixa do sc.exe.</summary>
public static class WindowsServiceConfig
{
    public static ServiceStartConfig? Read(string service)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service);
        if (key?.GetValue("Start") is not int start) return null;
        return new ServiceStartConfig(start, key.GetValue("DelayedAutostart") is int delayed && delayed == 1);
    }

    public static ServiceStartTypeAccessor CreateAccessor() => new(Read, WindowsProcess.Run);
}

/// <summary>Executa um programa do Windows com argumentos em lista (sem shell) e espera até 60 s.</summary>
public static class WindowsProcess
{
    public static void Run(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName = SystemTools.PathOf(executable),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        var code = Run(info);
        if (code != 0) throw new InvalidOperationException($"{executable} terminou com código {code}.");
    }

    public static int Run(ProcessStartInfo info)
    {
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar " + info.FileName);
        if (!process.WaitForExit(60000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(Path.GetFileName(info.FileName) + " não terminou em 60 segundos.");
        }
        return process.ExitCode;
    }
}

public static class WindowsStateAccessors
{
    /// <summary>
    /// O leitor/gravador completo do aplicativo, um por tipo de alteração do diário: Registro (valores, políticas,
    /// IFEO, inicialização), serviços, plano e configurações de energia, DNS, quarentena, BCD (bcdedit), arquivo de
    /// paginação (WMI), recursos do Windows (DISM) e tarefas agendadas (schtasks).
    /// </summary>
    public static CompositeStateAccessor Create(INexDnsBackend dnsBackend)
    {
        var registry = new WindowsRegistryAccessor();
        return new CompositeStateAccessor()
            .Register(ChangeKind.RegistryValue, registry)
            .Register(ChangeKind.PolicyValue, registry)
            .Register(ChangeKind.IfeoPerfOptions, registry)
            .Register(ChangeKind.StartupItem, registry)
            .Register(ChangeKind.ServiceStartType, WindowsServiceConfig.CreateAccessor())
            .Register(ChangeKind.PowerScheme, new WindowsPowerSchemeAccessor())
            .Register(ChangeKind.PowerSetting, new WindowsPowerSettingAccessor())
            .Register(ChangeKind.Dns, new DnsStateAccessor(dnsBackend))
            .Register(ChangeKind.FileQuarantine, new QuarantineStateAccessor())
            .Register(ChangeKind.BootSetting, new BootSettingAccessor(WindowsProcessRunner.Run, bitLockerOn: MachineProfileProbe.SystemDriveBitLocker))
            .Register(ChangeKind.PagefileSetting, new PagefileAccessor(new WindowsPagefileBackend()))
            .Register(ChangeKind.WindowsFeature, new WindowsFeatureAccessor(WindowsProcessRunner.Run))
            .Register(ChangeKind.ScheduledTaskState, new ScheduledTaskAccessor(WindowsProcessRunner.Run, isRegistered: TaskRegistered));
    }

    /// <summary>Tarefa no cache do Agendador. Nulo quando o Registro não pôde ser lido (aí a leitura da tarefa lança).</summary>
    private static bool? TaskRegistered(string taskPath)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(ScheduledTaskAccessor.RegistryTreePath(taskPath), writable: false);
            return key is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }
}
