using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Lado I/O do diagnóstico: lê a máquina e entrega os achados pela parte pura (<see cref="PcDiagnostics"/>). Só leitura,
/// sem administrador, nunca executa nada. Cada leitura tem o próprio try: a que falhar vira "não lido", não derruba as outras.
/// 3 Dez 2026: + log Sistema (telas azuis, desligamentos, WHEA), dispositivos com erro, driver da rede em uso, Hz do
/// monitor e TPM/Secure Boot.
/// </summary>
public static class PcDiagnosticsCollector
{
    /// <summary>Só a contagem da inicialização (barata): usada com o diagnóstico guardado.</summary>
    public static int EnabledStartupCount()
    {
        try { return StartupManager.List().Count(e => e.Enabled); } catch { return 0; }
    }

    /// <summary>Lê o PC e devolve os achados do diagnóstico, pior primeiro.</summary>
    public static IReadOnlyList<DiagnosticFinding> Collect()
    {
        IReadOnlyList<MemoryModuleReading> modules;
        try { modules = ReadMemoryModules(); } catch { modules = System.Array.Empty<MemoryModuleReading>(); }
        int startup;
        try { startup = StartupManager.List().Count(e => e.Enabled); } catch { startup = 0; }
        return PcDiagnostics.Analyze(new DiagnosticsInput(modules, startup,
            Try(ReadStability), Try(ReadDeviceProblems), Try(ReadNetworkDriver), Try(ReadMonitor), Try(ReadSecurity),
            Try(ReadGpuDrivers), Try(ReadInput), DateTime.Now, ReadBackgroundCapture(), ReadPowerScheme(), ValorantConfig.Read(), FortniteConfig.Read(), IntegratedOnlySafe(), ReadVideoEncoder()));
    }

    /// <summary>Compressão de vídeo da placa (Media Foundation) + nome do processador; nulo no que não deu para ler.</summary>
    private static VideoEncoderReading ReadVideoEncoder()
    {
        int? count;
        try { count = VideoEncoderProbe.HardwareH264Count(); } catch { count = null; }
        string? cpu;
        try { cpu = DiagnosticShortcuts.CpuName()?.Trim(); } catch { cpu = null; }
        return new VideoEncoderReading(count is { } n ? n > 0 : null, cpu);
    }

    /// <summary>
    /// Achados do VALORANT lidos agora (arquivos pequenos + modo da tela: barato). Refeitos a cada abertura, mesmo com o
    /// diagnóstico guardado: o jogador muda o menu do jogo entre uma abertura e outra. Só leitura.
    /// </summary>
    public static IReadOnlyList<DiagnosticFinding> GameFindings()
    {
        bool? bitLocker;
        try { bitLocker = MachineProfileProbe.SystemDriveBitLocker(); } catch { bitLocker = null; }
        if (PcDiagnostics.BitLockerPreview) bitLocker = true;
        try { return PcDiagnostics.AnalyzeBitLocker(bitLocker).Concat(PcDiagnostics.AnalyzeValorant(ValorantConfig.Read(), Try(ReadMonitor)))
            .Concat(PcDiagnostics.AnalyzeFortnite(FortniteConfig.Read(), Try(ReadMonitor), IntegratedOnlySafe())).ToList(); }
        catch { return System.Array.Empty<DiagnosticFinding>(); }
    }

    /// <summary>Modo atual da tela (para comparar com a trava de FPS dos jogos); nulo se não deu para ler.</summary>
    public static MonitorReading? CurrentMonitor() => Try(ReadMonitor);

    private static bool IntegratedOnlySafe() { try { return TimerTuning.IntegratedGraphicsOnly; } catch { return false; } }

    // ---------------- Barra de Jogo e plano de energia ----------------

    /// <summary>"Gravar o que aconteceu" ligado (e a captura de jogos ligada); nulo quando não deu para ler.</summary>
    private static bool? ReadBackgroundCapture()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(QuickFixRunner.GameDvrKey);
            if (key is null) return false;
            bool historical = key.GetValue("HistoricalCaptureEnabled") is int h && h != 0;
            bool capture = key.GetValue("AppCaptureEnabled") is not int a || a != 0;
            return historical && capture;
        }
        catch { return null; }
    }

    private static string? ReadPowerScheme()
    {
        try { return QuickFixRunner.ActiveScheme()?.ToString(); } catch { return null; }
    }

    // ---------------- Driver de vídeo ----------------

    private static IReadOnlyList<GpuDriverReading> ReadGpuDrivers()
    {
        var list = new List<GpuDriverReading>();
        using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController");
        foreach (ManagementBaseObject v in searcher.Get())
        {
            var name = v["Name"]?.ToString()?.Trim() ?? "";
            var pnp = v["PNPDeviceID"]?.ToString() ?? "";
            // Adaptadores virtuais (área de trabalho remota, captura, espelhamento) não são placa de vídeo.
            if (name.Length == 0 || !pnp.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("Básico", StringComparison.OrdinalIgnoreCase) && !name.Contains("Basic", StringComparison.OrdinalIgnoreCase))
                continue;
            DateTime? date = null;
            try { if (v["DriverDate"] is string raw && raw.Length >= 8) date = ManagementDateTimeConverter.ToDateTime(raw); } catch { }
            bool basic = name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("Vídeo Básico", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("Video Básico", StringComparison.OrdinalIgnoreCase);
            list.Add(new GpuDriverReading(name, v["DriverVersion"]?.ToString(), date, basic));
        }
        return list;
    }

    // ---------------- Mouse e teclado (configurações desta conta) ----------------

    private static InputReading ReadInput()
    {
        bool? precision = null, filter = null, stickyHotkey = null, filterHotkey = null;
        using (var mouse = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse"))
            if (mouse?.GetValue("MouseSpeed")?.ToString() is { } speed) precision = speed.Trim() != "0";
        using (var sticky = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Accessibility\StickyKeys"))
            if (int.TryParse(sticky?.GetValue("Flags")?.ToString(), out var f)) stickyHotkey = (f & 0x4) != 0; // SKF_HOTKEYACTIVE
        using (var response = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Accessibility\Keyboard Response"))
            if (int.TryParse(response?.GetValue("Flags")?.ToString(), out var f))
            {
                filter = (f & 0x1) != 0;        // FKF_FILTERKEYSON
                filterHotkey = (f & 0x4) != 0;  // FKF_HOTKEYACTIVE
            }
        return new InputReading(precision, filter, stickyHotkey, filterHotkey);
    }

    private static T? Try<T>(Func<T?> read) where T : class
    {
        try { return read(); } catch { return null; }
    }

    private static IReadOnlyList<MemoryModuleReading> ReadMemoryModules()
    {
        var list = new List<MemoryModuleReading>();
        using var searcher = new ManagementObjectSearcher(
            "SELECT Capacity, Speed, ConfiguredClockSpeed, PartNumber, DeviceLocator, BankLabel FROM Win32_PhysicalMemory");
        foreach (ManagementBaseObject m in searcher.Get())
        {
            long ToLong(string k) { try { return Convert.ToInt64(m[k] ?? 0L); } catch { return 0; } }
            int ToInt(string k) { try { return Convert.ToInt32(m[k] ?? 0); } catch { return 0; } }
            string ToStr(string k) => m[k]?.ToString() ?? "";
            list.Add(new MemoryModuleReading(ToLong("Capacity"), ToInt("ConfiguredClockSpeed"), ToInt("Speed"),
                PcDiagnostics.SpeedFromPartNumber(ToStr("PartNumber")),
                PcDiagnostics.ChannelFromLocator(ToStr("DeviceLocator")) ?? PcDiagnostics.ChannelFromLocator(ToStr("BankLabel"))));
        }
        return list;
    }

    // ---------------- Log Sistema ----------------

    /// <summary>Até 30 dias; o período real é o que o log cobre (o mais antigo registro dentro da janela).</summary>
    private static readonly TimeSpan StabilityWindow = TimeSpan.FromDays(30);

    private static StabilityReading? ReadStability()
    {
        var now = DateTime.Now;
        DateTime? oldest = null;
        using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName) { ReverseDirection = false }))
        using (var first = reader.ReadEvent())
            oldest = first?.TimeCreated;
        if (oldest is null) return null;
        var coverage = now - oldest.Value;
        if (coverage > StabilityWindow) coverage = StabilityWindow;
        if (coverage < TimeSpan.Zero) coverage = TimeSpan.Zero;
        long ms = (long)StabilityWindow.TotalMilliseconds;
        string Recent(string inner) => $"*[System[{inner} and TimeCreated[timediff(@SystemTime) <= {ms}]]]";

        int blue = Count(Recent("Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001"));
        int shutdowns = Count(Recent("Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41"));
        int whea = Count(Recent("Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2)"));
        return new StabilityReading(coverage, blue, shutdowns, whea);
    }

    private static int Count(string xpath)
    {
        int n = 0;
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath));
        for (EventRecord? e = reader.ReadEvent(); e is not null && n < 999; e = reader.ReadEvent())
        {
            e.Dispose();
            n++;
        }
        return n;
    }

    // ---------------- Gerenciador de Dispositivos ----------------

    private static IReadOnlyList<DeviceProblem> ReadDeviceProblems()
    {
        var list = new List<DeviceProblem>();
        using var searcher = new ManagementObjectSearcher("SELECT Name, ConfigManagerErrorCode, Present FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0");
        foreach (ManagementBaseObject d in searcher.Get())
        {
            if (d["Present"] is bool present && !present) continue;
            int code = 0;
            try { code = Convert.ToInt32(d["ConfigManagerErrorCode"] ?? 0); } catch { }
            var name = d["Name"]?.ToString();
            list.Add(new DeviceProblem(string.IsNullOrWhiteSpace(name) ? "Dispositivo desconhecido" : name.Trim(), code));
        }
        return list;
    }

    // ---------------- Rede em uso ----------------

    /// <summary>A placa física, ligada e com gateway (a que leva à internet), e o fabricante do driver dela.</summary>
    private static NetworkDriverReading? ReadNetworkDriver()
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet)
            .FirstOrDefault(n => n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any) &&
                                                                              !g.Address.ToString().StartsWith("0.")));
        if (nic is null) return null;
        string? pnp = null;
        using (var adapters = new ManagementObjectSearcher(
                   $"SELECT PNPDeviceID FROM Win32_NetworkAdapter WHERE GUID = '{nic.Id.Replace("'", "")}'"))
            foreach (ManagementBaseObject a in adapters.Get()) pnp = a["PNPDeviceID"]?.ToString();
        if (string.IsNullOrWhiteSpace(pnp)) return null;
        using var drivers = new ManagementObjectSearcher(
            $"SELECT DriverProviderName, DriverVersion FROM Win32_PnPSignedDriver WHERE DeviceID = '{pnp.Replace("\\", "\\\\").Replace("'", "")}'");
        foreach (ManagementBaseObject d in drivers.Get())
            return new NetworkDriverReading(nic.Description, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                d["DriverProviderName"]?.ToString() ?? "", d["DriverVersion"]?.ToString());
        return null;
    }

    // ---------------- Monitor principal ----------------

    /// <summary>Também usada pelas Peças recomendadas (monitor de 60 Hz → sugestão de 144 Hz).</summary>
    internal static MonitorReading? ReadMonitor()
    {
        var current = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(null, -1, ref current) || current.DisplayFrequency <= 1) return null;
        int max = 0;
        var mode = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
        for (int i = 0; i < 2000 && EnumDisplaySettings(null, i, ref mode); i++)
            if (mode.PelsWidth == current.PelsWidth && mode.PelsHeight == current.PelsHeight && mode.DisplayFrequency > max)
                max = mode.DisplayFrequency;
        return new MonitorReading(current.PelsWidth, current.PelsHeight, current.DisplayFrequency, max);
    }

    // ---------------- TPM e Secure Boot ----------------

    /// <summary>TPM e Secure Boot, também usados pela página Anti-Cheat.</summary>
    public static SecurityReading ReadSecurityPublic() => ReadSecurity();

    private static SecurityReading ReadSecurity()
    {
        int? tpm = null;
        try
        {
            var info = new TbsDeviceInfo();
            uint rc = Tbsi_GetDeviceInfo((uint)Marshal.SizeOf<TbsDeviceInfo>(), ref info);
            tpm = rc == 0 ? (info.TpmVersion == 2 ? 2 : info.TpmVersion == 1 ? 1 : (int?)null)
                : rc == 0x8028400F /* TBS_E_TPM_NOT_FOUND */ ? 0 : null;
        }
        catch { }
        bool? secureBoot = null;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (key?.GetValue("UEFISecureBootEnabled") is int v) secureBoot = v == 1;
        }
        catch { }
        return new SecurityReading(tpm, secureBoot);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TbsDeviceInfo { public uint StructVersion, TpmVersion, TpmInterfaceType, TpmImpRevision; }

    [DllImport("tbs.dll")]
    private static extern uint Tbsi_GetDeviceInfo(uint size, ref TbsDeviceInfo info);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public int ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);
}
