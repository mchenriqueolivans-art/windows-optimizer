using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>
/// O que o restaurador (que roda como administrador) aceita gravar. Mesmo com o diário autenticado, só passam
/// tipos e alvos que o próprio aplicativo produz: os alvos do catálogo e dos ajustes, e padrões estreitos para o
/// que depende do PC (interfaces de rede, adaptadores, jogos, itens de inicialização, a quarentena do app).
/// Também confere o formato do valor que seria gravado. Qualquer outra coisa é recusada e aparece no relatório.
/// </summary>
public sealed class RestoreAllowList : IRestoreTargetPolicy
{
    private const string Hkcu = @"HKEY_CURRENT_USER\";
    private const string Hklm = @"HKEY_LOCAL_MACHINE\";
    private static readonly Regex UserHive = new(@"^HKEY_USERS\\(S-1-5-21-\d+-\d+-\d+-\d+)(\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Guid = new(@"^\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?$", RegexOptions.CultureInvariant);
    private static readonly Regex ClassIndex = new(@"^\d{4}$", RegexOptions.CultureInvariant);
    private static readonly Regex SafeExe = new(@"^[A-Za-z0-9 _.\-]{1,200}\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] ExcludedFromPriority =
        { "riotclient", "riot client", "leagueclient", "vanguard", "vgc", "vgtray", "easyanticheat", "battleye", "beservice", "faceit", "eac", "java.exe", "javaw.exe" };
    private static readonly string[] RegistryDataKinds =
        { ChangeDataKinds.DWord, ChangeDataKinds.QWord, ChangeDataKinds.String, ChangeDataKinds.ExpandString, ChangeDataKinds.Binary, ChangeDataKinds.MultiString };
    private static readonly string[] ServiceStarts = { "auto", "delayed-auto", "demand", "disabled" };

    private static readonly string[] StartupLocations =
    {
        Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Run",
        Hklm + @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        Hklm + @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
    };
    private static readonly string[] StartupApprovedLocations =
        new[] { Hkcu, Hklm }.SelectMany(hive => new[] { "Run", "Run32", "StartupFolder" }
            .Select(kind => hive + @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + kind)).ToArray();
    private static readonly string[] GamePreferenceLocations =
    {
        Hkcu + GamePreferenceRestoreService.GpuPreferenceKey,
        Hkcu + GamePreferenceRestoreService.CompatibilityFlagsKey,
    };

    private readonly HashSet<string> _exact;
    private readonly string? _quarantineRoot;
    private readonly Func<string, bool> _writableByUsers;

    /// <param name="knownTargets">Alvos exatos permitidos (catálogo + ajustes).</param>
    /// <param name="quarantineRoot">Pasta de quarentena do aplicativo; nula recusa qualquer quarentena.</param>
    /// <param name="writableByUsers">
    /// Pasta ou arquivo que usuários comuns gravam (R13); recebe cada caminho do exe até a raiz confiável, exista ou
    /// não. Nulo usa a ACL real, em que um caminho que ainda não existe não conta (só um administrador o cria).
    /// </param>
    public RestoreAllowList(IEnumerable<ChangeTarget> knownTargets, string? quarantineRoot, Func<string, bool>? writableByUsers = null)
    {
        _exact = knownTargets.Select(Normalize).ToHashSet(StringComparer.Ordinal);
        _quarantineRoot = quarantineRoot is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(quarantineRoot));
        _writableByUsers = writableByUsers ?? ExistingAndWritableByUsers;
    }

    private static bool ExistingAndWritableByUsers(string path) =>
        (File.Exists(path) || Directory.Exists(path)) && IsWritableByUsers(path);

    /// <summary>A lista do aplicativo: catálogo fixo e ajustes com botão, mais os padrões dinâmicos.</summary>
    public static RestoreAllowList ForApp(string quarantineRoot, Func<string, bool>? writableByUsers = null) =>
        new(CatalogTargets.Fixed().Concat(WindowsTweaks.KnownTargets(new AppSettings())).Select(change => change.Target), quarantineRoot, writableByUsers);

    private static readonly string[] BroadSids =
    {
        "S-1-1-0",      // Todos
        "S-1-5-11",     // Usuários autenticados
        "S-1-5-32-545", // Usuários
        "S-1-5-4",      // INTERATIVO
        "S-1-5-32-546", // Convidados
    };

    /// <summary>
    /// Verdadeiro quando a ACL de <paramref name="path"/> dá a Todos, Usuários autenticados, Usuários, Interativo ou
    /// Convidados algum direito de gravar, criar, trocar permissão ou dono (auditoria R13: ex. a pasta da Steam).
    /// Sem como ler a ACL, conta como gravável (recusa).
    /// </summary>
    public static bool IsWritableByUsers(string path)
    {
        const System.Security.AccessControl.FileSystemRights write =
            System.Security.AccessControl.FileSystemRights.WriteData | System.Security.AccessControl.FileSystemRights.AppendData |
            System.Security.AccessControl.FileSystemRights.WriteExtendedAttributes | System.Security.AccessControl.FileSystemRights.WriteAttributes |
            System.Security.AccessControl.FileSystemRights.DeleteSubdirectoriesAndFiles | System.Security.AccessControl.FileSystemRights.Delete |
            System.Security.AccessControl.FileSystemRights.ChangePermissions | System.Security.AccessControl.FileSystemRights.TakeOwnership;
        try
        {
            System.Security.AccessControl.FileSystemSecurity security = Directory.Exists(path)
                ? new DirectoryInfo(path).GetAccessControl(System.Security.AccessControl.AccessControlSections.Access)
                : new FileInfo(path).GetAccessControl(System.Security.AccessControl.AccessControlSections.Access);
            foreach (System.Security.AccessControl.FileSystemAccessRule rule in
                     security.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)))
            {
                if (rule.AccessControlType != System.Security.AccessControl.AccessControlType.Allow) continue;
                // "Só para subpastas" de quem cria (CREATOR OWNER) não entra: só os grupos amplos.
                if (rule.PropagationFlags.HasFlag(System.Security.AccessControl.PropagationFlags.InheritOnly)) continue;
                if (BroadSids.Contains(rule.IdentityReference.Value) && (rule.FileSystemRights & write) != 0) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return true;
        }
    }

    /// <summary>Nulo quando pode gravar; senão, o motivo da recusa em português.</summary>
    public string? Reject(ChangeTarget target, ChangeValue value)
    {
        if (target is null || value is null) return "Registro incompleto.";
        if (HasControl(target.Location) || HasControl(target.Name)) return "Alvo com caracteres não permitidos.";
        return target.Kind switch
        {
            ChangeKind.NonRestorable => null,
            ChangeKind.RegistryValue or ChangeKind.PolicyValue => RegistryRule(target, value),
            ChangeKind.IfeoPerfOptions => IfeoRule(target, value),
            ChangeKind.StartupItem => StartupRule(target, value),
            ChangeKind.DeviceOption => CatalogTargets.ValidOption(target) && value.Exists && value.DataKind == null && value.Data is "0" or "1"
                ? null : "Opção de dispositivo inválida.",
            ChangeKind.ServiceStartType => ServiceRule(target, value),
            ChangeKind.Dns => DnsRule(target, value),
            ChangeKind.PowerScheme => target.Location == WindowsTweaks.ActivePowerSchemeLocation && target.Name is null &&
                                      value.Exists && Guid.IsMatch(value.Data ?? "")
                ? null : "Plano de energia fora do formato do aplicativo.",
            ChangeKind.PowerSetting => PowerRule(target, value),
            ChangeKind.BootSetting => target.Location == CatalogTargets.BootEntry &&
                                      CatalogTargets.BootValues.Contains(target.Name ?? "", StringComparer.OrdinalIgnoreCase) &&
                                      (!value.Exists || value.Data is "Yes" or "No")
                ? null : "Valor de inicialização (BCD) que o aplicativo não altera.",
            ChangeKind.NtfsTrim => target == TrimAccessor.Target && TrimAccessor.Valid(value) ? null : "TRIM inválido.",
            ChangeKind.PagefileSetting => target.Location == CatalogTargets.PagefileLocation && target.Name is null && value.Exists &&
                                          PagefileValue.TryParse(value.Data, out var pagefile) && (pagefile.Automatic || pagefile.Entries.Count > 0)
                ? null : "Configuração de paginação fora do formato do aplicativo.",
            ChangeKind.WindowsFeature => CatalogTargets.WindowsFeatures.Contains(target.Location, StringComparer.OrdinalIgnoreCase) &&
                                         value.Exists && value.Data is "Enabled" or "Disabled"
                ? null : "Recurso do Windows que o aplicativo não altera.",
            // Catálogo de telemetria ou tarefa de inicialização de outro programa (Inicialização / Modo de Jogo, 5 Dez 2026).
            ChangeKind.ScheduledTaskState => (CatalogTargets.ScheduledTasks.Contains(target.Location, StringComparer.OrdinalIgnoreCase) ||
                                              StartupTaskRules.IsAllowed(target.Location)) &&
                                             value.Exists && value.Data is "Ready" or "Disabled" or "Enabled"
                ? null : "Tarefa agendada que o aplicativo não altera.",
            ChangeKind.FileQuarantine => QuarantineRule(target, value),
            _ => "Tipo de alteração que o restaurador não aceita.",
        };
    }

    private static readonly string[] MachineRunLocations =
    {
        Hklm + @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        Hklm + @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
    };

    /// <summary>Programas que executam qualquer coisa passada nos argumentos: nunca voltam para HKLM\Run pelo restaurador.</summary>
    private static readonly string[] ScriptHosts =
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "mshta.exe", "wscript.exe", "cscript.exe", "rundll32.exe", "regsvr32.exe",
        "msiexec.exe", "certutil.exe", "bitsadmin.exe", "conhost.exe", "forfiles.exe", "schtasks.exe", "reg.exe", "wmic.exe",
        // Auditoria R13: executam código passado nos argumentos (LOLBins).
        "msbuild.exe", "installutil.exe", "regasm.exe", "regsvcs.exe", "cmstp.exe", "mavinject.exe", "odbcconf.exe",
        "msxsl.exe", "ieexec.exe", "presentationhost.exe", "control.exe", "explorer.exe", "hh.exe", "infdefaultinstall.exe",
    };

    /// <summary>Arquivos que o Windows executa por associação (painel, HTA, scripts): nunca num comando de HKLM\Run (R13).</summary>
    private static readonly Regex ScriptTarget = new(@"\.(cpl|hta|js|jse|vbs|vbe|wsf|wsh|sct|ps1|bat|cmd|scr|msc|inf)(?=$|[\s""',;])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Com o registro inteiro (auditoria M6): um comando em HKLM\Run (vale para TODOS os usuários) só volta se o próprio
    /// app o removeu (aplicado = "não existe") e se ele aponta para um programa em Arquivos de Programas ou no Windows,
    /// sem intérprete de comandos e sem pasta de usuário nos argumentos.
    /// </summary>
    public string? Reject(ChangeEntry entry)
    {
        if (entry is null) return "Registro incompleto.";
        if (Reject(entry.Target, entry.Before) is { } basic) return basic;
        if (entry.Target.Kind != ChangeKind.StartupItem || !entry.Before.Exists ||
            !MachineRunLocations.Contains(NormalizedLocation(entry.Target.Location), StringComparer.OrdinalIgnoreCase))
            return null;
        if (entry.Applied is not { Exists: false })
            return "Comando de inicialização de todos os usuários que o aplicativo não removeu.";
        return MachineRunCommandProblem(entry.Before.Data ?? "");
    }

    private string? MachineRunCommandProblem(string command)
    {
        var expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        string executable;
        if (expanded.StartsWith('"'))
        {
            var end = expanded.IndexOf('"', 1);
            if (end <= 1) return "Comando de inicialização fora do formato.";
            executable = expanded[1..end];
        }
        else
        {
            var exe = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe <= 0) return "Comando de inicialização sem executável.";
            executable = expanded[..(exe + 4)];
        }
        if (!Path.IsPathFullyQualified(executable) || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || executable.Contains(".."))
            return "Comando de inicialização sem caminho completo de um .exe.";
        if (ScriptHosts.Contains(Path.GetFileName(executable), StringComparer.OrdinalIgnoreCase))
            return "Comando de inicialização que executa scripts; não volta para todos os usuários.";
        var trusted = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        }.Where(folder => !string.IsNullOrEmpty(folder));
        if (!trusted.Any(folder => SetupPaths.IsSameOrInside(executable, folder)))
            return "Comando de inicialização de todos os usuários fora de Arquivos de Programas e do Windows.";
        var users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (expanded.Contains(@"\Users\", StringComparison.OrdinalIgnoreCase) || expanded.Contains(@"\ProgramData\", StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(users) && expanded.Contains(users, StringComparison.OrdinalIgnoreCase)))
            return "Comando de inicialização de todos os usuários com pasta gravável por usuários nos argumentos.";
        if (ScriptTarget.IsMatch(expanded))
            return "Comando de inicialização que abre um painel, HTA ou script (.cpl, .hta, .js, .vbs...); não volta para todos os usuários.";
        // Auditoria R13: uma subpasta de Arquivos de Programas que usuários gravam (ex.: Steam) é como uma pasta de
        // usuário — qualquer programa da conta trocaria o exe que passaria a abrir para TODOS. Confere a ACL do exe e de
        // cada pasta até a raiz confiável (as que ainda não existem só um administrador cria).
        var root = trusted.First(folder => SetupPaths.IsSameOrInside(executable, folder));
        for (var current = executable; ; current = Path.GetDirectoryName(current)!)
        {
            if (_writableByUsers(current))
                return "Comando de inicialização de todos os usuários num programa em pasta que usuários comuns gravam (" + current + ").";
            if (string.Equals(Path.TrimEndingDirectorySeparator(current), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase) ||
                Path.GetDirectoryName(current) is null)
                break;
        }
        return null;
    }

    private string? RegistryRule(ChangeTarget target, ChangeValue value)
    {
        foreach (var setting in new[] { AdvancedVideoSetting.Mpo, AdvancedVideoSetting.Wpf })
            if (Normalize(target) == Normalize(setting.Target))
                return setting.Known(value) ? null : "Valor de vídeo desconhecido.";
        if (RegistryValueRule(value) is { } bad) return bad;
        if (_exact.Contains(Normalize(target))) return null;
        if (target.Kind == ChangeKind.PolicyValue) return "Política do Registro fora do catálogo.";

        var location = NormalizedLocation(target.Location);
        var name = target.Name ?? "";
        if (GamePreferenceLocations.Contains(location, StringComparer.OrdinalIgnoreCase))
            return Path.IsPathFullyQualified(name) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                   value is { Exists: false } or { DataKind: ChangeDataKinds.String or ChangeDataKinds.ExpandString }
                ? null : "Preferência de jogo fora do formato do aplicativo.";
        if (Child(location, CatalogTargets.TcpipInterfaces) is { } guid)
            return Guid.IsMatch(guid) && CatalogTargets.InterfaceTcpValues.Contains(name, StringComparer.OrdinalIgnoreCase) && IsDword(value)
                ? null : "Valor de rede fora do catálogo.";
        if (Child(location, CatalogTargets.DisplayClass) is { } display)
            return ClassIndex.IsMatch(display) && name.Equals("EnableUlps", StringComparison.OrdinalIgnoreCase) && IsDword(value)
                ? null : "Valor da placa de vídeo fora do catálogo.";
        if (Child(location, CatalogTargets.NetworkClass) is { } network)
            return ClassIndex.IsMatch(network) && name.Equals("PnPCapabilities", StringComparison.OrdinalIgnoreCase) && IsDword(value)
                ? null : "Valor da placa de rede fora do catálogo.";
        return "Chave do Registro fora do catálogo do aplicativo.";
    }

    private static string? IfeoRule(ChangeTarget target, ChangeValue value)
    {
        var location = NormalizedLocation(target.Location);
        const string suffix = @"\PerfOptions";
        if (Child(location.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? location[..^suffix.Length] : "", CatalogTargets.IfeoRoot) is not { } exe ||
            !SafeExe.IsMatch(exe) || ExcludedFromPriority.Any(term => exe.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
            TweakSafety.ExcludedFromPriority(exe))
            return "Executável fora da regra de prioridade do aplicativo.";
        if (!string.Equals(target.Name, "CpuPriorityClass", StringComparison.OrdinalIgnoreCase)) return "Valor IFEO que o aplicativo não altera.";
        return !value.Exists || IsDword(value) && int.Parse(value.Data!) is >= 1 and <= 6 ? null : "Prioridade fora do intervalo permitido.";
    }

    private static string? StartupRule(ChangeTarget target, ChangeValue value)
    {
        var location = NormalizedLocation(target.Location);
        if (string.IsNullOrEmpty(target.Name) || target.Name.Length > 260) return "Item de inicialização sem nome válido.";
        if (StartupLocations.Contains(location, StringComparer.OrdinalIgnoreCase))
            return value is { Exists: false } or { DataKind: ChangeDataKinds.String or ChangeDataKinds.ExpandString } && (value.Data?.Length ?? 0) <= 2048
                ? null : "Comando de inicialização fora do formato.";
        if (StartupApprovedLocations.Contains(location, StringComparer.OrdinalIgnoreCase))
            return value is { Exists: false } || value.DataKind == ChangeDataKinds.Binary && IsHex(value.Data) && value.Data!.Length <= 64
                ? null : "Estado de inicialização fora do formato.";
        return "Local de inicialização que o aplicativo não altera.";
    }

    private static string? ServiceRule(ChangeTarget target, ChangeValue value) =>
        CatalogTargets.Services.Contains(target.Location, StringComparer.OrdinalIgnoreCase) && target.Name is null &&
        value.Exists && ServiceStarts.Contains(value.Data, StringComparer.Ordinal)
            ? null : "Serviço ou tipo de início fora do catálogo.";

    private static string? DnsRule(ChangeTarget target, ChangeValue value)
    {
        if (string.IsNullOrWhiteSpace(target.Location) || target.Location.Length > 256 || target.Name is not null)
            return "Adaptador de rede sem nome válido.";
        if (!value.Exists || string.IsNullOrEmpty(value.Data)) return null;
        var servers = value.Data.Split(',');
        return servers.Length <= 8 && servers.All(server =>
            IPAddress.TryParse(server.Trim(), out var address) && address.AddressFamily == AddressFamily.InterNetwork)
            ? null : "Servidores DNS fora do formato IPv4.";
    }

    private static string? PowerRule(ChangeTarget target, ChangeValue value)
    {
        if (target.Location == CatalogTargets.HibernateLocation)
            return target.Name is null && value.Exists && value.Data is "on" or "off" ? null : "Hibernação fora do formato.";
        var parts = target.Location.Split('\\');
        return parts.Length == 3 && Guid.IsMatch(parts[0]) &&
               CatalogTargets.PowerSettings.Values.Any(known =>
                   known.Subgroup.Equals(parts[1], StringComparison.OrdinalIgnoreCase) && known.Setting.Equals(parts[2], StringComparison.OrdinalIgnoreCase)) &&
               target.Name is "AC" or "DC" && value.Exists && uint.TryParse(value.Data, out _)
            ? null : "Configuração de energia fora do catálogo.";
    }

    /// <summary>
    /// A quarentena das versões anteriores fica no perfil da pessoa. O restaurador roda como SYSTEM (I1), cujo
    /// %AppData% é outro: aceita também esse caminho exato no perfil de qualquer usuário — ali ele só apaga.
    /// </summary>
    private static readonly Regex ProfileQuarantine = new(
        @"^[A-Za-z]:\\Users\\[^\\/:*?""<>|.][^\\/:*?""<>|]*\\AppData\\Roaming\\NexPerformance\\quarantine\\clean$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private string? QuarantineRule(ChangeTarget target, ChangeValue value) =>
        (_quarantineRoot is not null &&
         string.Equals(Path.TrimEndingDirectorySeparator(target.Location), _quarantineRoot, StringComparison.OrdinalIgnoreCase) ||
         ProfileQuarantine.IsMatch(target.Location ?? "")) &&
        System.Guid.TryParseExact(target.Name, "N", out _) &&
        value.Exists && value.Data == NexCleanQuarantineEngine.StateInPlace
            ? null : "Quarentena fora da pasta do aplicativo.";

    private static string? RegistryValueRule(ChangeValue value)
    {
        if (!value.Exists) return null;
        if (!RegistryDataKinds.Contains(value.DataKind ?? "", StringComparer.OrdinalIgnoreCase)) return "Tipo de valor do Registro não aceito.";
        if ((value.Data?.Length ?? 0) > 16384) return "Valor do Registro grande demais.";
        return value.DataKind switch
        {
            ChangeDataKinds.DWord when !int.TryParse(value.Data, out _) => "Número DWORD inválido.",
            ChangeDataKinds.QWord when !long.TryParse(value.Data, out _) => "Número QWORD inválido.",
            ChangeDataKinds.Binary when !IsHex(value.Data) => "Valor binário inválido.",
            _ => null,
        };
    }

    private static bool IsDword(ChangeValue value) =>
        !value.Exists || value.DataKind == ChangeDataKinds.DWord && int.TryParse(value.Data, out _);

    private static bool IsHex(string? data) =>
        data is not null && data.Length % 2 == 0 && data.All(Uri.IsHexDigit);

    private static bool HasControl(string? text) => text is not null && text.Any(char.IsControl);

    /// <summary>O segmento imediatamente abaixo de <paramref name="parent"/>, ou nulo.</summary>
    private static string? Child(string location, string parent)
    {
        if (!location.StartsWith(parent + @"\", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = location[(parent.Length + 1)..];
        return rest.Length == 0 || rest.Contains('\\') ? null : rest;
    }

    /// <summary>HKEY_USERS\&lt;SID&gt; volta a ser HKEY_CURRENT_USER para comparar com o catálogo.</summary>
    private static string NormalizedLocation(string location)
    {
        var match = UserHive.Match(location ?? "");
        return match.Success ? "HKEY_CURRENT_USER" + location![(match.Length - match.Groups[2].Length)..] : location ?? "";
    }

    private static string Normalize(ChangeTarget target) =>
        (target.Kind + "|" + NormalizedLocation(target.Location) + "|" + target.Name).ToUpperInvariant();
}
