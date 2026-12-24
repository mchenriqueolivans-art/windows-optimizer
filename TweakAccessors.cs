using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ResetExplode;

/// <summary>Saída de um programa do Windows: código de saída e texto da saída padrão.</summary>
public sealed record ProcessResult(int ExitCode, string Output);

public sealed class TrimAccessor(Func<string[], ProcessResult> run) : ISystemStateAccessor
{
    public static readonly ChangeTarget Target = new(ChangeKind.NtfsTrim, "NTFS");
    public static readonly ChangeValue Enabled = ChangeValue.Of("0", ChangeDataKinds.DWord);
    public static readonly ChangeValue Disabled = ChangeValue.Of("1", ChangeDataKinds.DWord);
    public static bool Valid(ChangeValue value) => value == Enabled || value == Disabled;

    public ChangeValue Read(ChangeTarget target)
    {
        if (target != Target) throw new InvalidOperationException("Alvo TRIM inválido.");
        var result = run(["behavior", "query", "DisableDeleteNotify"]);
        var matches = System.Text.RegularExpressions.Regex.Matches(result.Output,
            @"(?im)^[ \t]*NTFS[ \t]+DisableDeleteNotify[ \t]*=[ \t]*([01])\b");
        if (result.ExitCode != 0 || matches.Count != 1)
            throw new InvalidOperationException("Não foi possível confirmar o TRIM do NTFS.");
        return matches[0].Groups[1].Value == "0" ? Enabled : Disabled;
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        if (target != Target || !Valid(value)) throw new InvalidOperationException("TRIM inválido.");
        if (run(["behavior", "set", "DisableDeleteNotify", "NTFS", value.Data!]).ExitCode != 0 || Read(target) != value)
            throw new InvalidOperationException("Falha ao confirmar o TRIM do NTFS.");
    }
}

/// <summary>Executa um programa já montado (caminho absoluto, argumentos em lista) e espera até o limite.</summary>
public delegate ProcessResult ProcessRunner(ProcessStartInfo startInfo, TimeSpan timeout);

/// <summary>
/// Programas do Windows que os ajustes executam. Sempre pelo caminho absoluto da pasta do sistema
/// (System32, ou Sysnative quando um processo de 32 bits roda num Windows de 64 bits), nunca pelo PATH,
/// e com argumentos em lista: nada passa por um shell nem é montado a partir de texto vindo de fora.
/// </summary>
public static class SystemTools
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "bcdedit.exe", "dism.exe", "schtasks.exe", "sc.exe", "powercfg.exe", "wevtutil.exe", "sfc.exe", "ipconfig.exe",
    };

    /// <summary>A pasta de programas do sistema vista por este processo.</summary>
    public static string SystemDirectory(string windowsDirectory, bool is64BitOs, bool is64BitProcess) =>
        Path.Combine(windowsDirectory, is64BitOs && !is64BitProcess ? "Sysnative" : "System32");

    public static string SystemDirectory() =>
        Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
            ? SystemDirectory(Environment.GetFolderPath(Environment.SpecialFolder.Windows), true, false)
            : Environment.GetFolderPath(Environment.SpecialFolder.System);

    /// <summary>Caminho absoluto de um dos programas permitidos; qualquer outro nome é recusado.</summary>
    public static string PathOf(string executable, string? systemDirectory = null)
    {
        if (!Allowed.Contains(executable ?? ""))
            throw new ArgumentException("Programa do sistema não permitido: " + executable, nameof(executable));
        return Path.Combine(systemDirectory ?? SystemDirectory(), executable!);
    }

    public static ProcessStartInfo StartInfo(string executable, IEnumerable<string> arguments, string? systemDirectory = null)
    {
        var info = new ProcessStartInfo
        {
            FileName = PathOf(executable, systemDirectory),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }
}

/// <summary>
/// Valores do BCD da entrada atual (<c>{current}</c>). O aplicativo só lê e altera <c>useplatformclock</c> e
/// <c>disabledynamictick</c>. Valor guardado: "Yes", "No" ou inexistente (apagado com <c>/deletevalue</c>).
/// </summary>
public sealed class BootSettingAccessor : ISystemStateAccessor
{
    private static readonly Dictionary<string, string> Booleans = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Yes"] = "Yes", ["Sim"] = "Yes", ["Ja"] = "Yes", ["Oui"] = "Yes", ["Sí"] = "Yes", ["Si"] = "Yes", ["True"] = "Yes", ["On"] = "Yes",
        ["No"] = "No", ["Não"] = "No", ["Nao"] = "No", ["Nein"] = "No", ["Non"] = "No", ["False"] = "No", ["Off"] = "No",
    };
    private readonly ProcessRunner _run;
    private readonly string? _systemDirectory;
    private readonly Func<bool?>? _bitLockerOn;

    /// <param name="bitLockerOn">
    /// BitLocker no disco do sistema (nulo = não deu para saber). Toda gravação no BCD — aplicar ou restaurar — só
    /// acontece com BitLocker confirmado desligado; sem a consulta, nada é gravado (auditoria BUGS 9).
    /// </param>
    public BootSettingAccessor(ProcessRunner run, string? systemDirectory = null, Func<bool?>? bitLockerOn = null)
    {
        _run = run;
        _systemDirectory = systemDirectory;
        _bitLockerOn = bitLockerOn;
    }

    public static ChangeTarget TargetFor(string valueName) => new(ChangeKind.BootSetting, CatalogTargets.BootEntry, valueName);

    /// <summary>Lê um valor booleano da saída de <c>bcdedit /enum {current}</c>. Lança quando o valor não é reconhecido.</summary>
    public static ChangeValue Parse(string output, string valueName)
    {
        foreach (var raw in (output ?? "").Split('\n'))
        {
            var line = raw.Trim();
            var match = Regex.Match(line, @"^(\S+)\s+(\S+)\s*$", RegexOptions.CultureInvariant);
            if (!match.Success || !match.Groups[1].Value.Equals(valueName, StringComparison.OrdinalIgnoreCase)) continue;
            return Booleans.TryGetValue(match.Groups[2].Value, out var normalized)
                ? ChangeValue.Of(normalized)
                : throw new InvalidOperationException($"Valor de {valueName} no BCD não reconhecido.");
        }
        return ChangeValue.Missing;
    }

    public ChangeValue Read(ChangeTarget target)
    {
        var name = RequireName(target);
        var result = _run(SystemTools.StartInfo("bcdedit.exe", new[] { "/enum", CatalogTargets.BootEntry }, _systemDirectory), TimeSpan.FromSeconds(30));
        if (result.ExitCode != 0) throw new InvalidOperationException($"bcdedit não leu a inicialização (código {result.ExitCode}).");
        return Parse(result.Output, name);
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        var name = RequireName(target);
        string[] arguments = !value.Exists
            ? new[] { "/deletevalue", CatalogTargets.BootEntry, name }
            : value.Data is "Yes" or "No"
                ? new[] { "/set", CatalogTargets.BootEntry, name, value.Data == "Yes" ? "yes" : "no" }
                : throw new InvalidOperationException("Valor de inicialização inválido.");
        bool? bitLocker;
        try { bitLocker = _bitLockerOn?.Invoke(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { bitLocker = null; }
        // Com BitLocker, mexer no BCD pode pedir a chave de recuperação no próximo boot: a entrada fica para depois.
        if (bitLocker != false)
            throw new InvalidOperationException("BitLocker ligado ou não confirmado: o BCD não é alterado agora; fica guardado para outra tentativa.");
        var result = _run(SystemTools.StartInfo("bcdedit.exe", arguments, _systemDirectory), TimeSpan.FromSeconds(30));
        if (result.ExitCode != 0) throw new InvalidOperationException($"O Windows recusou a mudança no BCD (código {result.ExitCode}).");
    }

    private static string RequireName(ChangeTarget target) =>
        target.Location == CatalogTargets.BootEntry &&
        CatalogTargets.BootValues.Contains(target.Name ?? "", StringComparer.OrdinalIgnoreCase)
            ? target.Name!.ToLowerInvariant()
            : throw new InvalidOperationException("Valor do BCD que o aplicativo não altera.");
}

/// <summary>Um arquivo de paginação: caminho e tamanhos em MB (0 e 0 = tamanho gerenciado pelo sistema naquela unidade).</summary>
public sealed record PagefileEntry(string Path, int InitialMb, int MaximumMb);

/// <summary>
/// Estado do arquivo de paginação, gravado no diário como texto: "auto" (o Windows gerencia) ou
/// "manual|C:\pagefile.sys=8192-8192|D:\pagefile.sys=0-0". Nunca existe estado sem arquivo de paginação.
/// </summary>
public sealed record PagefileValue(bool Automatic, IReadOnlyList<PagefileEntry> Entries)
{
    public const int MaximumSizeMb = 1024 * 1024;
    private static readonly Regex EntryPattern = new(@"^([A-Za-z]):\\pagefile\.sys=(\d{1,7})-(\d{1,7})$", RegexOptions.CultureInvariant);

    public static PagefileValue Auto { get; } = new(true, Array.Empty<PagefileEntry>());

    public string Serialize() => Automatic ? "auto"
        : "manual|" + string.Join("|", Entries.OrderBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)
            .Select(entry => $"{entry.Path.ToUpperInvariant()[0]}:\\pagefile.sys={entry.InitialMb}-{entry.MaximumMb}"));

    public ChangeValue ToChangeValue() => ChangeValue.Of(Serialize());

    /// <summary>Formato estrito: qualquer coisa fora dele (inclusive manual sem nenhum arquivo) é recusada.</summary>
    public static bool TryParse(string? text, out PagefileValue value)
    {
        value = Auto;
        if (text is null || text.Length > 512) return false;
        if (text == "auto") return true;
        var parts = text.Split('|');
        if (parts.Length < 2 || parts[0] != "manual") return false;
        var entries = new List<PagefileEntry>();
        foreach (var part in parts.Skip(1))
        {
            var match = EntryPattern.Match(part);
            if (!match.Success) return false;
            var initial = int.Parse(match.Groups[2].Value);
            var maximum = int.Parse(match.Groups[3].Value);
            if (initial > MaximumSizeMb || maximum > MaximumSizeMb || initial > maximum) return false;
            var path = match.Groups[1].Value.ToUpperInvariant() + @":\pagefile.sys";
            if (entries.Any(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return false;
            entries.Add(new PagefileEntry(path, initial, maximum));
        }
        value = new PagefileValue(false, entries);
        return true;
    }

    public static PagefileValue Parse(string? text) =>
        TryParse(text, out var value) ? value : throw new InvalidOperationException("Configuração de paginação fora do formato.");
}

/// <summary>
/// Decisão do item 1.9: inicial = RAM (até 16 GB) e máximo = max(3× RAM, 16 GB), como o tamanho gerenciado pelo sistema, para o
/// limite de memória ainda poder crescer (com inicial = máximo o PC de 8 GB parava em ~16 GB de commit e jogos
/// pesados fechavam — auditoria I6). O máximo nunca deixa o disco do sistema com menos de 15% livre.
/// </summary>
public static class PagefilePlanner
{
    public const int MinimumMaximumMb = 16 * 1024;
    /// <summary>
    /// O inicial para em 16 GB (3 Dez 2026): com 32 ou 64 GB de RAM, inicial = RAM só reservava dezenas de GB do disco
    /// sem uso. O limite (máximo) continua 3× a RAM, então o espaço ainda cresce se um jogo precisar.
    /// </summary>
    public const int MaximumInitialMb = 16 * 1024;
    public const double MinimumFreeFraction = 0.15;
    private const long Mb = 1024L * 1024;

    public static (int InitialMb, int MaximumMb) SizesFor(long ramBytes)
    {
        var ram = (int)Math.Clamp(ramBytes / Mb, 1024, PagefileValue.MaximumSizeMb / 3);
        return (Math.Min(ram, MaximumInitialMb), Math.Max(3 * ram, MinimumMaximumMb));
    }

    /// <summary>
    /// O valor desejado, ou o motivo de não mexer. Só a entrada da unidade do sistema muda; as outras ficam.
    /// Se nem o tamanho inicial cabe deixando 15% do disco livre, mantém automático (ou o que estiver).
    /// </summary>
    public static (PagefileValue? Desired, string? Skip) Plan(PagefileValue current, MachineProfile profile)
    {
        var (initial, maximum) = SizesFor(profile.RamBytes);
        var total = profile.SystemDriveTotalBytes;
        if (total <= 0) return (null, "Tamanho do disco do sistema desconhecido; o arquivo de paginação fica como está.");
        var roomMb = (profile.SystemDriveFreeBytes + profile.SystemPagefileAllocatedBytes - (long)(MinimumFreeFraction * total)) / Mb;
        if (roomMb < initial)
            return (null, "O disco do sistema ficaria com menos de 15% livre; o arquivo de paginação continua automático.");
        maximum = (int)Math.Min(maximum, roomMb);

        var systemPath = SystemPagefilePath(profile.SystemDrive);
        var others = current.Automatic
            ? Array.Empty<PagefileEntry>()
            : current.Entries.Where(entry => !entry.Path.Equals(systemPath, StringComparison.OrdinalIgnoreCase));
        return (new PagefileValue(false, others.Append(new PagefileEntry(systemPath, initial, maximum)).ToArray()), null);
    }

    public static string SystemPagefilePath(string systemDrive) =>
        (string.IsNullOrWhiteSpace(systemDrive) ? "C" : systemDrive.Trim()[..1]).ToUpperInvariant() + @":\pagefile.sys";
}

/// <summary>Leitura e gravação reais do arquivo de paginação (WMI no aplicativo; em memória nos testes).</summary>
public interface IPagefileBackend
{
    PagefileValue Read();
    void Write(PagefileValue value);
}

/// <summary>Alvo único <c>PagefileSetting\sistema</c>. Recusa qualquer valor que deixaria o PC sem paginação.</summary>
public sealed class PagefileAccessor : ISystemStateAccessor
{
    private readonly IPagefileBackend _backend;

    public PagefileAccessor(IPagefileBackend backend) => _backend = backend;

    public static ChangeTarget Target { get; } = new(ChangeKind.PagefileSetting, CatalogTargets.PagefileLocation);

    public ChangeValue Read(ChangeTarget target)
    {
        Require(target);
        return _backend.Read().ToChangeValue();
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        Require(target);
        if (!value.Exists) throw new InvalidOperationException("O arquivo de paginação nunca é removido.");
        var parsed = PagefileValue.Parse(value.Data);
        if (!parsed.Automatic && parsed.Entries.Count == 0) throw new InvalidOperationException("O arquivo de paginação nunca é removido.");
        _backend.Write(parsed);
    }

    private static void Require(ChangeTarget target)
    {
        if (target.Kind != ChangeKind.PagefileSetting || target.Location != CatalogTargets.PagefileLocation)
            throw new InvalidOperationException("Alvo de paginação fora do formato do aplicativo.");
    }
}

/// <summary>
/// Recurso opcional do Windows pelo DISM (<c>/English</c>, saída não traduzida). Valor: "Enabled" ou "Disabled"
/// (pendente conta como o estado para onde vai). Só os recursos do catálogo.
/// </summary>
public sealed class WindowsFeatureAccessor : ISystemStateAccessor
{
    private readonly ProcessRunner _run;
    private readonly string? _systemDirectory;

    public WindowsFeatureAccessor(ProcessRunner run, string? systemDirectory = null)
    {
        _run = run;
        _systemDirectory = systemDirectory;
    }

    public static ChangeTarget TargetFor(string feature) => new(ChangeKind.WindowsFeature, feature);

    public static ChangeValue Parse(string output)
    {
        var match = Regex.Match(output ?? "", @"^\s*State\s*:\s*(.+?)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        if (!match.Success) throw new InvalidOperationException("O DISM não informou o estado do recurso.");
        var state = match.Groups[1].Value;
        if (state.StartsWith("Enable", StringComparison.OrdinalIgnoreCase)) return ChangeValue.Of("Enabled");
        if (state.StartsWith("Disable", StringComparison.OrdinalIgnoreCase)) return ChangeValue.Of("Disabled");
        throw new InvalidOperationException("Estado do recurso não reconhecido: " + state);
    }

    public ChangeValue Read(ChangeTarget target)
    {
        var feature = RequireFeature(target);
        var result = _run(SystemTools.StartInfo("dism.exe",
            new[] { "/Online", "/English", "/Get-FeatureInfo", "/FeatureName:" + feature }, _systemDirectory), TimeSpan.FromMinutes(3));
        if (result.ExitCode != 0)
        {
            // Só o erro "nome de recurso desconhecido" (0x800f080c) confirma que o recurso não existe nesta edição.
            // Qualquer outra falha (DISM ocupado, serviço parado) lança: o leitor nunca inventa "não existe".
            if (IsUnknownFeature(result)) return ChangeValue.Missing;
            throw new InvalidOperationException($"O DISM não leu o recurso {feature} (código {result.ExitCode}).");
        }
        return Parse(result.Output);
    }

    private const int UnknownFeature = unchecked((int)0x800f080c);

    private static bool IsUnknownFeature(ProcessResult result) =>
        result.ExitCode == UnknownFeature || (result.Output ?? "").Contains("0x800f080c", StringComparison.OrdinalIgnoreCase);

    public void Write(ChangeTarget target, ChangeValue value)
    {
        var feature = RequireFeature(target);
        if (!value.Exists || value.Data is not ("Enabled" or "Disabled"))
            throw new InvalidOperationException("Estado de recurso do Windows inválido.");
        var verb = value.Data == "Enabled" ? "/Enable-Feature" : "/Disable-Feature";
        var result = _run(SystemTools.StartInfo("dism.exe",
            new[] { "/Online", "/English", "/NoRestart", "/Quiet", verb, "/FeatureName:" + feature }, _systemDirectory), TimeSpan.FromMinutes(30));
        // 3010 = concluído, pede reinício.
        if (result.ExitCode is not (0 or 3010))
            throw new InvalidOperationException($"O DISM não alterou o recurso {feature} (código {result.ExitCode}).");
    }

    private static string RequireFeature(ChangeTarget target) =>
        CatalogTargets.WindowsFeatures.FirstOrDefault(known => known.Equals(target.Location, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException("Recurso do Windows que o aplicativo não altera.");
}

/// <summary>
/// Tarefa agendada ligada ou desligada (alvo = caminho completo da tarefa). Lê o XML da tarefa, que não é
/// traduzido; grava com <c>schtasks /Change /ENABLE|/DISABLE</c>. Só as tarefas do catálogo e as de inicialização de
/// outros programas (<see cref="StartupTaskRules"/>: fora de Microsoft e do próprio Hermes).
/// </summary>
public sealed class ScheduledTaskAccessor : ISystemStateAccessor
{
    private readonly ProcessRunner _run;
    private readonly string? _systemDirectory;
    private readonly Func<string, bool?>? _isRegistered;

    /// <param name="isRegistered">
    /// Se a tarefa está registrada no Agendador (nulo = não deu para saber). Só com "não" confirmado uma falha do
    /// schtasks vira "não existe"; sem a consulta, toda falha lança (auditoria BUGS 3).
    /// </param>
    public ScheduledTaskAccessor(ProcessRunner run, string? systemDirectory = null, Func<string, bool?>? isRegistered = null)
    {
        _run = run;
        _systemDirectory = systemDirectory;
        _isRegistered = isRegistered;
    }

    public static ChangeTarget TargetFor(string taskPath) => new(ChangeKind.ScheduledTaskState, taskPath);

    /// <summary>"Enabled" ou "Disabled" a partir do XML de <c>schtasks /Query /XML</c> (Settings\Enabled; ausente = ligada).</summary>
    public static ChangeValue Parse(string xml)
    {
        var text = xml ?? "";
        var start = text.IndexOf("<Task", StringComparison.Ordinal);
        if (start < 0) throw new InvalidOperationException("Definição da tarefa ilegível.");
        var document = XDocument.Parse(text[start..]);
        var settings = document.Root?.Elements().FirstOrDefault(element => element.Name.LocalName == "Settings");
        var enabled = settings?.Elements().FirstOrDefault(element => element.Name.LocalName == "Enabled")?.Value.Trim();
        return ChangeValue.Of(string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase) ? "Disabled" : "Enabled");
    }

    public ChangeValue Read(ChangeTarget target)
    {
        var task = RequireTask(target);
        var result = _run(SystemTools.StartInfo("schtasks.exe", new[] { "/Query", "/TN", task, "/XML" }, _systemDirectory), TimeSpan.FromSeconds(30));
        if (result.ExitCode == 0) return Parse(result.Output);
        bool? registered;
        try { registered = _isRegistered?.Invoke(task); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { registered = null; }
        if (registered == false) return ChangeValue.Missing;
        throw new InvalidOperationException($"O schtasks não leu a tarefa (código {result.ExitCode}).");
    }

    /// <summary>Chave da tarefa no cache do Agendador (HKLM, <c>Schedule\TaskCache\Tree</c>): existe enquanto a tarefa está registrada.</summary>
    public static string RegistryTreePath(string taskPath) =>
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree" + (taskPath.StartsWith('\\') ? taskPath : "\\" + taskPath);

    public void Write(ChangeTarget target, ChangeValue value)
    {
        var task = RequireTask(target);
        if (!value.Exists || value.Data is not ("Enabled" or "Disabled" or "Ready"))
            throw new InvalidOperationException("Estado de tarefa agendada inválido.");
        var result = _run(SystemTools.StartInfo("schtasks.exe",
            new[] { "/Change", "/TN", task, value.Data == "Disabled" ? "/DISABLE" : "/ENABLE" }, _systemDirectory), TimeSpan.FromSeconds(30));
        if (result.ExitCode != 0) throw new InvalidOperationException($"O Windows recusou a mudança da tarefa (código {result.ExitCode}).");
    }

    private static string RequireTask(ChangeTarget target) =>
        CatalogTargets.ScheduledTasks.FirstOrDefault(known => known.Equals(target.Location, StringComparison.OrdinalIgnoreCase))
        ?? (StartupTaskRules.IsAllowed(target.Location) ? target.Location : null)
        ?? throw new InvalidOperationException("Tarefa agendada que o aplicativo não altera.");
}

/// <summary>
/// Onde está o winget, sem confiar no PATH: o pacote do Instalador de Aplicativos em %ProgramFiles%\WindowsApps
/// (pasta protegida do sistema, publicador fixo da Microsoft) ou o atalho de execução do usuário, aceito só quando
/// é um atalho de aplicativo do Windows (ponto de nova análise), nunca um .exe comum colocado ali.
/// </summary>
public static class WingetLocator
{
    public const string PackagePrefix = "Microsoft.DesktopAppInstaller_";
    public const string PackageSuffix = "__8wekyb3d8bbwe";

    public interface IFileSystem
    {
        IEnumerable<string> Directories(string path);
        bool FileExists(string path);
        bool IsReparsePoint(string path);
    }

    public static string? Find(IFileSystem files, string programFiles, string localAppData)
    {
        var windowsApps = Path.Combine(programFiles, "WindowsApps");
        try
        {
            var best = files.Directories(windowsApps)
                .Select(directory => (Directory: directory, Name: Path.GetFileName(directory)))
                .Where(item => item.Name.StartsWith(PackagePrefix, StringComparison.Ordinal) &&
                               item.Name.EndsWith(PackageSuffix, StringComparison.Ordinal) &&
                               (item.Name.Contains("_x64_", StringComparison.Ordinal) || item.Name.Contains("_arm64_", StringComparison.Ordinal)))
                .Select(item => (item.Directory, Version: ParseVersion(item.Name)))
                .Where(item => item.Version is not null && files.FileExists(Path.Combine(item.Directory, "winget.exe")))
                .OrderByDescending(item => item.Version)
                .FirstOrDefault();
            if (best.Directory is not null) return Path.Combine(best.Directory, "winget.exe");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var alias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "winget.exe");
        return files.FileExists(alias) && files.IsReparsePoint(alias) ? alias : null;
    }

    private static Version? ParseVersion(string packageName)
    {
        var rest = packageName[PackagePrefix.Length..];
        var end = rest.IndexOf('_');
        return end > 0 && Version.TryParse(rest[..end], out var version) ? version : null;
    }

    /// <summary>
    /// Argumentos fixos de instalação silenciosa de um pacote do catálogo. "--force" é a instalação direta: sem ele o
    /// winget transforma o pedido em "atualização" quando acha algo parecido instalado e, nos pacotes do Visual C++,
    /// desinstala o que achou antes de instalar (o pacote 2005 x86 confunde o 2005 x64 e o removeria; revisão de
    /// 5 Dez 2026). Com ele roda só o instalador oficial da Microsoft, que não mexe no que já está no PC.
    /// </summary>
    public static ProcessStartInfo InstallStartInfo(string wingetPath, string packageId)
    {
        var package = TweakCatalog.RuntimePackages.FirstOrDefault(candidate => candidate.PackageId == packageId)
                      ?? throw new ArgumentException("Pacote fora do catálogo.", nameof(packageId));
        var info = new ProcessStartInfo
        {
            FileName = wingetPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
                 {
                     "install", "--id", packageId, "--exact", "--source", "winget", "--silent", "--force",
                     "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity",
                 })
            info.ArgumentList.Add(argument);
        if (package.InstallerType is { } installerType)
        {
            info.ArgumentList.Add("--installer-type");
            info.ArgumentList.Add(installerType);
        }
        return info;
    }
}
