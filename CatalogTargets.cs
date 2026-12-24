namespace ResetExplode;

/// <summary>
/// Todos os alvos exatos do catálogo de ajustes (docs/superpowers/specs/2026-11-23-catalogo-de-ajustes.md),
/// inclusive os dos itens que ainda não têm botão. Serve a dois propósitos:
/// a leitura inicial guarda o original de cada um (100% do que o app pode vir a mexer), e a lista permitida
/// da restauração só aceita gravar nestes alvos (mais os padrões dinâmicos de <see cref="RestoreAllowList"/>).
/// Puro: nenhum acesso ao Windows.
/// </summary>
public static class CatalogTargets
{
    public const string HighPerformanceScheme = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    /// <summary>Plano "Desempenho máximo" (oculto; destravado com -duplicatescheme). Aplicado só em PC de mesa.</summary>
    public const string UltimatePerformanceScheme = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    public const string HibernateLocation = "hibernate";
    public const string PagefileLocation = "sistema";
    public const string BootEntry = "{current}";

    public const string StoreState = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\";
    public const string AppleTask = @"AppleInc.AppleDevices_nzyj5cx40ttqa\AppleInc.AppleDevices.AppleMobileDeviceLauncher";
    public static bool ValidOption(ChangeTarget t) => t.Kind == ChangeKind.DeviceOption &&
        (t.Name == null && t.Location is "fast-start" or "compression" ||
         t.Name is "*EEE" or "*SelectiveSuspend" && Guid.TryParseExact(t.Location, "D", out _));
    public const string EdgePolicy = Hkcu + @"Software\Policies\Microsoft\Edge";
    public const string DiagnosticsKey = Hklm + @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
    private const string Hkcu = @"HKEY_CURRENT_USER\";
    private const string Hklm = @"HKEY_LOCAL_MACHINE\";
    private const string SystemProfile = Hklm + @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string TcpipParameters = Hklm + @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";
    public const string TcpipInterfaces = TcpipParameters + @"\Interfaces";
    public const string IfeoRoot = Hklm + @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    public const string DisplayClass = Hklm + @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    public const string NetworkClass = Hklm + @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

    /// <summary>Subgrupo e configuração do powercfg (GUIDs) que o catálogo altera.</summary>
    public static readonly IReadOnlyDictionary<string, (string Subgroup, string Setting)> PowerSettings =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["tela"] = ("7516b95f-f776-4464-8c53-06167f40cc99", "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e"),
            ["suspensao"] = ("238c9fa8-0aad-41ed-83f4-97be242c8f20", "29f6c1db-86da-48c5-9fdb-f2b67b1f44da"),
            ["wifi"] = ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a"),
            ["usb-seletiva"] = ("2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226"),
            ["pcie-aspm"] = ("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5"),
            // Subgrupo Processador (54533251-...): núcleos mínimos desestacionados (core parking), modo de boost e
            // preferência de energia (EPP). Só na tomada (AC), como os demais itens de energia fina.
            ["core-parking-min"] = ("54533251-82be-4824-96c1-47b60b740d00", "0cc5b647-c1df-4637-891a-dec35c318583"),
            ["boost-mode"] = ("54533251-82be-4824-96c1-47b60b740d00", "be337238-0d82-4146-a960-4f3749d470c7"),
            ["epp"] = ("54533251-82be-4824-96c1-47b60b740d00", "36687f9e-e3a5-4dbf-b1dc-15eb381c6863"),
        };

    /// <summary>Onde o Windows guarda a pausa das atualizações (Configurações ou outro otimizador).</summary>
    public const string WindowsUpdateUxSettings = Hklm + @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

    public static readonly IReadOnlyList<string> WindowsUpdatePauseValues = new[]
    {
        "PauseUpdatesExpiryTime", "PauseUpdatesStartTime", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime",
        "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime",
    };

    /// <summary>
    /// Serviços que o catálogo muda de tipo de início (1.6, 1.11, 2.4, 2.7). UsoSvc e WaaSMedicSvc não são mais
    /// desativados, mas ficam aqui: o "Religar" os põe no padrão do Windows e diários antigos os têm.
    /// </summary>
    public static readonly IReadOnlyList<string> Services = new[]
    {
        "DiagTrack", "dmwappushservice",
        "wuauserv", "UsoSvc", "WaaSMedicSvc",
        "NvTelemetryContainer", "IntelTelemetryAgent", "AUEPLauncher", "CoworkVMService",
        "MapsBroker", "WMPNetworkSvc", "Fax", "RetailDemo", "PhoneSvc", "WalletService",
        "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc",
    };

    public static readonly IReadOnlyList<string> ScheduledTasks = new[]
    {
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
        @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
        @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
        @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
        // 24H2: o ProgramDataUpdater não existe mais (é pulado) e aparece esta.
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
    };

    /// <summary>LegacyComponents é o pai do DirectPlay: ligado antes dele, para cada um voltar sozinho.</summary>
    public static readonly IReadOnlyList<string> WindowsFeatures = new[] { "NetFx3", "LegacyComponents", "DirectPlay" };

    public static readonly IReadOnlyList<string> BootValues = new[] { "useplatformclock", "disabledynamictick" };

    /// <summary>Valores por interface de rede (2.6), em Tcpip\Parameters\Interfaces\{GUID}.</summary>
    public static readonly IReadOnlyList<string> InterfaceTcpValues = new[] { "TcpAckFrequency", "TCPNoDelay", "TcpDelAckTicks" };

    /// <summary>
    /// Alvos fixos do catálogo. <paramref name="activeScheme"/> é o plano ativo na leitura inicial: as configurações
    /// de energia valem para ele e para os planos que o app pode ativar (Alto desempenho e Desempenho máximo).
    /// </summary>
    public static IReadOnlyList<PlannedChange> Fixed(string? activeScheme = null)
    {
        var list = new List<PlannedChange>();
        void Reg(string action, string title, string location, params string[] names)
        {
            foreach (var name in names) list.Add(new PlannedChange(action, title, new ChangeTarget(ChangeKind.RegistryValue, location, name)));
        }
        void Policy(string action, string title, string location, params string[] names)
        {
            foreach (var name in names) list.Add(new PlannedChange(action, title, new ChangeTarget(ChangeKind.PolicyValue, location, name)));
        }

        // 1.5 Visual — perfil "efeitos mínimos" mantendo suavização de fonte e miniaturas.
        Reg("visual", "Efeitos visuais mínimos", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting");
        Reg("visual", "Efeitos visuais mínimos", Hkcu + @"Control Panel\Desktop", "UserPreferencesMask", "DragFullWindows", "FontSmoothing");
        Reg("visual", "Efeitos visuais mínimos", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "IconsOnly");

        // 1.6 Segundo plano e privacidade.
        Reg("privacidade", "Apps em segundo plano", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled");
        Policy("privacidade", "Apps em segundo plano", Hklm + @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground");
        Reg("privacidade", "Bing na busca", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled");
        Policy("privacidade", "Sugestões na busca", Hkcu + @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions");
        Reg("privacidade", "Botão do Copilot", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotButton");
        Policy("privacidade", "Botão do Copilot", Hkcu + @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot");
        Reg("privacidade", "Sugestões e anúncios", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-353694Enabled",
            "SystemPaneSuggestionsEnabled", "SilentInstalledAppsEnabled");
        Reg("privacidade", "Sugestões e anúncios", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
        Policy("privacidade", "Pré-inicialização do Edge", EdgePolicy, "StartupBoostEnabled");
        Policy("privacidade", "Limitar logs de diagnóstico", DiagnosticsKey, "LimitDiagnosticLogCollection");
        Policy("privacidade", "Limitar despejos de memória", DiagnosticsKey, "LimitDumpCollection");
        Reg("privacidade", "Inicialização do Apple Devices", Hkcu + StoreState + AppleTask, "State");
        Policy("privacidade", "Telemetria mínima", Hklm + @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
        Policy("privacidade", "Histórico de atividades", Hklm + @"SOFTWARE\Policies\Microsoft\Windows\System",
            "EnableActivityFeed", "PublishUserActivities", "UploadUserActivities");
        Reg("privacidade", "Integridade de Memória (HVCI) desligada",
            Hklm + @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled");
        foreach (var task in ScheduledTasks)
            list.Add(new PlannedChange("privacidade", "Tarefa de telemetria", new ChangeTarget(ChangeKind.ScheduledTaskState, task)));

        // 1.7 Notificações (a proteção continua ligada).
        Reg("notificacoes", "Notificações", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled");
        Policy("notificacoes", "Avisos da Segurança do Windows",
            Hklm + @"SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications", "DisableEnhancedNotifications");
        foreach (var profile in new[] { "StandardProfile", "PublicProfile", "DomainProfile" })
            Reg("notificacoes", "Avisos do firewall",
                Hklm + @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + profile, "DisableNotifications");

        // 1.8 e 2.5 Energia.
        list.Add(new PlannedChange("energia", "Hibernação", new ChangeTarget(ChangeKind.PowerSetting, HibernateLocation)));
        var schemes = new[] { activeScheme, HighPerformanceScheme, UltimatePerformanceScheme }
            .Where(scheme => !string.IsNullOrWhiteSpace(scheme)).Select(scheme => scheme!.ToLowerInvariant()).Distinct();
        foreach (var scheme in schemes)
        foreach (var (subgroup, setting) in PowerSettings.Values)
            list.Add(new PlannedChange("energia", "Configuração de energia",
                new ChangeTarget(ChangeKind.PowerSetting, PowerSettingLocation(scheme, subgroup, setting), "AC")));
        Reg("energia", "Limitação de energia", Hklm + @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff");

        // 1.9 Pagefile; 1.3 Componentes; 2.8 Boot.
        Reg("jogos", "Steam · renderização web", Hkcu + @"Software\Valve\Steam", "GPUAccelWebViewsV3");
        list.Add(new PlannedChange("pagefile", "TRIM do NTFS", TrimAccessor.Target));
        list.Add(new PlannedChange("pagefile", "Arquivo de paginação", new ChangeTarget(ChangeKind.PagefileSetting, PagefileLocation)));
        foreach (var feature in WindowsFeatures)
            list.Add(new PlannedChange("componentes", "Recurso do Windows", new ChangeTarget(ChangeKind.WindowsFeature, feature)));
        foreach (var value in BootValues)
            list.Add(new PlannedChange("boot", "Inicialização (BCD)", new ChangeTarget(ChangeKind.BootSetting, BootEntry, value)));
        // 2.8 Resolução de timer global: pedidos de timer fino valem para o sistema todo (Win10 2004+). Reversível.
        Reg("boot", "Resolução de timer global", Hklm + @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests");

        // 1.11 Windows Update. As duas políticas da raiz não são mais gravadas, mas diários de versões anteriores as
        // têm: continuam aqui para a restauração aceitá-las. A pausa (UX\Settings) é apagada pelo "Religar".
        Policy("windows-update", "Windows Update", Hklm + @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate", "AUOptions");
        Policy("windows-update", "Windows Update", Hklm + @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate",
            "DoNotConnectToWindowsUpdateInternetLocations", "SetDisableUXWUAccess");
        Reg("windows-update", "Pausa do Windows Update", WindowsUpdateUxSettings, WindowsUpdatePauseValues.ToArray());
        foreach (var service in Services)
            list.Add(new PlannedChange("servicos", "Serviço " + service, new ChangeTarget(ChangeKind.ServiceStartType, service)));

        // 2.1 Jogos (além dos ajustes que já têm botão).
        Policy("jogos", "Game DVR", Hklm + @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR");
        Reg("jogos", "Game DVR", Hkcu + @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled");
        Reg("jogos", "Barra de Jogo", Hkcu + @"Software\Microsoft\GameBar", "ShowStartupPanel", "UseNexusForGameBarEnabled");
        Reg("jogos", "Otimizações de tela cheia", Hkcu + @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", "GameDVR_HonorUserFSEBehaviorMode");
        // 2.1 Teclas de aderência, filtro e alternância (anti-popup no jogo).
        Reg("jogos", "Teclas de acessibilidade", Hkcu + @"Control Panel\Accessibility\StickyKeys", "Flags");
        Reg("jogos", "Teclas de acessibilidade", Hkcu + @"Control Panel\Accessibility\Keyboard Response", "Flags");
        Reg("jogos", "Teclas de acessibilidade", Hkcu + @"Control Panel\Accessibility\ToggleKeys", "Flags");

        // 2.2 Prioridade.
        Reg("prioridade", "Prioridade de jogos (MMCSS)", SystemProfile + @"\Tasks\Games", "GPU Priority", "Priority", "Scheduling Category", "SFIO Priority");
        Reg("prioridade", "Responsividade do sistema", SystemProfile, "SystemResponsiveness", "NetworkThrottlingIndex");
        Reg("prioridade", "MMCSS sem soneca", SystemProfile, "NoLazyMode");
        Reg("prioridade", "Separação de prioridade", Hklm + @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation");

        // 2.4 Vídeo; 2.6 Rede (globais).
        Reg("video", "Tempo de recuperação da GPU", Hklm + @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "TdrDelay", "TdrDdiDelay");
        Reg("rede", "Parâmetros TCP", TcpipParameters, "DefaultTTL", "MaxUserPort", "TcpTimedWaitDelay");

        return list;
    }

    /// <summary>Alvos que dependem do PC: interfaces de rede, adaptadores com DNS, placas de vídeo AMD e de rede.</summary>
    public static IReadOnlyList<PlannedChange> ForMachine(
        IEnumerable<string> interfaceGuids,
        IEnumerable<string> dnsAdapters,
        IEnumerable<string> displayAdapterIndexes,
        IEnumerable<string> networkAdapterIndexes)
    {
        var list = new List<PlannedChange>();
        foreach (var guid in interfaceGuids)
        foreach (var name in InterfaceTcpValues)
            list.Add(new PlannedChange("rede", "TCP da interface", new ChangeTarget(ChangeKind.RegistryValue, TcpipInterfaces + @"\" + guid, name)));
        foreach (var adapter in dnsAdapters)
            list.Add(new PlannedChange("dns", "DNS IPv4 · " + adapter, new ChangeTarget(ChangeKind.Dns, adapter)));
        foreach (var index in displayAdapterIndexes)
            list.Add(new PlannedChange("video", "ULPS da placa AMD", new ChangeTarget(ChangeKind.RegistryValue, DisplayClass + @"\" + index, "EnableUlps")));
        foreach (var index in networkAdapterIndexes)
            list.Add(new PlannedChange("energia", "Economia de energia da placa de rede",
                new ChangeTarget(ChangeKind.RegistryValue, NetworkClass + @"\" + index, "PnPCapabilities")));
        return list;
    }

    /// <summary>Prioridade de CPU dos jogos encontrados (2.3); quem chama já filtrou Riot, anti-cheat e Java.</summary>
    public static IReadOnlyList<PlannedChange> ForGames(IEnumerable<string> executableNames) =>
        executableNames.Select(exe => new PlannedChange("2.3.prioridade", "Prioridade alta · " + exe, IfeoCpuPriority(exe))).ToArray();

    /// <summary>Alvo IFEO de prioridade de CPU de um executável de jogo (2.3).</summary>
    public static ChangeTarget IfeoCpuPriority(string executableName) =>
        new(ChangeKind.IfeoPerfOptions, IfeoRoot + @"\" + executableName + @"\PerfOptions", "CpuPriorityClass");

    public static string PowerSettingLocation(string scheme, string subgroup, string setting) =>
        scheme.ToLowerInvariant() + @"\" + subgroup + @"\" + setting;

    /// <summary>Tudo que a leitura inicial guarda: ajustes com botão + catálogo fixo + alvos do PC, sem repetir alvo.</summary>
    public static IReadOnlyList<PlannedChange> ForBaseline(IEnumerable<PlannedChange> tweakTargets, string? activeScheme,
        IEnumerable<PlannedChange>? machineTargets = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return tweakTargets.Concat(Fixed(activeScheme)).Concat(machineTargets ?? Array.Empty<PlannedChange>())
            .Where(change => seen.Add(change.Target.Key)).ToArray();
    }
}

// Exclusivo do Diagnóstico. Não faz parte das etapas automáticas.
public sealed class AdvancedVideoSetting
{
    public static readonly AdvancedVideoSetting Mpo = new("mpo", "Sobreposição de vídeo (MPO)",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", "5");
    public static readonly AdvancedVideoSetting Wpf = new("wpf", "Aceleração gráfica WPF",
        @"HKEY_CURRENT_USER\Software\Microsoft\Avalon.Graphics", "DisableHWAcceleration", "1");

    private readonly string _id;
    public string Title { get; }
    public ChangeTarget Target { get; }
    public ChangeValue Disabled { get; }

    private AdvancedVideoSetting(string id, string title, string path, string name, string disabled)
    {
        _id = id;
        Title = title;
        Target = new(ChangeKind.RegistryValue, path, name);
        Disabled = ChangeValue.Of(disabled, ChangeDataKinds.DWord);
    }

    public bool Known(ChangeValue value) => value == ChangeValue.Missing || value == Disabled ||
        this == Wpf && value == ChangeValue.Of("0", ChangeDataKinds.DWord);

    public void Toggle(ISystemStateAccessor accessor, ChangeRecorder recorder, ChangeValue expected)
    {
        if (!Known(expected) || accessor.Read(Target) != expected || recorder == ChangeRecorder.Disabled)
            throw new InvalidOperationException("A configuração mudou. Confira o estado atual antes de tentar novamente.");
        var desired = expected == Disabled ? ChangeValue.Missing : Disabled;
        recorder.Run([new PlannedChange("diagnostico." + _id, Title, Target)], () =>
        {
            if (accessor.Read(Target) != expected) throw new InvalidOperationException("O valor de vídeo foi alterado fora do HIDRA.");
            accessor.Write(Target, desired);
            if (accessor.Read(Target) != desired) throw new InvalidOperationException("Não foi possível confirmar a configuração de vídeo.");
        }, accessor);
    }
}
