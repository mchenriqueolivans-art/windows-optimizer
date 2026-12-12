using System.IO;

namespace ResetExplode;

/// <summary>Onde o Hermes Optimizer fica no PC. Por máquina: Arquivos de Programas, menu Iniciar e área de trabalho públicos.</summary>
public sealed record SetupLayout(string InstallDirectory, string StartMenuDirectory, string DesktopDirectory)
{
    /// <summary>O lançador instalado (atalhos, desinstalação).</summary>
    public string InstalledExecutable => Path.Combine(InstallDirectory, SetupPaths.ExecutableName);
    /// <summary>O núcleo .NET instalado ao lado do lançador.</summary>
    public string InstalledCore => Path.Combine(InstallDirectory, SetupPaths.CoreExecutableName);
    public string StartMenuShortcut => Path.Combine(StartMenuDirectory, SetupPaths.ShortcutFileName);
    public string DesktopShortcut => Path.Combine(DesktopDirectory, SetupPaths.ShortcutFileName);
    /// <summary>Pasta das versões até 1.1.0, ao lado da nova (Arquivos de Programas\BLACK HOLE).</summary>
    public string LegacyInstallDirectory => Path.Combine(Path.GetDirectoryName(SetupPaths.TrimEnd(InstallDirectory))!, SetupPaths.LegacyInstallFolderName);
    public IReadOnlyList<string> Shortcuts => new[] { StartMenuShortcut, DesktopShortcut };
    /// <summary>Atalhos com os nomes antigos ("BLACK HOLE.lnk" e "Hermes Optimizer.lnk"), apagados ao atualizar e ao desinstalar.</summary>
    public IReadOnlyList<string> LegacyShortcuts => new[]
    {
        Path.Combine(StartMenuDirectory, SetupPaths.LegacyShortcutFileName),
        Path.Combine(DesktopDirectory, SetupPaths.LegacyShortcutFileName),
        Path.Combine(StartMenuDirectory, SetupPaths.HermesShortcutFileName),
        Path.Combine(DesktopDirectory, SetupPaths.HermesShortcutFileName),
    };

    public static SetupLayout For(string programFiles, string commonStartMenuPrograms, string commonDesktop) => new(
        Path.Combine(SetupPaths.RequireLocalAbsolute(programFiles, "Arquivos de Programas"), SetupPaths.InstallFolderName),
        SetupPaths.RequireLocalAbsolute(commonStartMenuPrograms, "Menu Iniciar"),
        SetupPaths.RequireLocalAbsolute(commonDesktop, "Área de trabalho"));
}

public sealed record PayloadFile(string Source, string DestinationName);

public sealed record PayloadSelection(IReadOnlyList<PayloadFile> Files, IReadOnlyList<string> Missing)
{
    public bool IsComplete => Missing.Count == 0;
}

/// <summary>Valor da chave de desinstalação: texto (REG_SZ) ou número (REG_DWORD).</summary>
public sealed record RegistryValueSpec(string Name, object Value)
{
    public bool IsDWord => Value is int;
}

public sealed record ShortcutSpec(string LinkPath, string TargetPath, string WorkingDirectory, string IconPath, string Description);

public sealed record InstallPlan(
    SetupLayout Layout,
    bool IsUpgrade,
    bool RunningFromInstallFolder,
    IReadOnlyList<PayloadFile> Files,
    IReadOnlyList<RegistryValueSpec> UninstallValues,
    IReadOnlyList<ShortcutSpec> Shortcuts);

/// <summary>
/// O que é copiado: o exe em execução (o núcleo .NET, com qualquer nome) vira BlackHole.Core.exe, o lançador nativo ao lado vira BlackHole.exe,
/// mais as DLLs nativas que a publicação deixa ao lado dele, por nome exato. Nada mais da pasta de origem
/// (normalmente Downloads) é copiado.
/// </summary>
public static class InstallPayload
{
    /// <summary>Saída de publish.ps1 além do exe: DLLs nativas do WPF e do Mono.Posix (LibreHardwareMonitor).</summary>
    public static readonly IReadOnlyList<string> Companions = new[]
    {
        "D3DCompiler_47_cor3.dll",
        "PenImc_cor3.dll",
        "PresentationNative_cor3.dll",
        "vcruntime140_cor3.dll",
        "wpfgfx_cor3.dll",
        "MonoPosixHelper.dll",
        "libMonoPosixHelper.dll",
    };

    public static PayloadSelection Select(string runningExecutable, Func<string, bool> fileExists)
    {
        var exe = SetupPaths.RequireLocalAbsolute(runningExecutable, "Instalador");
        var folder = Path.GetDirectoryName(exe)!;
        // Auditoria R5: o exe em execução é o núcleo .NET (vira BlackHole.Core.exe); o lançador nativo da mesma pasta
        // vira BlackHole.exe (o que os atalhos e a desinstalação abrem). Ele confere o núcleo e as DLLs a cada abertura.
        var files = new List<PayloadFile> { new(exe, SetupPaths.CoreExecutableName) };
        var missing = new List<string>();
        var launcher = Path.Combine(folder, SetupPaths.ExecutableName);
        if (!string.Equals(launcher, exe, StringComparison.OrdinalIgnoreCase) && fileExists(launcher))
            files.Add(new PayloadFile(launcher, SetupPaths.ExecutableName));
        else missing.Add(SetupPaths.ExecutableName);
        foreach (var name in Companions)
        {
            var source = Path.Combine(folder, name);
            if (fileExists(source)) files.Add(new PayloadFile(source, name));
            else missing.Add(name);
        }
        if (!fileExists(exe)) missing.Insert(0, Path.GetFileName(exe));
        return new PayloadSelection(files, missing);
    }
}

/// <summary>Valores de "Adicionar ou remover programas".</summary>
public static class UninstallEntry
{
    public const string UninstallFlag = "--uninstall";
    public const string QuietFlag = "--quiet";

    public static string FormatVersion(Version version) =>
        $"{version.Major}.{Math.Max(version.Minor, 0)}.{Math.Max(version.Build, 0)}";

    /// <summary>EstimatedSize é em KB, arredondado para cima.</summary>
    public static int EstimatedSizeKb(long bytes) =>
        bytes <= 0 ? 0 : (int)Math.Min(int.MaxValue, (bytes + 1023) / 1024);

    public static IReadOnlyList<RegistryValueSpec> Values(SetupLayout layout, Version version, long payloadBytes, DateTime today)
    {
        var exe = layout.InstalledExecutable;
        return new[]
        {
            new RegistryValueSpec("DisplayName", SetupPaths.ProductName),
            new RegistryValueSpec("Publisher", SetupPaths.Publisher),
            new RegistryValueSpec("DisplayVersion", FormatVersion(version)),
            new RegistryValueSpec("DisplayIcon", exe + ",0"),
            new RegistryValueSpec("InstallLocation", layout.InstallDirectory),
            new RegistryValueSpec("InstallDate", today.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)),
            new RegistryValueSpec("EstimatedSize", EstimatedSizeKb(payloadBytes)),
            new RegistryValueSpec("NoModify", 1),
            new RegistryValueSpec("NoRepair", 1),
            new RegistryValueSpec("UninstallString", SetupPaths.CommandLine(exe, UninstallFlag)),
            new RegistryValueSpec("QuietUninstallString", SetupPaths.CommandLine(exe, UninstallFlag, QuietFlag)),
        };
    }
}

public static class InstallPlanner
{
    public static InstallPlan Plan(SetupLayout layout, string runningExecutable, IReadOnlyList<PayloadFile> files,
        long payloadBytes, Version version, DateTime today, bool alreadyInstalled)
    {
        var running = SetupPaths.RequireLocalAbsolute(runningExecutable, "Instalador");
        var fromInstallFolder = string.Equals(Path.GetDirectoryName(running), SetupPaths.TrimEnd(layout.InstallDirectory),
            StringComparison.OrdinalIgnoreCase);
        var shortcuts = layout.Shortcuts.Select(link => new ShortcutSpec(link, layout.InstalledExecutable,
            layout.InstallDirectory, layout.InstalledExecutable, SetupPaths.ProductName)).ToArray();
        return new InstallPlan(layout, alreadyInstalled, fromInstallFolder, files,
            UninstallEntry.Values(layout, version, payloadBytes, today), shortcuts);
    }
}

/// <summary>Executa um <see cref="InstallPlan"/>. Atualizar é instalar por cima: mesma pasta, sem apagar nada que não seja nosso.</summary>
public static class InstallExecutor
{
    public static SetupResult Run(SetupEnvironment env)
    {
        PayloadSelection payload;
        try { payload = InstallPayload.Select(env.CurrentExecutable, env.Files.FileExists); }
        catch (ArgumentException ex) { return Fail("O instalador está num caminho que não pode ser usado.", ex.Message); }

        var layout = env.Layout;
        var runningFromInstall = string.Equals(Path.GetDirectoryName(SetupPaths.TrimEnd(env.CurrentExecutable)),
            SetupPaths.TrimEnd(layout.InstallDirectory), StringComparison.OrdinalIgnoreCase);
        if (!payload.IsComplete && !runningFromInstall)
            return Fail("Faltam arquivos do instalador. Extraia a pasta inteira do HIDRA Optimizer e tente de novo.",
                "Ausentes: " + string.Join(", ", payload.Missing));

        bool alreadyInstalled;
        long bytes;
        try
        {
            alreadyInstalled = env.Registry.UninstallEntryExists(SetupPaths.UninstallKeyName) || env.Files.FileExists(layout.InstalledExecutable) ||
                               env.Files.DirectoryExists(layout.LegacyInstallDirectory);
            bytes = payload.Files.Where(file => env.Files.FileExists(file.Source)).Sum(file => env.Files.FileSize(file.Source));
        }
        catch (Exception ex) { return Fail("Não foi possível ler o estado da instalação.", ex.Message); }

        var plan = InstallPlanner.Plan(layout, env.CurrentExecutable, payload.Files, bytes, env.Version, env.Now(), alreadyInstalled);
        return Execute(plan, env);
    }

    public static SetupResult Execute(InstallPlan plan, SetupEnvironment env)
    {
        var layout = plan.Layout;
        try
        {
            // Auditoria R15: o mesmo código do desinstalador (nada foi alterado: desiste antes de qualquer cópia).
            if (env.Processes.CloseInstances(layout.InstallDirectory, env.CurrentProcessId) > 0 ||
                (env.Files.DirectoryExists(layout.LegacyInstallDirectory) && env.Processes.CloseInstances(layout.LegacyInstallDirectory, env.CurrentProcessId) > 0))
                return new SetupResult(SetupBusy.ExitCode, SetupBusy.Message, new[] { "Instância aberta não fechou." });

            if (!plan.RunningFromInstallFolder)
            {
                env.Files.CreateDirectory(layout.InstallDirectory);
                foreach (var file in plan.Files)
                    env.Files.CopyFile(file.Source, Path.Combine(layout.InstallDirectory, file.DestinationName));
            }

            env.Registry.WriteUninstallEntry(SetupPaths.UninstallKeyName, plan.UninstallValues);

            foreach (var shortcut in plan.Shortcuts)
            {
                env.Files.CreateDirectory(Path.GetDirectoryName(shortcut.LinkPath)!);
                env.Shortcuts.Create(shortcut);
            }
            // Atualização vinda de uma versão com o nome antigo: o atalho velho sai (não apaga se não existir).
            foreach (var legacy in layout.LegacyShortcuts)
                if (env.Files.FileExists(legacy)) env.Files.DeleteFile(legacy);
            // Versão até 1.1.0 em Arquivos de Programas\BLACK HOLE: a pasta velha sai (falhar aqui não desfaz a instalação nova).
            if (env.Files.DirectoryExists(layout.LegacyInstallDirectory) && SetupPaths.IsSafeRemovalTarget(layout.LegacyInstallDirectory, env.RemovableRoots))
                try { env.Files.DeleteDirectory(layout.LegacyInstallDirectory); } catch (Exception) { }
        }
        catch (Exception ex)
        {
            return Fail("A instalação não terminou. Nada do Windows foi alterado; rode o instalador de novo.", ex.Message);
        }

        var version = plan.UninstallValues.First(value => value.Name == "DisplayVersion").Value;
        var message = plan.IsUpgrade
            ? $"HIDRA Optimizer atualizado para a versão {version}. Suas configurações foram mantidas."
            : "HIDRA Optimizer instalado. Os atalhos estão na área de trabalho e no menu Iniciar.";
        return new SetupResult(SetupExitCodes.Ok, message, Array.Empty<string>());
    }

    private static SetupResult Fail(string message, string detail) =>
        new(SetupExitCodes.Failed, message, new[] { detail });
}
