using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace ResetExplode;

// Só no aplicativo: ACL real, DPAPI real e Agendador de Tarefas real. Nunca executados pelos testes.

/// <summary>Aplica <see cref="FolderAclDefinition"/> com as APIs de segurança do Windows.</summary>
public sealed class WindowsFolderAclApplier : IFolderAclApplier
{
    public void Apply(string directory, FolderAclDefinition definition)
    {
        var info = new DirectoryInfo(directory);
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
        // Definir o descritor inteiro substitui qualquer regra colocada antes (RemoveExistingRules).
        info.SetAccessControl(security);

        // O que já estava dentro (por exemplo, criado por alguém antes do app) passa a herdar só desta pasta.
        foreach (var entry in info.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            if (entry is FileInfo file)
            {
                var fileSecurity = new FileSecurity();
                fileSecurity.SetOwner(new SecurityIdentifier(definition.OwnerSid));
                fileSecurity.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                file.SetAccessControl(fileSecurity);
            }
            else if (entry is DirectoryInfo child)
            {
                var childSecurity = new DirectorySecurity();
                childSecurity.SetOwner(new SecurityIdentifier(definition.OwnerSid));
                childSecurity.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                child.SetAccessControl(childSecurity);
            }
        }
    }

    public bool HasTrustedOwner(string path)
    {
        var owner = new FileInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner is not null && (owner.Value is RestoreFolderSecurity.AdministratorsSid or RestoreFolderSecurity.SystemSid);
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
    public const string FileName = "chave-maquina.bin";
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
