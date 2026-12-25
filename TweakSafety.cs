using System.IO;

namespace HIDRA;

/// <summary>
/// Regras de segurança que valem para todo o catálogo de ajustes (regras 3 e 4 do catálogo):
/// nada de VBS/HVCI/hypervisor/Secure Boot/TPM, Defender, firewall, UAC, SmartScreen, mitigações de CPU
/// (FeatureSettingsOverride), recursos de virtualização, remoção do pagefile, ou prioridade forçada em jogos da Riot,
/// anti-cheat e Java. Puro: só confere alvos e valores. O teste de guarda passa o catálogo inteiro por aqui.
/// </summary>
public static class TweakSafety
{
    /// <summary>Executáveis que nunca recebem prioridade forçada (IFEO). Trecho do nome, sem diferenciar maiúsculas.</summary>
    public static IReadOnlyList<string> PriorityExcludedTerms { get; } = new[]
    {
        // Jogos da Riot (VALORANT, League) entram desde 3 Dez 2026 (pedido do dono); o cliente e o Vanguard continuam fora.
        "riotclient", "riot client", "leagueclient", "crashhandler", "vanguard", "vgc", "vgk", "vgtray", "easyanticheat", "eac", "eaanticheat",
        "battleye", "beservice", "be_", "faceit", "anticheat", "anti-cheat", "sguard", "ace-", "xigncode", "gameguard",
        "punkbuster", "esea", "nprotect", "ricochet", "javelin", "protected_game", "java.exe", "javaw.exe",
    };

    /// <summary>Nomes genéricos demais para IFEO (a regra vale para qualquer programa com o mesmo nome).</summary>
    private static readonly string[] GenericExecutables =
    {
        "launcher.exe", "game.exe", "start.exe", "client.exe", "app.exe", "main.exe", "play.exe", "setup.exe", "update.exe",
        "updater.exe", "unins000.exe", "crashreporter.exe", "bootstrapper.exe", "steam.exe", "epicgameslauncher.exe",
        "explorer.exe", "svchost.exe", "dwm.exe", "csrss.exe", "lsass.exe", "winlogon.exe", "services.exe", "smss.exe",
        "audiodg.exe", "conhost.exe", "rundll32.exe", "dllhost.exe", "powershell.exe", "cmd.exe", "msmpeng.exe",
        "obs64.exe", "discord.exe", "chrome.exe", "msedge.exe", "firefox.exe", "hidra.exe", "hidra.core.exe",
    };

    private static readonly string[] ForbiddenRegistryFragments =
    {
        @"\DeviceGuard", "HypervisorEnforcedCodeIntegrity", @"\Control\Lsa", @"\SecureBoot", @"\Control\CI",
        @"\Microsoft\Windows Defender\", @"\Policies\Microsoft\Windows Defender\", @"\Services\WinDefend", @"\Services\mpssvc",
        @"\Services\WdNisSvc", @"\Services\Sense", @"\Services\SecurityHealthService", @"\Services\wscsvc", @"\Services\BFE",
        @"CurrentVersion\Policies\System", @"\Windows\System\SmartScreen", @"\SmartScreen", @"\TPM", @"\Control\Session Manager\Memory Management",
        @"\Control\Session Manager\kernel", @"\FirewallRules", @"\Services\vgc", @"\Services\vgk", @"\Services\EasyAntiCheat", @"\Services\BEService",
        // Avisos do firewall (I5) e a política de máquina de apps em segundo plano (I4) saíram do catálogo de vez.
        @"\FirewallPolicy\", @"\Policies\Microsoft\Windows\AppPrivacy",
    };

    /// <summary>Exceções exatas de local que contém um trecho proibido mas só silencia avisos (1.7).</summary>
    private static readonly string[] AllowedNotificationLocations =
    {
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications",
    };

    private static readonly string[] ForbiddenValueNames =
    {
        "FeatureSettingsOverride", "FeatureSettingsOverrideMask", "EnableLUA", "ConsentPromptBehaviorAdmin", "PromptOnSecureDesktop",
        "EnableSmartScreen", "SmartScreenEnabled", "EnableFirewall", "DisableAntiSpyware", "DisableRealtimeMonitoring",
        "EnableVirtualizationBasedSecurity", "RequirePlatformSecurityFeatures", "LsaCfgFlags", "VulnerableDriverBlocklistEnable",
        "Debugger", "GlobalFlag", "VerifierDlls", "MitigationOptions", "PagingFiles", "ClearPageFileAtShutdown",
    };

    private static readonly string[] ForbiddenServices =
    {
        "WinDefend", "WdNisSvc", "WdNisDrv", "WdFilter", "WdBoot", "Sense", "SecurityHealthService", "wscsvc", "mpssvc", "BFE",
        "SgrmBroker", "vgc", "vgk", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "FACEIT", "TrustedInstaller", "Winmgmt",
        "Schedule", "EventLog", "RpcSs", "DcomLaunch", "TPM", "vmcompute", "HvHost", "CryptSvc", "AppIDSvc",
    };

    private static readonly string[] ForbiddenFeatureFragments =
        { "Hyper-V", "HypervisorPlatform", "VirtualMachinePlatform", "Defender", "Containers", "DeviceGuard", "IsolatedUserMode" };

    public static bool ExcludedFromPriority(string? executableName)
    {
        var name = Path.GetFileName(executableName ?? "");
        return name.Length == 0 ||
               PriorityExcludedTerms.Any(term => name.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
               GenericExecutables.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Nulo quando o alvo (e o valor, se dado) é permitido; senão, o motivo.</summary>
    public const string HvciScenario = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";

    public static string? Forbidden(ChangeTarget target, ChangeValue? desired = null)
    {
        switch (target.Kind)
        {
            case ChangeKind.RegistryValue or ChangeKind.PolicyValue or ChangeKind.StartupItem:
                if (ForbiddenValueNames.Contains(target.Name ?? "", StringComparer.OrdinalIgnoreCase)) return "Valor de segurança do Windows: " + target.Name;
                // Exceção cirúrgica: só o pedido de timer global (2.8), que não é de segurança. Qualquer outro valor em
                // Session Manager\kernel continua barrado (lá moram mitigação de CPU e afins).
                var allowedKernelTimer = string.Equals(target.Name, "GlobalTimerResolutionRequests", StringComparison.OrdinalIgnoreCase) &&
                    target.Location.EndsWith(@"\Control\Session Manager\kernel", StringComparison.OrdinalIgnoreCase);
                // Exceção do dono (11 Dez 2026): só o "Enabled" da Integridade de Memória (HVCI), item 1.6, para desligar e o
                // Desfazer religar. O resto de DeviceGuard/VBS continua barrado.
                var allowedHvciSwitch = string.Equals(target.Name, "Enabled", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(target.Location, HvciScenario, StringComparison.OrdinalIgnoreCase);
                if (!allowedKernelTimer && !allowedHvciSwitch &&
                    !AllowedNotificationLocations.Contains(target.Location, StringComparer.OrdinalIgnoreCase) &&
                    ForbiddenRegistryFragments.Any(fragment => target.Location.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
                    return "Chave de segurança do Windows: " + target.Location;
                if (target.Location.Contains("Image File Execution Options", StringComparison.OrdinalIgnoreCase))
                    return "Image File Execution Options só pelo tipo de prioridade de jogo.";
                return null;
            case ChangeKind.IfeoPerfOptions:
            {
                if (!string.Equals(target.Name, "CpuPriorityClass", StringComparison.OrdinalIgnoreCase)) return "Só a prioridade de CPU pode ser ajustada.";
                var location = target.Location;
                const string suffix = @"\PerfOptions";
                if (!location.StartsWith(CatalogTargets.IfeoRoot + @"\", StringComparison.OrdinalIgnoreCase) ||
                    !location.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return "IFEO fora do formato.";
                var exe = location[(CatalogTargets.IfeoRoot.Length + 1)..^suffix.Length];
                if (exe.Contains('\\') || ExcludedFromPriority(exe)) return "Prioridade forçada proibida para " + exe;
                if (desired is { Exists: true } && desired.Data is not ("1" or "2" or "3" or "5" or "6")) return "Prioridade fora do intervalo.";
                return null;
            }
            case ChangeKind.DeviceOption:
                return CatalogTargets.ValidOption(target) ? null : "Opção desconhecida.";
            case ChangeKind.ServiceStartType:
                if (ForbiddenServices.Contains(target.Location, StringComparer.OrdinalIgnoreCase)) return "Serviço de segurança ou de anti-cheat: " + target.Location;
                if (!CatalogTargets.Services.Contains(target.Location, StringComparer.OrdinalIgnoreCase)) return "Serviço fora do catálogo: " + target.Location;
                return null;
            case ChangeKind.BootSetting:
                return target.Location == CatalogTargets.BootEntry && CatalogTargets.BootValues.Contains(target.Name ?? "", StringComparer.OrdinalIgnoreCase)
                    ? null : "Valor do BCD fora do catálogo: " + target.Name;
            case ChangeKind.NtfsTrim:
                return target == TrimAccessor.Target && (desired is null || TrimAccessor.Valid(desired)) ? null : "TRIM inválido.";
            case ChangeKind.PagefileSetting:
                if (desired is null) return null;
                if (!desired.Exists || !PagefileValue.TryParse(desired.Data, out var pagefile)) return "Arquivo de paginação fora do formato.";
                return !pagefile.Automatic && pagefile.Entries.Count == 0 ? "Remover o arquivo de paginação é proibido." : null;
            case ChangeKind.WindowsFeature:
                if (ForbiddenFeatureFragments.Any(fragment => target.Location.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
                    return "Recurso de segurança ou virtualização: " + target.Location;
                return CatalogTargets.WindowsFeatures.Contains(target.Location, StringComparer.OrdinalIgnoreCase) ? null : "Recurso fora do catálogo.";
            case ChangeKind.ScheduledTaskState:
                return CatalogTargets.ScheduledTasks.Contains(target.Location, StringComparer.OrdinalIgnoreCase) ? null : "Tarefa fora do catálogo.";
            case ChangeKind.PowerScheme or ChangeKind.PowerSetting or ChangeKind.Dns or ChangeKind.FileQuarantine or ChangeKind.NonRestorable:
                return null;
            default:
                return "Tipo de alteração que o catálogo não usa.";
        }
    }
}
