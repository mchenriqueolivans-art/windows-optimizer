using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>Programa que abre junto com o Windows (chave Run do registro, atalho na pasta Inicializar ou tarefa agendada no logon).</summary>
public sealed class StartupEntry
{
    public string Name { get; init; } = "";
    public string Command { get; init; } = "";
    public string Source { get; init; } = "";          // ex.: "Registro · usuário"
    public bool Machine { get; init; }                 // HKLM / pasta comum: precisa de administrador
    public bool Enabled { get; set; }
    public string Detail { get; init; } = "";          // descrição · fabricante
    public bool FileMissing { get; init; }

    internal string Kind { get; init; } = "";          // Run | Run32 | Folder | Task
    internal string? FilePath { get; init; }           // só para Folder
    /// <summary>Caminho da tarefa no Agendador (só para Task), ex.: NoPingNoPing.</summary>
    internal string? TaskPath { get; init; }
    /// <summary>Executável que o item abre (nulo = não deu para saber). Usado para medir a memória e classificar.</summary>
    public string? ExePath { get; init; }

    public string State => FileMissing ? "ARQUIVO NÃO EXISTE" : Enabled ? "ATIVADO" : "DESATIVADO";

    /// <summary>Precisa / Pode desligar / Você decide (<see cref="StartupAdvisor"/>).</summary>
    public StartupVerdict Verdict => StartupAdvisor.Classify(Name, ExePath, FileMissing, NotAProgram);

    /// <summary>Valor do Run que nem parece um comando (ex.: "139" ou um código): não abre nada.</summary>
    public bool NotAProgram => Kind is "Run" or "Run32" && string.IsNullOrWhiteSpace(ExePath) &&
                               !string.IsNullOrWhiteSpace(Command) && Command.IndexOfAny(new[] { '\\', '/', '.', ' ' }) < 0;
    public string AdviceTag => Verdict.Tag;
    public string AdviceReason => Verdict.Reason;
}

/// <summary>Item removido, guardado para "Restaurar removidos".</summary>
public sealed class StartupBackup
{
    public string Kind { get; set; } = "";
    public bool Machine { get; set; }
    public string Name { get; set; } = "";
    public string? Command { get; set; }   // registro
    public string? Backup { get; set; }    // pasta: cópia do atalho em %AppData%\ResetExplode\Startup
    public string? Original { get; set; }  // pasta: caminho original
}

/// <summary>
/// Lista, ativa/desativa e remove programas de inicialização. Desativar usa as mesmas chaves StartupApproved do
/// Gerenciador de Tarefas (a entrada continua lá e pode ser religada); remover apaga a entrada, com cópia para desfazer.
/// </summary>
public static class StartupManager
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>Arquivo sumiu de verdade. Apps da Microsoft Store ficam em WindowsApps, pasta que a conta não pode ler:
    /// File.Exists dá falso mesmo com o app instalado (o Claude aparecia como "arquivo não existe").</summary>
    private static bool Missing(string exe) =>
        !File.Exists(exe) && exe.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0;

    private const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    public static string BackupFolder => Path.Combine(AppSettings.Folder, "Startup");

    /// <summary>Os itens ligados que o Hermes desligaria no Modo de Jogo (só "Pode desligar"; "Você decide" nunca entra).</summary>
    public static IReadOnlyList<StartupEntry> Suggested(IEnumerable<StartupEntry> entries) =>
        entries.Where(e => e.Enabled && e.Verdict.Advice == StartupAdvice.Suggest).ToList();

    public static StartupEntry? IntelPanel()
    {
        var entries = new List<StartupEntry>();
        ReadRun(entries, RegistryHive.CurrentUser, RegistryView.Default, "Run", false, "Usuário");
        ReadRun(entries, RegistryHive.LocalMachine, RegistryView.Registry64, "Run", true, "Todos");
        ReadRun(entries, RegistryHive.LocalMachine, RegistryView.Registry32, "Run32", true, "Todos");
        var matches = entries.Where(e => !e.FileMissing && StartupAdvisor.IsIntelPanel(e.ExePath)).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static List<StartupEntry> List()
    {
        var list = new List<StartupEntry>();
        ReadRun(list, RegistryHive.CurrentUser, RegistryView.Default, "Run", false, "Registro · usuário");
        ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry64, "Run", true, "Registro · todos os usuários");
        ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry32, "Run32", true, "Registro · todos os usuários (32 bits)");
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), false, "Pasta Inicializar · usuário");
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), true, "Pasta Inicializar · todos os usuários");
        ReadTasks(list);
        return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void ReadRun(List<StartupEntry> list, RegistryHive hive, RegistryView view, string kind, bool machine, string source)
    {
        try
        {
            using var key = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(RunPath);
            if (key == null) return;
            foreach (var name in key.GetValueNames())
            {
                if (string.IsNullOrEmpty(name)) continue;
                string cmd = key.GetValue(name)?.ToString() ?? "";
                string? exe = ExeFromCommand(cmd);
                list.Add(new StartupEntry
                {
                    Name = name, Command = cmd, Source = source, Machine = machine, Kind = kind, ExePath = exe,
                    Enabled = IsApproved(machine, kind, name),
                    Detail = Describe(exe), FileMissing = exe != null && Missing(exe),
                });
            }
        }
        catch { }
    }

    private static void ReadFolder(List<StartupEntry> list, string folder, bool machine, string source)
    {
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            foreach (var file in Directory.GetFiles(folder))
            {
                string fn = Path.GetFileName(file);
                if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                string? target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutTarget(file) : null;
                string? exe = target != null ? ExeFromCommand(target) : file;
                list.Add(new StartupEntry
                {
                    Name = Path.GetFileNameWithoutExtension(fn), Command = target ?? file, Source = source, Machine = machine,
                    Kind = "Folder", FilePath = file, ExePath = exe,
                    Enabled = IsApproved(machine, "StartupFolder", fn),
                    Detail = Describe(exe), FileMissing = target != null && exe != null && Missing(exe),
                });
            }
        }
        catch { }
    }

    // ----- tarefas agendadas que abrem no logon (5 Dez 2026: P3ninha e NoPing abriam por aqui e a tela não via) -----

    /// <summary>
    /// Tarefas de outros programas com gatilho de logon ou de inicialização do PC. As do Windows (Microsoft) e as do
    /// próprio Hermes ficam de fora (<see cref="StartupTaskRules"/>). Lê pelo Agendador (COM), sem rodar nada.
    /// </summary>
    private static void ReadTasks(List<StartupEntry> list)
    {
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) return;
            dynamic service = Activator.CreateInstance(type)!;
            service.Connect();
            WalkTasks(service.GetFolder("\\"), list, 0);
        }
        catch { }
    }

    private static void WalkTasks(dynamic folder, List<StartupEntry> list, int depth)
    {
        if (depth > 6) return;
        string folderPath = folder.Path;
        if (folderPath.StartsWith(@"Microsoft", StringComparison.OrdinalIgnoreCase) || folderPath.StartsWith(@"BlackHole", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            foreach (dynamic task in folder.GetTasks(1)) // 1 = inclui as ocultas
            {
                try
                {
                    string path = task.Path;
                    if (!StartupTaskRules.IsAllowed(path)) continue;
                    dynamic definition = task.Definition;
                    bool atLogon = false;
                    foreach (dynamic trigger in definition.Triggers)
                    {
                        int kind = trigger.Type;
                        if (kind is 8 or 9) { atLogon = true; break; } // 8 = inicialização do PC, 9 = logon
                    }
                    if (!atLogon) continue;
                    string command = "";
                    string? exe = null;
                    foreach (dynamic action in definition.Actions)
                    {
                        int kind = action.Type;
                        if (kind != 0) continue; // 0 = abrir programa
                        string program = (action.Path as string ?? "").Trim().Trim('"');
                        string args = action.Arguments as string ?? "";
                        command = args.Length == 0 ? program : $"\"{program}\" {args}";
                        exe = program.Length == 0 ? null : ExeFromCommand($"\"{program}\"");
                        break;
                    }
                    list.Add(new StartupEntry
                    {
                        Name = task.Name, Command = command, Source = "Tarefa agendada · " + path, Machine = true, Kind = "Task",
                        TaskPath = path, ExePath = exe, Enabled = (bool)task.Enabled,
                        Detail = Describe(exe), FileMissing = exe != null && Missing(exe),
                    });
                }
                catch { }
            }
            foreach (dynamic sub in folder.GetFolders(0)) WalkTasks(sub, list, depth + 1);
        }
        catch { }
    }

    // ----- ativar / desativar (StartupApproved, como o Gerenciador de Tarefas) -----

    private static string ApprovedKind(StartupEntry e) => e.Kind == "Folder" ? "StartupFolder" : e.Kind;
    private static string ApprovedName(StartupEntry e) => e.Kind == "Folder" ? Path.GetFileName(e.FilePath!) : e.Name;

    private static bool IsApproved(bool machine, string kind, string name)
    {
        try
        {
            using var key = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(ApprovedPath + kind);
            // 02/06 = ativado, 03/07 = desativado; sem valor = ativado
            return key?.GetValue(name) is not byte[] { Length: > 0 } b || (b[0] & 1) == 0;
        }
        catch { return true; }
    }

    public static void SetEnabled(StartupEntry e, bool enabled)
    {
        if (e.Kind == "Task")
        {
            // Tarefa agendada: liga/desliga pelo schtasks (/ENABLE, /DISABLE), com o estado anterior no diário (Desfazer).
            var target = ScheduledTaskAccessor.TargetFor(e.TaskPath ?? "");
            if (!StartupTaskRules.IsAllowed(target.Location)) throw new InvalidOperationException("Tarefa que o aplicativo não altera.");
            Journaled("Inicialização · " + e.Name, new[] { target }, restoring: false, () =>
                new ScheduledTaskAccessor(WindowsProcessRunner.Run).Write(target, ChangeValue.Of(enabled ? "Enabled" : "Disabled")));
            e.Enabled = enabled;
            return;
        }
        var data = new byte[12];
        data[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
        Journaled("Inicialização · " + e.Name, new[] { ApprovedTarget(e.Machine, ApprovedKind(e), ApprovedName(e)) }, restoring: false, () =>
        {
            using var key = (e.Machine ? Registry.LocalMachine : Registry.CurrentUser).CreateSubKey(ApprovedPath + ApprovedKind(e));
            key.SetValue(ApprovedName(e), data, RegistryValueKind.Binary);
        });
        e.Enabled = enabled;
    }

    // ----- diário de alterações -----

    /// <summary>Alvo exato do estado ligado/desligado (StartupApproved) de um item.</summary>
    public static ChangeTarget ApprovedTarget(bool machine, string approvedKind, string approvedName) =>
        new(ChangeKind.StartupItem, (machine ? Registry.LocalMachine.Name : Registry.CurrentUser.Name) + @"\" + ApprovedPath + approvedKind, approvedName);

    /// <summary>Alvo exato da linha de comando na chave Run (a de 32 bits fica em WOW6432Node).</summary>
    public static ChangeTarget RunTarget(bool machine, string kind, string name) =>
        new(ChangeKind.StartupItem,
            !machine ? Registry.CurrentUser.Name + @"\" + RunPath
            : kind == "Run32" ? Registry.LocalMachine.Name + @"\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"
            : Registry.LocalMachine.Name + @"\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
            name);

    // Os itens da pasta Inicializar são arquivos movidos para a cópia de "Restaurar removidos": só o estado
    // StartupApproved deles vai para o diário (lacuna conhecida: o restaurador não move atalhos).
    private static void Journaled(string title, IReadOnlyList<ChangeTarget> targets, bool restoring, Action action)
    {
        var recorder = ChangeRecorder.Ambient;
        RuntimeGuards.RequireWritable(recorder); // M1: modo de teste nunca grava; sem diário no app, recusa.
        if (recorder is null)
        {
            action();
            return;
        }
        recorder.Run(targets.Select(target => new PlannedChange("startup", title, target)).ToArray(), action, restoring: restoring);
    }

    // ----- remover / restaurar -----

    public static StartupBackup Remove(StartupEntry e)
    {
        if (e.Kind == "Task") throw new InvalidOperationException("Tarefa agendada só liga e desliga; nada foi removido.");
        StartupBackup b = null!;
        var targets = new List<ChangeTarget> { ApprovedTarget(e.Machine, ApprovedKind(e), ApprovedName(e)) };
        if (e.Kind != "Folder") targets.Add(RunTarget(e.Machine, e.Kind, e.Name));
        Journaled("Inicialização · " + e.Name, targets, restoring: false, () =>
        {
            if (e.Kind == "Folder")
            {
                // Atalho de todos os usuários: a cópia fica na pasta protegida (só administradores), senão qualquer
                // programa da conta trocaria o arquivo que o "Restaurar" devolve para a pasta Inicializar comum.
                // Auditoria R3: nada de File.Move pelo caminho; as duas pastas são abertas pelo handle, sem seguir
                // redirecionamento, e o atalho é copiado byte a byte e apagado pelo próprio handle.
                var startup = StartupFolder(e.Machine);
                var name = Path.GetFileName(e.FilePath!);
                if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(e.FilePath!)), Path.TrimEndingDirectorySeparator(startup), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("O atalho não está na pasta Inicializar; nada foi movido.");
                var folder = e.Machine ? ProtectedFolders.EnsureStartupBackupFolder() : BackupFolder;
                var copyName = $"{DateTime.Now:yyyyMMdd-HHmmss}-{name}";
                StartupFileMover.Move(FolderContainer(e.Machine), startup, name, FolderContainer(e.Machine), folder, copyName);
                b = new StartupBackup { Kind = e.Kind, Machine = e.Machine, Name = e.Name, Backup = Path.Combine(folder, copyName), Original = e.FilePath };
            }
            else
            {
                using var key = RegistryKey.OpenBaseKey(e.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                                                        e.Kind == "Run32" ? RegistryView.Registry32 : e.Machine ? RegistryView.Registry64 : RegistryView.Default)
                                           .OpenSubKey(RunPath, writable: true)
                                ?? throw new InvalidOperationException("Chave Run não encontrada.");
                key.DeleteValue(e.Name);
                b = new StartupBackup { Kind = e.Kind, Machine = e.Machine, Name = e.Name, Command = e.Command };
            }
            try
            {
                using var ap = (e.Machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(ApprovedPath + ApprovedKind(e), writable: true);
                ap?.DeleteValue(ApprovedName(e), throwOnMissingValue: false);
            }
            catch { }
        });
        return b;
    }

    /// <summary>
    /// Devolve um item removido. O que vem de <c>settings.json</c> (editável por qualquer programa da conta) só serve
    /// para achar o item: o comando é o do diário e o caminho do atalho é refeito pela pasta Inicializar conhecida
    /// (<see cref="StartupRestoreRules"/>). Nunca sobrescreve nada; lança com o motivo quando recusa.
    /// </summary>
    public static void Restore(StartupBackup b)
    {
        RuntimeGuards.ThrowIfTestMode();
        if (!StartupRestoreRules.Kinds.Contains(b.Kind) || string.IsNullOrEmpty(b.Name) || b.Name.Length > 260 || b.Name.Any(char.IsControl))
            throw new InvalidOperationException("Item removido com dados inválidos; nada foi gravado.");
        if (b.Kind == "Folder")
        {
            RestoreShortcut(b);
            return;
        }

        var view = b.Kind == "Run32" ? RegistryView.Registry32 : b.Machine ? RegistryView.Registry64 : RegistryView.Default;
        using (var current = RegistryKey.OpenBaseKey(b.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, view).OpenSubKey(RunPath))
        {
            var existing = current?.GetValue(b.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            if (existing is not null && string.Equals(existing, b.Command, StringComparison.Ordinal)) return; // já voltou (ex.: "Desfazer")
            if (current?.GetValueNames().Contains(b.Name, StringComparer.OrdinalIgnoreCase) == true)
                throw new InvalidOperationException("Já existe outro programa com esse nome na inicialização; nada foi sobrescrito.");
        }
        var target = RunTarget(b.Machine, b.Kind, b.Name);
        var userSid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        var command = StartupRestoreRules.JournalCommand(RestoreRuntime.JournalEntries(), target, userSid, b.Command)
            ?? throw new InvalidOperationException("Este item não consta no diário como removido pelo HIDRA Optimizer; nada foi gravado.");
        Journaled("Inicialização · " + b.Name, new[] { target }, restoring: true, () =>
        {
            using var key = RegistryKey.OpenBaseKey(b.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, view).CreateSubKey(RunPath);
            key.SetValue(b.Name, command, RegistryValueKind.String);
        });
    }

    private static void RestoreShortcut(StartupBackup b)
    {
        var userStartup = StartupFolder(machine: false);
        var commonStartup = StartupFolder(machine: true);
        var machineCopies = Path.Combine(ProtectedFolders.AppRoot, ProtectedFolders.StartupBackupFolderName);
        if (StartupRestoreRules.FolderProblem(b.Kind, b.Machine, b.Original, b.Backup, userStartup, commonStartup, BackupFolder, machineCopies,
                out var original) is { } problem)
            throw new InvalidOperationException(problem);
        var backup = Path.GetFullPath(b.Backup!);
        // Auditoria R3: a pasta de cópias e a pasta Inicializar são abertas pelo handle, sem seguir redirecionamento e
        // conferidas dentro do perfil (ou do ProgramData, para todos os usuários); o atalho é copiado byte a byte para
        // um arquivo NOVO criado relativo ao handle da pasta Inicializar (nunca sobrescreve) e a cópia sai pelo handle.
        try
        {
            StartupFileMover.Move(FolderContainer(b.Machine), Path.GetDirectoryName(backup)!, Path.GetFileName(backup),
                FolderContainer(b.Machine), Path.GetDirectoryName(original!)!, Path.GetFileName(original!));
        }
        catch (FileNotFoundException) { throw new InvalidOperationException("A cópia do atalho não existe mais."); }
        catch (IOException ex) { throw new InvalidOperationException(ex.Message + " Nada foi movido.", ex); }
    }

    /// <summary>Pasta Inicializar pela pasta conhecida do Windows.</summary>
    private static string StartupFolder(bool machine) =>
        Environment.GetFolderPath(machine ? Environment.SpecialFolder.CommonStartup : Environment.SpecialFolder.Startup);

    /// <summary>
    /// Pasta de partida das conferências: o perfil (HKLM\...\ProfileList) para o usuário, o ProgramData para todos os
    /// usuários. Uma pasta Inicializar redirecionada para fora dela é recusada.
    /// </summary>
    private static string FolderContainer(bool machine) => machine ? ProtectedFolders.ProgramData : KnownFolders.Profile;

    // ----- utilidades -----

    /// <summary>Extrai o executável da linha de comando ("C:\x\a.exe" -min  →  C:\x\a.exe).</summary>
    public static string? ExeFromCommand(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.Length == 0) return null;
        string path;
        if (cmd[0] == '"')
        {
            int end = cmd.IndexOf('"', 1);
            if (end <= 1) return null;
            path = cmd[1..end];
        }
        else
        {
            int exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            int sp = cmd.IndexOf(' ');
            path = exe > 0 ? cmd[..(exe + 4)] : sp > 0 ? cmd[..sp] : cmd;
        }
        if (Path.IsPathRooted(path)) return path;
        // "rundll32.exe ..." e afins: procura no System32; se não achar, não dá para saber onde está
        string sys = Path.Combine(Environment.SystemDirectory, path);
        return File.Exists(sys) ? sys : null;
    }

    private static string Describe(string? exe)
    {
        try
        {
            if (exe == null || !File.Exists(exe)) return "";
            var v = FileVersionInfo.GetVersionInfo(exe);
            return string.Join(" · ", new[] { v.FileDescription, v.CompanyName }
                .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).Distinct());
        }
        catch { return ""; }
    }

    private static string? ShortcutTarget(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic sc = shell.CreateShortcut(lnk);
            string target = sc.TargetPath;
            string args = sc.Arguments;
            if (string.IsNullOrEmpty(target)) return null;
            return string.IsNullOrEmpty(args) ? target : $"\"{target}\" {args}";
        }
        catch { return null; }
    }
}
