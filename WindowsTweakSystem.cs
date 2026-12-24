using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ResetExplode;

// Só no aplicativo: estes tipos leem e alteram o Windows de verdade e nunca são executados pelos testes nem pelo
// modo de teste (que usa TweakSimulation). Cada programa é chamado pelo caminho absoluto da pasta do sistema.

/// <summary>Executa um programa já montado, lê a saída e encerra a árvore de processos se passar do limite.</summary>
public static class WindowsProcessRunner
{
    public static ProcessResult Run(ProcessStartInfo info, TimeSpan timeout)
    {
        if (!Path.IsPathFullyQualified(info.FileName)) throw new InvalidOperationException("Programa sem caminho absoluto: " + info.FileName);
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar " + Path.GetFileName(info.FileName));
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit((int)Math.Min(int.MaxValue, timeout.TotalMilliseconds)))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException(Path.GetFileName(info.FileName) + " não terminou no tempo limite.");
        }
        process.WaitForExit();
        var text = output.GetAwaiter().GetResult();
        var stderr = error.GetAwaiter().GetResult();
        return new ProcessResult(process.ExitCode, string.IsNullOrWhiteSpace(stderr) ? text : text + Environment.NewLine + stderr);
    }
}

/// <summary>Arquivo de paginação pelo WMI (Win32_ComputerSystem e Win32_PageFileSetting). Nunca deixa o PC sem paginação.</summary>
public sealed class WindowsPagefileBackend : IPagefileBackend
{
    private static ManagementScope Scope()
    {
        var scope = new ManagementScope(@"\\.\root\cimv2", new ConnectionOptions { EnablePrivileges = true });
        scope.Connect();
        return scope;
    }

    public PagefileValue Read()
    {
        var scope = Scope();
        using (var system = ComputerSystem(scope))
            if (system["AutomaticManagedPagefile"] as bool? ?? throw new InvalidOperationException("O WMI não informou se a paginação é automática."))
                return PagefileValue.Auto;
        var entries = new List<PagefileEntry>();
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, InitialSize, MaximumSize FROM Win32_PageFileSetting"));
        foreach (ManagementObject setting in searcher.Get())
            using (setting)
            {
                var name = (setting["Name"] as string ?? "").Trim();
                if (!Regex.IsMatch(name, @"^[A-Za-z]:\\pagefile\.sys$", RegexOptions.IgnoreCase))
                    throw new InvalidOperationException("Arquivo de paginação em formato que o aplicativo não altera: " + name);
                entries.Add(new PagefileEntry(name[..1].ToUpperInvariant() + @":\pagefile.sys",
                    Size(setting, "InitialSize"), Size(setting, "MaximumSize")));
            }
        if (entries.Count == 0) throw new InvalidOperationException("O PC está sem arquivo de paginação; o aplicativo não mexe nisso.");
        return new PagefileValue(false, entries);
    }

    public void Write(PagefileValue value)
    {
        var scope = Scope();
        if (value.Automatic)
        {
            using var automatic = ComputerSystem(scope);
            automatic["AutomaticManagedPagefile"] = true;
            automatic.Put();
            return;
        }
        if (value.Entries.Count == 0) throw new InvalidOperationException("O arquivo de paginação nunca é removido.");

        using (var system = ComputerSystem(scope))
        {
            system["AutomaticManagedPagefile"] = false;
            system.Put();
        }
        var existing = new Dictionary<string, ManagementObject>(StringComparer.OrdinalIgnoreCase);
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_PageFileSetting"));
        foreach (ManagementObject setting in searcher.Get()) existing[(setting["Name"] as string ?? "").Trim()] = setting;
        try
        {
            foreach (var entry in value.Entries)
            {
                if (existing.TryGetValue(entry.Path, out var setting))
                {
                    setting["InitialSize"] = (uint)entry.InitialMb;
                    setting["MaximumSize"] = (uint)entry.MaximumMb;
                    setting.Put();
                    continue;
                }
                using var type = new ManagementClass(scope, new ManagementPath("Win32_PageFileSetting"), null);
                using var created = type.CreateInstance();
                created["Name"] = entry.Path;
                created["InitialSize"] = (uint)entry.InitialMb;
                created["MaximumSize"] = (uint)entry.MaximumMb;
                created.Put(new PutOptions { Type = PutType.CreateOnly });
            }
            // Só depois de todas as entradas do valor existirem: a que sobrou sai, e sempre fica pelo menos uma.
            foreach (var (name, setting) in existing)
                if (!value.Entries.Any(entry => entry.Path.Equals(name, StringComparison.OrdinalIgnoreCase))) setting.Delete();
        }
        finally
        {
            foreach (var setting in existing.Values) setting.Dispose();
        }
    }

    /// <summary>Tamanho ausente no WMI é falha de leitura: 0 significaria "gerenciado pelo sistema" (auditoria BUGS 3).</summary>
    private static int Size(ManagementBaseObject setting, string property) =>
        setting[property] is { } value ? Convert.ToInt32(value)
            : throw new InvalidOperationException("O WMI não informou " + property + " do arquivo de paginação.");

    private static ManagementObject ComputerSystem(ManagementScope scope)
    {
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_ComputerSystem"));
        foreach (ManagementObject system in searcher.Get()) return system;
        throw new InvalidOperationException("Win32_ComputerSystem indisponível.");
    }
}

/// <summary>As ações do catálogo que não são "um valor", com os programas e APIs reais do Windows.</summary>
public sealed class WindowsTweakSystem : ITweakSystem
{
    private readonly ISystemStateAccessor _accessor;
    private readonly string? _userSid;

    public WindowsTweakSystem(ISystemStateAccessor accessor)
    {
        _accessor = accessor;
        _userSid = WindowsIdentity.GetCurrent().User?.Value;
    }

    public int CaptureBaseline(IReadOnlyList<PlannedChange> targets)
    {
        // Auditoria R11: o mesmo armazenamento do app (pasta conferida pelo Ensure, sem passada de ACL pelos caminhos).
        var storage = RestoreRuntime.OpenStorage();
        var capture = storage.Baseline().CaptureIfMissing(targets, _accessor, MachineSummary, DateTimeOffset.UtcNow, _userSid, storage.Journal().Load());
        return capture.AddedTargets;
    }

    private static IReadOnlyDictionary<string, string> MachineSummary()
    {
        var summary = new Dictionary<string, string>
        {
            ["Windows"] = Environment.OSVersion.VersionString,
            ["Processadores lógicos"] = Environment.ProcessorCount.ToString(),
        };
        try
        {
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (cpu?.GetValue("ProcessorNameString") is string name) summary["Processador"] = name.Trim();
            using var version = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (version?.GetValue("CurrentBuild") is string build) summary["Build"] = build;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return summary;
    }

    public RestorePointOutcome CreateRestorePoint(string description)
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\default", new ConnectionOptions { EnablePrivileges = true });
            scope.Connect();
            long Newest()
            {
                using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT SequenceNumber FROM SystemRestore"));
                return searcher.Get().Cast<ManagementBaseObject>().Select(point => Convert.ToInt64(point["SequenceNumber"])).DefaultIfEmpty(0).Max();
            }
            var before = Newest();
            using var restore = new ManagementClass(scope, new ManagementPath("SystemRestore"), null);
            using var parameters = restore.GetMethodParameters("CreateRestorePoint");
            parameters["Description"] = description;
            parameters["RestorePointType"] = 12u; // MODIFY_SETTINGS
            parameters["EventType"] = 100u;       // BEGIN_SYSTEM_CHANGE
            using var result = restore.InvokeMethod("CreateRestorePoint", parameters, null);
            var code = Convert.ToUInt32(result?["ReturnValue"] ?? 1u);
            if (code == 1058) return new(RestorePointResult.Unavailable, "A Proteção do Sistema está desligada; segue sem ponto de restauração.");
            if (code != 0) return new(RestorePointResult.Unavailable, $"O Windows não criou o ponto de restauração (código {code}); segue sem ele.");
            return Newest() > before
                ? new(RestorePointResult.Created, "Ponto de restauração \"" + description + "\" criado.")
                : new(RestorePointResult.Throttled, "O Windows já criou um ponto de restauração nas últimas 24 horas.");
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            return new(RestorePointResult.Unavailable, "Ponto de restauração indisponível: " + ex.Message);
        }
    }

    public bool IsRuntimeInstalled(string runtimeId)
    {
        if (RuntimeDetection.IsLegacy(runtimeId)) return RuntimeDetection.LegacyInstalled(runtimeId, InstalledProgramNames());
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            return runtimeId switch
            {
                "vcredist-x64" => machine.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64")?.GetValue("Installed") is int x64 && x64 == 1,
                "vcredist-x86" => machine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x86")?.GetValue("Installed") is int x86 && x86 == 1,
                "directx" => File.Exists(Path.Combine(SystemTools.SystemDirectory(), "d3dx9_43.dll")),
                _ => false,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    /// <summary>O nome de cada programa em Programas e Recursos da máquina, nas duas visões (64 bits e WOW6432Node).</summary>
    private static List<string> InstalledProgramNames()
    {
        var names = new List<string>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var uninstall = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var key = uninstall.OpenSubKey(name);
                        if (key?.GetValue("DisplayName") is string display) names.Add(display);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return names;
    }

    private sealed class LocalFiles : WingetLocator.IFileSystem
    {
        public IEnumerable<string> Directories(string path) => Directory.EnumerateDirectories(path).ToArray();
        public bool FileExists(string path) => File.Exists(path);
        public bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }

    public string? FindWinget() => WingetLocator.Find(new LocalFiles(),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public int InstallPackage(string wingetPath, string packageId) =>
        WindowsProcessRunner.Run(WingetLocator.InstallStartInfo(wingetPath, packageId), TimeSpan.FromMinutes(15)).ExitCode;

    public CleanupSummary QuarantineTemporaryFiles(ChangeRecorder recorder)
    {
        var now = DateTimeOffset.UtcNow;
        var engine = new NexCleanQuarantineEngine(RestoreRuntime.QuarantineRoot, recorder);
        var scan = engine.Scan(now);
        if (scan.Candidates.Count == 0) return new CleanupSummary(0, 0, 0);
        var run = engine.Quarantine(scan, scan.Candidates.Select(candidate => candidate.Id).ToArray(), confirmed: true, dryRun: false, now);
        var moved = run.Actions.Where(action => action.Status is NexCleanActionStatus.Deleted or NexCleanActionStatus.Quarantined).Select(action => action.CandidateId).ToHashSet();
        return new CleanupSummary(moved.Count, scan.Candidates.Where(candidate => moved.Contains(candidate.Id)).Sum(candidate => candidate.Bytes),
            run.Actions.Count(action => action.Status == NexCleanActionStatus.Failed));
    }

    public CleanupSummary DeleteUpdateDownloadCache() => UpdateCacheCleanup.Run(new WmiServiceControl(), DeleteDownloadFolder);

    private static CleanupSummary DeleteDownloadFolder()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download");
        if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return new CleanupSummary(0, 0, 0);
        int files = 0, failures = 0;
        long bytes = 0;
        var pending = new Stack<string>();
        pending.Push(root);
        var cutoff = DateTime.UtcNow.AddMinutes(-10);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            IEnumerable<FileSystemInfo> entries;
            try { entries = new DirectoryInfo(directory).EnumerateFileSystemInfos().ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures++; continue; }
            foreach (var entry in entries)
            {
                // Nunca segue atalhos de pasta: só apaga o que está fisicamente dentro do cache.
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (entry is DirectoryInfo child) { pending.Push(child.FullName); continue; }
                if (entry is not FileInfo file || file.LastWriteTimeUtc > cutoff) continue;
                try
                {
                    var length = file.Length;
                    file.Delete();
                    files++;
                    bytes += length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures++; }
            }
        }
        return new CleanupSummary(files, bytes, failures);
    }

    public IReadOnlyDictionary<string, double?> MeasureDnsLatency(IReadOnlyCollection<string> providerIds)
    {
        var result = new Dictionary<string, double?>(StringComparer.Ordinal);
        using var ping = new Ping();
        foreach (var provider in providerIds)
        {
            var address = NexDnsOptimizationEngine.GetProviderAddresses(provider)?.FirstOrDefault();
            if (address is null) { result[provider] = null; continue; }
            var times = new List<long>();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var reply = ping.Send(address, 1000);
                    if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
                }
                catch (PingException) { }
            }
            result[provider] = times.Count == 0 ? null : times.OrderBy(time => time).ElementAt(times.Count / 2);
        }
        return result;
    }

    public bool FlushDnsCache() => new WindowsNexDnsCacheBackend().Flush();

    public bool CreatePowerScheme(string schemeGuid) =>
        WindowsProcessRunner.Run(SystemTools.StartInfo("powercfg.exe",
            new[] { "-duplicatescheme", schemeGuid, schemeGuid }), TimeSpan.FromSeconds(30)).ExitCode == 0;

    public ProcessResult RunIntegrityScan()
    {
        var info = SystemTools.StartInfo("sfc.exe", new[] { "/scannow" });
        info.StandardOutputEncoding = Encoding.Unicode;
        return WindowsProcessRunner.Run(info, TimeSpan.FromMinutes(60));
    }

    private static string RequireLog(string log) =>
        TweakCatalog.EventLogs.FirstOrDefault(known => known == log) ?? throw new InvalidOperationException("Log fora do catálogo.");

    public long? EventLogBytes(string log)
    {
        var result = WindowsProcessRunner.Run(SystemTools.StartInfo("wevtutil.exe", new[] { "gli", RequireLog(log) }), TimeSpan.FromSeconds(30));
        var match = Regex.Match(result.Output, @"fileSize:\s*(\d+)", RegexOptions.CultureInvariant);
        return result.ExitCode == 0 && match.Success ? long.Parse(match.Groups[1].Value) : null;
    }

    public string PrepareLogFolder(DateTimeOffset now)
    {
        var logs = ProtectedFolders.EnsureLogsFolder();
        var folder = Path.Combine(logs, now.ToLocalTime().ToString("yyyy-MM-dd"));
        // Nunca sobrescreve cópias de uma execução anterior no mesmo dia.
        if (Directory.Exists(folder)) folder += "-" + now.ToLocalTime().ToString("HHmmss");
        Directory.CreateDirectory(folder);
        return folder;
    }


    public long? ExportEventLog(string log, string destination)
    {
        if (File.Exists(destination)) return null;
        var result = WindowsProcessRunner.Run(SystemTools.StartInfo("wevtutil.exe", new[] { "epl", RequireLog(log), destination }), TimeSpan.FromMinutes(5));
        if (result.ExitCode != 0 || !File.Exists(destination)) return null;
        var length = new FileInfo(destination).Length;
        return length > 0 ? length : null;
    }

    public bool ClearEventLog(string log) =>
        WindowsProcessRunner.Run(SystemTools.StartInfo("wevtutil.exe", new[] { "cl", RequireLog(log) }), TimeSpan.FromMinutes(2)).ExitCode == 0;
}

/// <summary>Lê o perfil do PC para as condições das etapas. Somente leitura; qualquer leitura que falhe vira o valor mais cauteloso.</summary>
public static class MachineProfileProbe
{
    public static MachineProfile Read(IReadOnlyList<CustomGame> customGames, ISystemStateAccessor accessor, INexDnsBackend dnsBackend)
    {
        var systemDrive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
        long total = 0, free = 0;
        try
        {
            var drive = new DriveInfo(systemDrive + @"\");
            total = drive.TotalSize;
            free = drive.AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }

        var interfaces = ActiveInterfaces();
        // Cada jogo entra com o "pacote" inteiro (ex.: VALORANT.exe, que abre o VALORANT-Win64-Shipping.exe).
        var gamePaths = Try(() => GameLibrary.Scan(customGames).SelectMany(GameLibrary.PackageExecutables)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()) ?? Array.Empty<string>();
        return new MachineProfile
        {
            EdgeInstalled = Try(() => new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.LocalApplicationData }.Any(root => File.Exists(Path.Combine(
                Environment.GetFolderPath(root), @"Microsoft\Edge\Application\msedge.exe")))),
            AmdSurveyVerified = Try(() => BackgroundInventory.VerifiedService("AUEPLauncher")),
            IntelAgentVerified = Try(() => BackgroundInventory.VerifiedService("IntelTelemetryAgent")),
            CoworkVerified = Try(() => BackgroundInventory.AutomaticServiceCandidates(new[] { "CoworkVMService" })
                .Any(BackgroundInventory.VerifiedService)),
            AppleTaskVerified = Try(BackgroundInventory.AppleRegistered),
            SteamInstalled = Try(() => SteamInfo.SteamPath() is { Length: > 0 } folder &&
                File.Exists(Path.Combine(folder, "steam.exe"))),
            HasSsd = Try(() =>
            {
                using var query = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
                    "SELECT DeviceId FROM MSFT_PhysicalDisk WHERE MediaType = 4");
                using var disks = query.Get();
                return disks.Count > 0;
            }),
            HasBattery = HasBattery(),
            CpuName = Try(() =>
            {
                using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                return (cpu?.GetValue("ProcessorNameString") as string)?.Trim();
            }),
            GpuVendors = GpuVendors(),
            GpuNames = (Try(() => Dxgi.Enumerate()) ?? new List<Dxgi.Adapter>()).Select(a => a.Description).ToArray(),
            WindowsBuild = WindowsBuild(),
            SystemProtectionOn = SystemProtection(),
            HagsSupported = HardwareScheduling.Supported(),
            BitLockerOn = BitLocker(systemDrive),
            RamBytes = Optimizer.MemoryStatus().Total,
            LogicalProcessors = Environment.ProcessorCount,
            SystemDrive = systemDrive,
            SystemDriveTotalBytes = total,
            SystemDriveFreeBytes = free,
            SystemPagefileAllocatedBytes = PagefileAllocated(systemDrive),
            ActivePowerScheme = Try(() => accessor.Read(WindowsTweaks.ActivePowerSchemeTarget).Data?.ToLowerInvariant()),
            HighPerformanceSchemeExists = Try(() =>
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\" + CatalogTargets.HighPerformanceScheme);
                return key is not null;
            }),
            UltimatePerformanceSchemeExists = Try(() =>
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\" + CatalogTargets.UltimatePerformanceScheme);
                return key is not null;
            }),
            ActiveInterfaceGuids = interfaces,
            DnsAdapters = Try(() => dnsBackend.CaptureIpv4Adapters().Select(adapter => adapter.InterfaceAlias).ToArray()) ?? Array.Empty<string>(),
            AmdDisplayIndexes = ClassIndexes(CatalogTargets.DisplayClass, key =>
                (key.GetValue("ProviderName") as string ?? "") is var provider &&
                (provider.Contains("AMD", StringComparison.OrdinalIgnoreCase) || provider.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase))),
            PhysicalNetworkIndexes = ClassIndexes(CatalogTargets.NetworkClass, key =>
                key.GetValue("NetCfgInstanceId") is string id && interfaces.Contains(id, StringComparer.OrdinalIgnoreCase) &&
                key.GetValue("Characteristics") is int characteristics && (characteristics & 0x4) != 0),
            // Palavras-chave padrão do NDIS ("1" = ligado; ausente = o driver não oferece Wake-on-LAN).
            WakeOnLanNetworkIndexes = ClassIndexes(CatalogTargets.NetworkClass, key =>
                key.GetValue("NetCfgInstanceId") is string id && interfaces.Contains(id, StringComparer.OrdinalIgnoreCase) &&
                (key.GetValue("*WakeOnMagicPacket") as string ?? "0") is var magic && (key.GetValue("*WakeOnPattern") as string ?? "0") is var pattern &&
                (magic.Trim() != "0" || pattern.Trim() != "0")),
            GameExecutables = gamePaths.Select(path => Path.GetFileName(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            GamePaths = gamePaths,
            Valorant = ValorantPlaytime.Read(),
        };
    }

    private static T? Try<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception) { return default; }
    }

    /// <summary>Sem resposta do WMI, trata como notebook: menos ajustes, nunca plano de energia forçado.</summary>
    private static bool HasBattery()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Battery");
            using var results = searcher.Get();
            return results.Count > 0;
        }
        catch (Exception) { return true; }
    }

    private static string[] GpuVendors() =>
        (Try(() => Dxgi.Enumerate()) ?? new List<Dxgi.Adapter>()).Select(adapter => adapter.VendorId switch
        {
            0x10DE => "NVIDIA",
            0x1002 or 0x1022 => "AMD",
            0x8086 => "Intel",
            _ => "",
        }).Where(vendor => vendor.Length > 0).Distinct().ToArray();

    private static int WindowsBuild()
    {
        var build = Try(() =>
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return key?.GetValue("CurrentBuild") as string;
        });
        return int.TryParse(build, out var number) ? number : Environment.OSVersion.Version.Build;
    }

    private static bool? SystemProtection()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");
            if (key is null) return null;
            if (key.GetValue("DisableSR") is int disabled && disabled == 1) return false;
            return key.GetValue("RPSessionInterval") is int interval ? interval > 0 : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>BitLocker do disco do sistema agora (o gravador do BCD consulta antes de cada gravação, inclusive na restauração).</summary>
    public static bool? SystemDriveBitLocker() =>
        BitLocker((Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\'));

    /// <summary>Falso só quando o BitLocker não existe ou está desligado; ligado, suspenso ou ilegível = não confirmado.</summary>
    private static bool? BitLocker(string systemDrive)
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume"));
            foreach (ManagementObject volume in searcher.Get())
                using (volume)
                    if (string.Equals(volume["DriveLetter"] as string, systemDrive, StringComparison.OrdinalIgnoreCase))
                        return Convert.ToUInt32(volume["ProtectionStatus"] ?? 2u) switch { 0 => false, 1 => true, _ => null };
            return false;
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.InvalidNamespace) { return false; }
        catch (Exception) { return null; }
    }

    private static long PagefileAllocated(string systemDrive)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AllocatedBaseSize FROM Win32_PageFileUsage");
            long total = 0;
            foreach (ManagementObject usage in searcher.Get())
                using (usage)
                    if ((usage["Name"] as string ?? "").StartsWith(systemDrive, StringComparison.OrdinalIgnoreCase))
                        total += Convert.ToInt64(usage["AllocatedBaseSize"] ?? 0u) * 1024 * 1024;
            return total;
        }
        catch (Exception) { return 0; }
    }

    private static string[] ActiveInterfaces()
    {
        try
        {
            using var parameters = Registry.LocalMachine.OpenSubKey(CatalogTargets.TcpipInterfaces["HKEY_LOCAL_MACHINE\\".Length..]);
            var known = parameters?.GetSubKeyNames() ?? Array.Empty<string>();
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                                  adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                                  adapter.GetIPProperties().GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
                .Select(adapter => known.FirstOrDefault(name => name.Equals(adapter.Id, StringComparison.OrdinalIgnoreCase)))
                .Where(name => name is not null).Select(name => name!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private static string[] ClassIndexes(string location, Func<RegistryKey, bool> keep)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(location["HKEY_LOCAL_MACHINE\\".Length..]);
            if (key is null) return Array.Empty<string>();
            return key.GetSubKeyNames().Where(name => Regex.IsMatch(name, @"^\d{4}$")).Where(name =>
            {
                try
                {
                    using var child = key.OpenSubKey(name);
                    return child is not null && keep(child);
                }
                catch (Exception) { return false; }
            }).ToArray();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }
}

/// <summary>Suporte ao agendamento de GPU por hardware, perguntado ao driver (D3DKMT, WDDM 2.7). Somente leitura.</summary>
internal static class HardwareScheduling
{
    private const int KmtqaiTypeWddm27Caps = 70;

    [StructLayout(LayoutKind.Sequential)]
    private struct EnumAdapters2 { public uint NumAdapters; public IntPtr Adapters; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterInfo { public uint Adapter; public uint LuidLow; public int LuidHigh; public uint NumOfSources; public int PrecisePresentRegionsPreferred; }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryAdapterInfo { public uint Adapter; public int Type; public IntPtr PrivateDriverData; public uint PrivateDriverDataSize; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CloseAdapter { public uint Adapter; }

    [DllImport("gdi32.dll")] private static extern int D3DKMTEnumAdapters2(ref EnumAdapters2 request);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref QueryAdapterInfo request);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref CloseAdapter request);

    public static bool Supported()
    {
        try
        {
            var request = new EnumAdapters2();
            if (D3DKMTEnumAdapters2(ref request) != 0 || request.NumAdapters == 0) return false;
            var size = Marshal.SizeOf<AdapterInfo>();
            var buffer = Marshal.AllocHGlobal(size * (int)request.NumAdapters);
            var caps = Marshal.AllocHGlobal(sizeof(uint));
            try
            {
                request.Adapters = buffer;
                if (D3DKMTEnumAdapters2(ref request) != 0) return false;
                var supported = false;
                for (var index = 0; index < request.NumAdapters; index++)
                {
                    var adapter = Marshal.PtrToStructure<AdapterInfo>(buffer + index * size);
                    Marshal.WriteInt32(caps, 0);
                    var query = new QueryAdapterInfo { Adapter = adapter.Adapter, Type = KmtqaiTypeWddm27Caps, PrivateDriverData = caps, PrivateDriverDataSize = sizeof(uint) };
                    if (D3DKMTQueryAdapterInfo(ref query) == 0 && (Marshal.ReadInt32(caps) & 1) != 0) supported = true;
                    var close = new CloseAdapter { Adapter = adapter.Adapter };
                    D3DKMTCloseAdapter(ref close);
                }
                return supported;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                Marshal.FreeHGlobal(caps);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException) { return false; }
    }
}

/// <summary>Parar e iniciar wuauserv/BITS pelo WMI (Win32_Service), sem programa externo. Só os serviços da limpeza.</summary>
public sealed class WmiServiceControl : IServiceControl
{
    private static ManagementObject? Service(string name)
    {
        if (!UpdateCacheCleanup.Services.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Serviço fora da limpeza.");
        using var searcher = new ManagementObjectSearcher(@"root\cimv2", $"SELECT Name, State FROM Win32_Service WHERE Name = '{name}'");
        foreach (ManagementObject service in searcher.Get()) return service;
        return null;
    }

    public bool? IsRunning(string service)
    {
        try
        {
            using var found = Service(service);
            return found?["State"] is string state ? state.Equals("Running", StringComparison.OrdinalIgnoreCase)
                ? true : state.Equals("Stopped", StringComparison.OrdinalIgnoreCase) ? false : null : null;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { return null; }
    }

    public bool Stop(string service) => Change(service, "StopService", running: false);

    public bool Start(string service) => Change(service, "StartService", running: true);

    private bool Change(string service, string method, bool running)
    {
        try
        {
            using (var found = Service(service))
            {
                if (found is null) return false;
                found.InvokeMethod(method, null);
            }
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline)
            {
                if (IsRunning(service) == running) return true;
                Thread.Sleep(250);
            }
            return false;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Nomes dos valores de uma chave do HKLM (visão de 64 bits). Somente leitura; chave ausente = lista vazia.</summary>
public static class WindowsRegistryListing
{
    public static IReadOnlyList<string> ValueNames(string location)
    {
        const string prefix = @"HKEY_LOCAL_MACHINE\";
        if (!location.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Só o HKLM é listado.");
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(location[prefix.Length..], writable: false);
        return key?.GetValueNames() ?? Array.Empty<string>();
    }
}
