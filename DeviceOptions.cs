using Microsoft.Win32;
using System.Management;
using System.Net.NetworkInformation;

namespace ResetExplode;

// Todas as opções têm valores binários explícitos. Um driver sem a chave não recebe um padrão inventado.
internal sealed class DeviceOptions : ISystemStateAccessor
{
    const string Power = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";
    const string Class = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
    static InvalidOperationException Unknown() => new("Opção indisponível ou não reconhecida neste PC.");
    static ManagementClass Agent() => new(@"root\Microsoft\Windows\PS_MMAgent:PS_MMAgent");

    static string AdapterPath(ChangeTarget t)
    {
        if (!CatalogTargets.ValidOption(t) || t.Name == null) throw Unknown();
        using var root = Registry.LocalMachine.OpenSubKey(Class) ?? throw Unknown();
        foreach (var id in root.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)))
        {
            using var key = root.OpenSubKey(id);
            if (Guid.TryParse(key?.GetValue("NetCfgInstanceId") as string, out var instance) &&
                instance == Guid.Parse(t.Location)) return Class + "\\" + id;
        }
        throw Unknown();
    }

    public ChangeValue Read(ChangeTarget t)
    {
        if (!CatalogTargets.ValidOption(t)) throw Unknown();
        if (t.Location == "compression")
        {
            using var agent = Agent();
            using var result = agent.InvokeMethod("Get", null, null);
            using var data = result?["cmdletOutput"] as ManagementBaseObject;
            return data?["MemoryCompression"] is bool active ? ChangeValue.Of(active ? "1" : "0") : throw Unknown();
        }
        bool boot = t.Location == "fast-start";
        using var key = Registry.LocalMachine.OpenSubKey(boot ? Power : AdapterPath(t)) ?? throw Unknown();
        var raw = key.GetValue(t.Name ?? "HiberbootEnabled");
        if (boot && raw is 0 or 1 || !boot && raw is "0" or "1") return ChangeValue.Of(raw.ToString()!);
        throw Unknown();
    }

    public void Write(ChangeTarget t, ChangeValue v)
    {
        if (!v.Exists || v.DataKind != null || v.Data is not ("0" or "1")) throw Unknown();
        if (Read(t).SameAs(v)) return;
        if (t.Location == "compression")
        {
            using var agent = Agent();
            string method = v.Data == "1" ? "Enable" : "Disable";
            using var args = agent.GetMethodParameters(method);
            args["MemoryCompression"] = true;
            using var result = agent.InvokeMethod(method, args, null);
        }
        else
        {
            bool boot = t.Location == "fast-start";
            using var key = Registry.LocalMachine.OpenSubKey(boot ? Power : AdapterPath(t), true) ?? throw Unknown();
            if (boot) key.SetValue("HiberbootEnabled", int.Parse(v.Data), RegistryValueKind.DWord);
            else key.SetValue(t.Name!, v.Data, RegistryValueKind.String);
        }
        if (!Read(t).SameAs(v)) throw new InvalidOperationException("O Windows não confirmou o ajuste.");
    }

    public static bool IsWireless(ChangeTarget t) => DeviceOptionChange.IsPlanOption(t, "wifi");

    public static ChangeTarget? PlanOption(bool wireless = false)
    {
        var scheme = new WindowsPowerSchemeAccessor().Read(WindowsTweaks.ActivePowerSchemeTarget).Data;
        if (wireless && !NetworkInterface.GetAllNetworkInterfaces().Any(a => a.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)) return null;
        var (group, setting) = CatalogTargets.PowerSettings[wireless ? "wifi" : "usb-seletiva"];
        return scheme == null ? null : new(ChangeKind.PowerSetting, CatalogTargets.PowerSettingLocation(scheme, group, setting), "AC");
    }

    public static bool BootAvailable()
    {
        using var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\System");
        return policy?.GetValue("HiberbootEnabled") == null && new WindowsPowerSettingAccessor()
            .Read(new(ChangeKind.PowerSetting, CatalogTargets.HibernateLocation)).Data == "on";
    }

    public static IEnumerable<(ChangeTarget Target,string Name)> Network(string keyword)
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!Guid.TryParse(adapter.Id, out var id) || adapter.NetworkInterfaceType is not
                (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211) ||
                keyword == "*EEE" && adapter.NetworkInterfaceType != NetworkInterfaceType.Ethernet) continue;
            var target = new ChangeTarget(ChangeKind.DeviceOption, id.ToString("D"), keyword);
            try { new DeviceOptions().Read(target); } catch { continue; }
            yield return (target, adapter.Name);
        }
    }
}
