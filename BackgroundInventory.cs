using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Xml;
using System.Xml.Linq;

namespace ResetExplode;

internal static class BackgroundInventory
{
    const string Packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    static readonly string Programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    public static IEnumerable<string> AutomaticServiceCandidates(IEnumerable<string> names)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        foreach (var name in names)
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("Start") is 2 && key.GetValue("ImagePath") is string image &&
                !image.TrimStart('"').StartsWith(windows, StringComparison.OrdinalIgnoreCase))
                yield return name;
        }
    }

    public static bool VerifiedService(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        if (key?.GetValue("ImagePath") is not string raw || key.GetValue("Type") is not int type ||
            (type & 0x30) != 0x10) return false;
        var path = raw.Trim().Trim('"');
        if (!File.Exists(path)) return false;
        if (name == "AUEPLauncher")
            return path.Equals(Path.Combine(Programs, @"AMD\Performance Profile Client\AUEPLauncher.exe"), StringComparison.OrdinalIgnoreCase)
                && FileVersionInfo.GetVersionInfo(path).CompanyName?.StartsWith("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) == true;
        if (name == "IntelTelemetryAgent")
            return path.Equals(Path.Combine(Programs, @"Intel\TelemetryAgent\telemetry_agent.exe"), StringComparison.OrdinalIgnoreCase)
                && FileVersionInfo.GetVersionInfo(path).CompanyName == "Intel Corporation";
        if (name != "CoworkVMService") return false;
        using var packages = Registry.CurrentUser.OpenSubKey(Packages);
        return packages != null && packages.GetSubKeyNames().Any(id =>
            id.StartsWith("Claude_", StringComparison.OrdinalIgnoreCase) && id.EndsWith("__pzs8sxrjxfjjc", StringComparison.OrdinalIgnoreCase)
            && path.Equals(Path.Combine(Programs, "WindowsApps", id, @"app\resources\cowork-svc.exe"), StringComparison.OrdinalIgnoreCase));
    }

    static IEnumerable<(string Id, string Family)> Tasks(RegistryKey packages, string full)
    {
        var parts = full.Split('_');
        if (parts.Length != 5) yield break;
        using var package = packages.OpenSubKey(full);
        if (package?.GetValue("PackageRootFolder") is not string root || !Path.IsPathFullyQualified(root)
            || root.StartsWith(@"\\") || !Path.GetFileName(root).Equals(full, StringComparison.OrdinalIgnoreCase)) yield break;
        using var reader = XmlReader.Create(Path.Combine(root, "AppxManifest.xml"),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8000000 });
        foreach (var element in XDocument.Load(reader).Descendants().Where(e => e.Name.LocalName == "StartupTask"))
            if (element.Attribute("TaskId")?.Value is { Length: > 0 } id && !id.Contains('\\'))
                yield return (id, parts[0] + "_" + parts[4]);
    }

    public static IEnumerable<(string Id, string Family)> StoreTasks(string prefix)
    {
        using var packages = Registry.CurrentUser.OpenSubKey(Packages);
        if (packages == null) yield break;
        foreach (var name in packages.GetSubKeyNames().Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            (string Id, string Family)[] tasks;
            try { tasks = Tasks(packages, name).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or ArgumentException) { continue; }
            foreach (var task in tasks) yield return task;
        }
    }

    public static bool AppleRegistered()
    {
        return StoreTasks("AppleInc.AppleDevices_").Any(t => t.Family + "\\" + t.Id == CatalogTargets.AppleTask);
    }

    // Consultar o vínculo real com serviços, inclusive quando o nome não contém "host".
    public static IReadOnlyDictionary<int, string[]> ServiceHosts()
    {
        var hosts = new Dictionary<int, List<string>>();
        using var query = new ManagementObjectSearcher("SELECT Name,ProcessId FROM Win32_Service WHERE ProcessId > 0");
        using var services = query.Get();
        foreach (ManagementObject service in services)
        using (service)
        {
            int pid = Convert.ToInt32(service["ProcessId"]);
            if (!hosts.TryGetValue(pid, out var names)) hosts[pid] = names = new();
            names.Add((string)service["Name"]);
        }
        return hosts.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    // Só após a gravação confirmada pelo diário. Nunca encerrar um PID ou parar dependentes.
    public static void StopIntelAgent()
    {
        const string name = "IntelTelemetryAgent";
        if (!VerifiedService(name)) return;
        using var service = new ManagementObject(@"Win32_Service.Name='IntelTelemetryAgent'");
        service.Get();
        if (service["State"] as string != "Running" || service["StartMode"] as string != "Disabled"
            || service["ServiceType"] as string != "Own Process") return;
        if (Convert.ToUInt32(service.InvokeMethod("StopService", null)) != 0)
            throw new InvalidOperationException("O agente Intel pode continuar ativo até o reinício.");
    }
}
