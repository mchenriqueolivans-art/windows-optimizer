using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace ResetExplode;

// Só no aplicativo: ACL real, DPAPI real e Agendador de Tarefas real. Nunca executados pelos testes.

/// <summary>
/// Aplica <see cref="FolderAclDefinition"/> com as APIs de segurança do Windows, sem nunca seguir um redirecionamento:
/// junções e links de dentro são apagados (só o link) antes da ACL, e arquivos com mais de um nome (link físico para
/// um arquivo de outro lugar) não têm a ACL trocada.
/// </summary>
public sealed class WindowsFolderAclApplier : IFolderAclApplier
{
    public void Apply(string directory, FolderAclDefinition definition)
    {
        var folders = new WindowsProtectedFolderSystem();
        var info = new DirectoryInfo(directory);
        if (folders.IsReparsePoint(info.FullName))
            throw new IOException("A pasta protegida é um redirecionamento; nenhuma permissão foi alterada.");
        ProtectedFolders.RemoveLinksBelow(folders, info.FullName);
        info.SetAccessControl(WindowsProtectedFolderSystem.DirectorySecurityFor(definition));

        // O que já estava dentro passa a herdar só desta pasta. Nada é seguido: um redirecionamento que apareça
        // agora é apagado e pulado.
        var owner = new SecurityIdentifier(definition.OwnerSid);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(info);
        while (pending.Count > 0)
        {
            foreach (var entry in pending.Pop().EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    folders.DeleteLink(entry.FullName);
                    continue;
                }
                if (entry is FileInfo file)
                {
                    if (WindowsProtectedFolderSystem.LinkCount(file.FullName) != 1) continue;
                    var fileSecurity = new FileSecurity();
                    fileSecurity.SetOwner(owner);
                    fileSecurity.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                    file.SetAccessControl(fileSecurity);
                }
                else if (entry is DirectoryInfo child)
                {
                    var childSecurity = new DirectorySecurity();
                    childSecurity.SetOwner(owner);
                    childSecurity.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                    child.SetAccessControl(childSecurity);
                    pending.Push(child);
                }
            }
        }
    }

    public bool HasTrustedOwner(string path) =>
        ProtectedFolders.IsTrustedOwner(new WindowsProtectedFolderSystem().OwnerSid(path));
}

/// <summary>As operações reais de <see cref="IProtectedFolderSystem"/> (atributos do próprio item, nunca do destino).</summary>
public sealed class WindowsProtectedFolderSystem : IProtectedFolderSystem
{
    public static DirectorySecurity DirectorySecurityFor(FolderAclDefinition definition)
    {
        var security = new DirectorySecurity();
        security.SetOwner(new SecurityIdentifier(definition.OwnerSid));
        security.SetAccessRuleProtection(isProtected: definition.InheritanceDisabled, preserveInheritance: false);
        foreach (var rule in definition.Allow)
        {
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(rule.Sid),
                rule.Rights == FolderRights.FullControl ? FileSystemRights.FullControl : FileSystemRights.ReadAndExecute,
                rule.AppliesToChildren ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow));
        }
        return security;
    }

    private static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    public bool Exists(string path) => Attributes(path) is not null;
    public bool IsDirectory(string path) => Attributes(path) is { } attributes && (attributes & FileAttributes.Directory) != 0;
    public bool IsReparsePoint(string path) => Attributes(path) is { } attributes && (attributes & FileAttributes.ReparsePoint) != 0;

    public string? OwnerSid(string path)
    {
        try
        {
            FileSystemSecurity security = IsDirectory(path)
                ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner)
                : new FileInfo(path).GetAccessControl(AccessControlSections.Owner);
            return (security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier)?.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    public IEnumerable<string> Children(string directory) => Directory.EnumerateFileSystemEntries(directory).ToArray();

    public void CreateProtectedDirectory(string path, FolderAclDefinition definition) =>
        new DirectoryInfo(path).Create(DirectorySecurityFor(definition));

    public void SetProtectedAcl(string path, FolderAclDefinition definition)
    {
        if (IsReparsePoint(path)) throw new IOException("A pasta protegida é um redirecionamento; nenhuma permissão foi alterada.");
        new DirectoryInfo(path).SetAccessControl(DirectorySecurityFor(definition));
    }

    public void Rename(string path, string newPath)
    {
        if (IsDirectory(path)) Directory.Move(path, newPath);
        else File.Move(path, newPath);
    }

    public void DeleteLink(string path)
    {
        if (!IsReparsePoint(path)) throw new InvalidOperationException("Só redirecionamentos são apagados aqui.");
        // RemoveDirectory/DeleteFile num redirecionamento apagam o link, nunca o destino.
        if (IsDirectory(path)) Directory.Delete(path, recursive: false);
        else File.Delete(path);
    }

    /// <summary>Quantos nomes (links físicos) o arquivo tem; <see cref="uint.MaxValue"/> quando não dá para saber.</summary>
    public static uint LinkCount(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandle(handle, out var info) ? info.NumberOfLinks : uint.MaxValue;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return uint.MaxValue; }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out ByHandleFileInformation information);
}

public static partial class ProtectedFolders
{
    /// <summary>
    /// Pasta das cópias dos logs de eventos (<c>%ProgramData%\BlackHole\Logs</c>), criada já protegida e conferida
    /// como a de restauração. Quem exporta logs usa este caminho em vez de criar a pasta e aplicar ACL por conta própria.
    /// </summary>
    public static string EnsureLogsFolder() => EnsureUnderAppRoot(LogsFolderName);

    /// <summary><c>%ProgramData%\BlackHole\Restauracao</c> (diário, chave, restaurador).</summary>
    public static string EnsureRestoreRoot() => EnsureUnderAppRoot(RestoreFolderName);

    /// <summary>Cópias dos atalhos removidos da pasta Inicializar de todos os usuários.</summary>
    public static string EnsureStartupBackupFolder() => EnsureUnderAppRoot(StartupBackupFolderName);

    /// <summary>Pacote da atualização do app (baixado e extraído aqui; o instalador roda daqui, por isso só ADM grava).</summary>
    public static string EnsureUpdateFolder() => EnsureUnderAppRoot(AppUpdate.FolderName);

    private static string EnsureUnderAppRoot(string leaf)
    {
        // Auditoria R10: uma BlackHole plantada e presa vira uma raiz alternativa, guardada em HKLM.
        var result = Ensure(new WindowsProtectedFolderSystem(), ProgramData, new[] { AppFolderFor(RootStore), leaf }, allowAlternateTop: true);
        if (result.AlternateTop is { } alternate) RootStore?.Write(alternate);
        return result.Path;
    }
}

/// <summary>Nome da raiz alternativa em <c>HKLM\SOFTWARE\BlackHole</c> (valor "PastaProtegida"); só administrador grava.</summary>
public sealed class HklmAlternateRootStore : IAlternateRootStore
{
    private const string KeyPath = @"SOFTWARE\BlackHole";
    private const string ValueName = "PastaProtegida";

    public string? Read()
    {
        using var machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
        using var key = machine.OpenSubKey(KeyPath);
        return key?.GetValue(ValueName) as string;
    }

    public void Write(string folderName)
    {
        if (!ProtectedFolders.IsAppFolderName(folderName)) throw new ArgumentException("Nome de pasta inválido.", nameof(folderName));
        using var machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
        using var key = machine.CreateSubKey(KeyPath, writable: true);
        key.SetValue(ValueName, folderName, Microsoft.Win32.RegistryValueKind.String);
    }
}


/// <summary>
/// Segredo da máquina protegido pelo DPAPI no escopo da máquina, com entropia adicional, guardado em
/// <c>chave-maquina.bin</c> na pasta só de administradores. O escopo da máquina deixa qualquer processo do PC
/// desembrulhar o blob; quem impede a leitura é a ACL (usuários comuns não abrem o arquivo). Um arquivo de
/// chave cujo dono não seja Administradores/SYSTEM (plantado antes do app) é recusado.
/// </summary>
public sealed class DpapiMachineSecretStore : IMachineSecretStore
{
    public const string FileName = RestoreStorage.KeyFileName;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BLACKHOLE/Restauracao/chave-da-maquina/v1");
    private readonly string _path;
    private readonly IFolderAclApplier _acl;

    public DpapiMachineSecretStore(string directory, IFolderAclApplier acl)
    {
        _path = Path.Combine(directory, FileName);
        _acl = acl;
    }

    public byte[] GetOrCreateSecret()
    {
        if (File.Exists(_path))
        {
            if (!_acl.HasTrustedOwner(_path))
                throw new UntrustedDataException("o arquivo da chave da máquina não pertence a Administradores/SYSTEM");
            return ProtectedData.Unprotect(File.ReadAllBytes(_path), Entropy, DataProtectionScope.LocalMachine);
        }
        var secret = RandomNumberGenerator.GetBytes(32);
        DurableFile.WriteAllBytes(_path, ProtectedData.Protect(secret, Entropy, DataProtectionScope.LocalMachine));
        return secret;
    }
}

/// <summary>Registra a tarefa por <c>schtasks /Create /XML</c> e remove por <c>schtasks /Delete</c>.</summary>
public sealed class SchtasksRestoreTaskScheduler : IRestoreTaskScheduler
{
    private readonly string _workDirectory;

    public SchtasksRestoreTaskScheduler(string protectedDirectory) => _workDirectory = protectedDirectory;

    public void Register(RestoreTaskDefinition definition)
    {
        var xmlPath = Path.Combine(_workDirectory, "tarefa.xml");
        File.WriteAllText(xmlPath, definition.ToXml(), Encoding.Unicode);
        try { WindowsProcess.Run("schtasks.exe", "/Create", "/TN", definition.Name, "/XML", xmlPath, "/F"); }
        finally { File.Delete(xmlPath); }
    }

    public void Remove(string taskName) => WindowsProcess.Run("schtasks.exe", "/Delete", "/TN", taskName, "/F");
}
