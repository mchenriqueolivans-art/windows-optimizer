using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace ResetExplode;

// Implementações reais do instalador. Tocam o Windows: só o app as usa, nunca os testes
// (este arquivo não está ligado em NexPerformance.Tests.csproj).

/// <summary>Monta o ambiente real e roda --install / --uninstall.</summary>
public static class SetupRuntime
{
    /// <summary>Pastas conhecidas do Windows (não variáveis de ambiente, que o usuário comum pode trocar).</summary>
    public static SetupLayout DefaultLayout() => SetupLayout.For(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

    public static SetupEnvironment CreateEnvironment(IRestoreAll restore)
    {
        var system = SetupPaths.RequireLocalAbsolute(Environment.GetFolderPath(Environment.SpecialFolder.System), "System32");
        var programFiles = SetupPaths.RequireLocalAbsolute(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Arquivos de Programas");
        var programData = SetupPaths.RequireLocalAbsolute(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ProgramData");
        return new SetupEnvironment
        {
            Layout = DefaultLayout(),
            Files = new WindowsSetupFileSystem(),
            Registry = new WindowsUninstallRegistry(),
            Shortcuts = new ShellLinkShortcutCreator(),
            Processes = new WindowsProcessControl(),
            Tasks = new SchtasksScheduledTasks(system),
            Deferred = new WindowsDeferredDeleter(system),
            Prompt = new GlassSetupPrompt(),
            Restore = restore,
            CurrentExecutable = Environment.ProcessPath ?? throw new InvalidOperationException("Caminho do executável desconhecido."),
            CurrentProcessId = Environment.ProcessId,
            Version = typeof(SetupCommands).Assembly.GetName().Version ?? new Version(0, 0, 0),
            DocumentsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            RemovableRoots = new[] { programFiles, programData },
        };
    }

    /// <summary>Ponto de entrada usado pelo App: <c>--install</c>, <c>--uninstall</c> e a limpeza final do restaurador.</summary>
    public static int Run(SetupCommand command, IRestoreAll restore)
    {
        try
        {
            return SetupCommands.Run(command, CreateEnvironment(restore));
        }
        catch (Exception ex)
        {
            if (!command.Quiet)
            {
                try { new GlassSetupPrompt().Inform("O instalador parou com erro:\n\n" + ex.Message, true); }
                catch { }
            }
            return SetupExitCodes.Failed;
        }
    }
}

public sealed class WindowsSetupFileSystem : IFileSystem
{
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public long FileSize(string path) => new FileInfo(path).Length;

    public void CreateDirectory(string path) => Directory.CreateDirectory(SetupPaths.RequireLocalAbsolute(path, "Pasta"));

    public void CopyFile(string source, string destination)
    {
        SetupPaths.RequireLocalAbsolute(source, "Origem");
        SetupPaths.RequireLocalAbsolute(destination, "Destino");
        var temporary = destination + ".novo-" + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(source, temporary, overwrite: false);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public void DeleteFile(string path)
    {
        var info = new FileInfo(SetupPaths.RequireLocalAbsolute(path, "Arquivo"));
        if (!info.Exists) return;
        info.Attributes = FileAttributes.Normal;
        info.Delete();
    }

    public void DeleteDirectory(string path)
    {
        var root = new DirectoryInfo(SetupPaths.RequireLocalAbsolute(path, "Pasta"));
        if (!root.Exists) return;
        DeleteTree(root);
    }

    /// <summary>Apaga sem seguir junções/links: o link é removido, o destino dele nunca é tocado.</summary>
    private static void DeleteTree(DirectoryInfo directory)
    {
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) { directory.Delete(); return; }
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo child) { DeleteTree(child); continue; }
            entry.Attributes = FileAttributes.Normal;
            entry.Delete();
        }
        directory.Attributes = FileAttributes.Directory;
        directory.Delete();
    }

    /// <summary>
    /// Relatório novo em Documentos. O desinstalador roda como administrador e Documentos é do usuário: o arquivo é
    /// criado NOVO pelo handle da pasta, aberta sem seguir redirecionamento e conferida dentro do perfil (auditoria R2).
    /// </summary>
    public string WriteNewTextFile(string directory, string fileName, string text)
    {
        var folder = SetupPaths.RequireLocalAbsolute(directory, "Documentos");
        if (fileName != Path.GetFileName(fileName)) throw new ArgumentException("Nome de arquivo inválido.", nameof(fileName));
        using var handle = SafeUserFiles.OpenFolder(folder, create: true);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble()
            .Concat(new UTF8Encoding(false).GetBytes(text.ReplaceLineEndings("\r\n"))).ToArray();
        for (var n = 1; n <= 50; n++)
        {
            var name = n == 1 ? fileName : $"{stem} ({n}){extension}";
            try
            {
                // Arquivo novo: falha se já existe qualquer coisa com o nome (inclusive um link plantado); nunca sobrescreve.
                handle.CreateNew(name, bytes);
                return Path.Combine(handle.FinalPath, name);
            }
            catch (IOException) when (handle.Exists(name))
            {
            }
        }
        throw new IOException("Não foi possível criar o relatório em " + folder);
    }
}

/// <summary>Só a chave HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\&lt;nome&gt;, visão 64 bits.</summary>
public sealed class WindowsUninstallRegistry : IRegistryWriter
{
    private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    private static string KeyPath(string keyName)
    {
        if (string.IsNullOrWhiteSpace(keyName) || keyName.IndexOfAny(new[] { '\\', '/' }) >= 0)
            throw new ArgumentException("Nome de chave inválido.", nameof(keyName));
        return UninstallRoot + keyName;
    }

    private static RegistryKey Machine() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    public bool UninstallEntryExists(string keyName)
    {
        using var machine = Machine();
        using var key = machine.OpenSubKey(KeyPath(keyName));
        return key is not null;
    }

    public void WriteUninstallEntry(string keyName, IReadOnlyList<RegistryValueSpec> values)
    {
        using var machine = Machine();
        using var key = machine.CreateSubKey(KeyPath(keyName), writable: true)
            ?? throw new InvalidOperationException("Não foi possível criar a entrada de desinstalação.");
        foreach (var value in values)
            key.SetValue(value.Name, value.Value, value.IsDWord ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    public void DeleteUninstallEntry(string keyName)
    {
        using var machine = Machine();
        machine.DeleteSubKeyTree(KeyPath(keyName), throwOnMissingSubKey: false);
    }
}

/// <summary>Atalho .lnk pela interface do Shell (IShellLinkW), sem rodar script nem programa externo.</summary>
public sealed class ShellLinkShortcutCreator : IShortcutCreator
{
    public void Create(ShortcutSpec shortcut)
    {
        SetupPaths.RequireLocalAbsolute(shortcut.LinkPath, "Atalho");
        SetupPaths.RequireLocalAbsolute(shortcut.TargetPath, "Destino do atalho");
        var link = (IShellLinkW)new ShellLinkCoClass();
        try
        {
            link.SetPath(shortcut.TargetPath);
            link.SetWorkingDirectory(shortcut.WorkingDirectory);
            link.SetIconLocation(shortcut.IconPath, 0);
            link.SetDescription(shortcut.Description);
            link.SetArguments("");
            ((IPersistFile)link).Save(shortcut.LinkPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}

/// <summary>Fecha cópias abertas do programa: pede para fechar, espera 10 s, depois encerra.</summary>
public sealed class WindowsProcessControl : IProcessControl
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder buffer, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static string? ImagePath(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public int CloseInstances(string directory, int exceptProcessId)
    {
        var targets = new List<Process>();
        foreach (var process in Process.GetProcesses())
        {
            var image = process.Id == exceptProcessId || process.Id <= 4 ? null : ImagePath(process.Id);
            // R5: o lançador sai sozinho com o núcleo dele; só os núcleos contam como app aberto.
            if (image is not null && SetupPaths.IsSameOrInside(image, directory) && !LauncherProcesses.IsLauncher(image, File.Exists)) targets.Add(process);
            else process.Dispose();
        }
        try
        {
            // Nunca Kill (BUGS 7): pede para fechar e espera até 2 minutos enquanto o app termina a etapa que está rodando.
            int Open() => targets.Count(process =>
            {
                try { return !process.HasExited; }
                catch { return true; }
            });
            var clock = Stopwatch.StartNew();
            return InstanceClosePolicy.CloseAndWait(
                () =>
                {
                    foreach (var process in targets)
                    {
                        try { if (!process.HasExited) process.CloseMainWindow(); }
                        catch { /* conferido pela contagem */ }
                    }
                    // App na bandeja não tem janela principal: o pedido vai pelo evento que ele escuta.
                    AppExitSignal.Signal();
                },
                Open, () => clock.Elapsed, step => Thread.Sleep(step));
        }
        finally
        {
            foreach (var process in targets) process.Dispose();
        }
    }
}

/// <summary>Tarefas agendadas pelo schtasks.exe de System32 (caminho completo, argumentos em lista).</summary>
public sealed class SchtasksScheduledTasks : IScheduledTasks
{
    private readonly string _system;
    private readonly string _schtasks;

    public SchtasksScheduledTasks(string systemDirectory)
    {
        _system = SetupPaths.RequireLocalAbsolute(systemDirectory, "System32");
        _schtasks = SetupPaths.SystemExecutable(_system, "schtasks.exe");
    }

    public bool Exists(string taskName) => Run("/Query", "/TN", Validate(taskName)) == 0;

    public void Remove(string taskName)
    {
        if (!Exists(taskName)) return;
        var code = Run("/Delete", "/TN", Validate(taskName), "/F");
        if (code != 0 && Exists(taskName))
            throw new InvalidOperationException($"schtasks não removeu a tarefa \"{taskName}\" (código {code}).");
    }

    private static string Validate(string taskName)
    {
        if (string.IsNullOrWhiteSpace(taskName) || taskName.Any(c => c == '"' || char.IsControl(c)))
            throw new ArgumentException("Nome de tarefa inválido.", nameof(taskName));
        return taskName;
    }

    private int Run(params string[] arguments)
    {
        if (!File.Exists(_schtasks)) throw new FileNotFoundException("schtasks.exe não encontrado.", _schtasks);
        var start = new ProcessStartInfo(_schtasks)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _system,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("schtasks não iniciou.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            try { process.Kill(); } catch { }
            throw new TimeoutException("schtasks não respondeu.");
        }
        System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { output, error }, 5_000);
        return process.ExitCode;
    }
}

/// <summary>
/// Apaga depois que o processo sai: cmd.exe de System32 com os comandos na linha (ver <see cref="DeferredDelete"/>).
/// Se não der, agenda com MoveFileEx para o próximo reinício (exige administrador, que o app já é).
/// </summary>
public sealed class WindowsDeferredDeleter : IDeferredDeleter
{
    private const int MoveFileDelayUntilReboot = 0x4;
    private readonly string _system;

    public WindowsDeferredDeleter(string systemDirectory) =>
        _system = SetupPaths.RequireLocalAbsolute(systemDirectory, "System32");

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "MoveFileExW")]
    private static extern bool MoveFileEx(string existingFileName, string? newFileName, int flags);

    public DeferredDeleteResult Schedule(IReadOnlyList<string> directories)
    {
        string firstError;
        try
        {
            var launch = DeferredDelete.BuildCommand(_system, directories);
            if (!File.Exists(launch.FileName)) throw new FileNotFoundException("cmd.exe não encontrado.", launch.FileName);
            var start = new ProcessStartInfo(launch.FileName, launch.Arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = launch.WorkingDirectory,
            };
            using var process = Process.Start(start) ?? throw new InvalidOperationException("cmd.exe não iniciou.");
            return new DeferredDeleteResult(DeferredDeleteMethod.AfterExit, launch.FileName);
        }
        catch (Exception ex)
        {
            firstError = ex.Message;
        }

        try
        {
            foreach (var directory in directories) ScheduleAtReboot(SetupPaths.RequireLocalAbsolute(directory, "Pasta"));
            return new DeferredDeleteResult(DeferredDeleteMethod.AtReboot, firstError);
        }
        catch (Exception ex)
        {
            return new DeferredDeleteResult(DeferredDeleteMethod.Failed, firstError + " / " + ex.Message);
        }
    }

    /// <summary>Arquivos primeiro, pastas depois (o Windows só apaga pasta vazia no reinício). Links são removidos, não seguidos.</summary>
    private static void ScheduleAtReboot(string directory)
    {
        var root = new DirectoryInfo(directory);
        if (!root.Exists) return;
        var order = new List<string>();
        void Walk(DirectoryInfo current)
        {
            if (!current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                foreach (var entry in current.EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo child) Walk(child);
                    else order.Add(entry.FullName);
                }
            order.Add(current.FullName);
        }
        Walk(root);
        foreach (var path in order)
            if (!MoveFileEx(path, null, MoveFileDelayUntilReboot))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "MoveFileEx: " + path);
    }
}

/// <summary>
/// Perguntas e avisos do instalador no vidro do app (<see cref="GlassDialog"/>). Sem aplicativo WPF rodando
/// (não deveria acontecer: o App chama o instalador já com os recursos carregados), cai na caixa do Windows.
/// </summary>
public sealed class GlassSetupPrompt : ISetupPrompt
{
    public bool Confirm(string message)
    {
        message = Loc.T(message);
        if (Application.Current is null)
            return MessageBox.Show(message, SetupPaths.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        var (title, text) = Split(message);
        return GlassDialog.Ask(null, title, text, "CONTINUAR", "CANCELAR");
    }

    public void Inform(string message, bool isError)
    {
        message = Loc.T(message);
        if (Application.Current is null)
        {
            MessageBox.Show(message, SetupPaths.ProductName, MessageBoxButton.OK, isError ? MessageBoxImage.Warning : MessageBoxImage.Information);
            return;
        }
        var (title, text) = Split(message);
        GlassDialog.Tell(null, isError ? "Atenção" : SetupPaths.ProductName, title + (text.Length > 0 ? "\n\n" + text : ""));
    }

    /// <summary>A primeira linha vira o título quando é uma pergunta curta ("Desinstalar o BLACK HOLE?").</summary>
    private static (string Title, string Text) Split(string message)
    {
        var text = (message ?? "").Trim();
        var cut = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (cut > 0 && cut <= 60) return (text[..cut].Trim(), text[(cut + 2)..].Trim());
        return (text.Length <= 60 ? text : SetupPaths.ProductName, text.Length <= 60 ? "" : text);
    }
}
