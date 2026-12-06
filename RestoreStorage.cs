using System.IO;

namespace ResetExplode;

public enum FolderRights { ReadAndExecute, FullControl }

/// <summary>Uma permissão concedida na pasta protegida (por SID, para não depender do idioma do Windows).</summary>
public sealed record FolderAccessRule(string Sid, string Name, FolderRights Rights, bool AppliesToChildren);

/// <summary>
/// ACL exata da pasta de restauração. <see cref="InheritanceDisabled"/> corta as permissões herdadas de
/// %ProgramData% (que deixa qualquer usuário criar arquivos); <see cref="RemoveExistingRules"/> apaga regras que
/// alguém tenha colocado antes; só as regras de <see cref="Allow"/> ficam.
/// </summary>
public sealed record FolderAclDefinition(string OwnerSid, bool InheritanceDisabled, bool RemoveExistingRules, IReadOnlyList<FolderAccessRule> Allow);

/// <summary>Aplica e confere a ACL. A implementação real (Windows) nunca é chamada pelos testes.</summary>
public interface IFolderAclApplier
{
    /// <summary>Aplica a definição na pasta e reseta os arquivos de dentro para herdarem só dela.</summary>
    void Apply(string directory, FolderAclDefinition definition);

    /// <summary>Verdadeiro quando o dono do arquivo é Administradores ou SYSTEM.</summary>
    bool HasTrustedOwner(string path);
}

public static class RestoreFolderSecurity
{
    public const string SystemSid = "S-1-5-18";
    public const string AdministratorsSid = "S-1-5-32-544";
    public const string UsersSid = "S-1-5-32-545";
    public const string EveryoneSid = "S-1-1-0";
    public const string AuthenticatedUsersSid = "S-1-5-11";
    public const string InteractiveSid = "S-1-5-4";
    public const string CreatorOwnerSid = "S-1-3-0";

    /// <summary>Somente Administradores e SYSTEM; usuários comuns não leem nem gravam.</summary>
    public static FolderAclDefinition Definition { get; } = new(
        AdministratorsSid,
        InheritanceDisabled: true,
        RemoveExistingRules: true,
        new[]
        {
            new FolderAccessRule(SystemSid, "SYSTEM", FolderRights.FullControl, AppliesToChildren: true),
            new FolderAccessRule(AdministratorsSid, "Administradores", FolderRights.FullControl, AppliesToChildren: true),
        });

    private static readonly string[] NonAdminSids = { UsersSid, EveryoneSid, AuthenticatedUsersSid, InteractiveSid, CreatorOwnerSid };

    /// <summary>Verdadeiro se a definição deixa alguém que não é administrador gravar.</summary>
    public static bool GrantsWriteToNonAdmins(FolderAclDefinition definition) =>
        !definition.InheritanceDisabled || !definition.RemoveExistingRules ||
        definition.Allow.Any(rule => rule.Rights != FolderRights.ReadAndExecute && NonAdminSids.Contains(rule.Sid)) ||
        definition.Allow.Any(rule => rule.Sid is not (SystemSid or AdministratorsSid) && rule.Rights != FolderRights.ReadAndExecute) ||
        definition.OwnerSid is not (SystemSid or AdministratorsSid);
}

/// <summary>
/// A pasta de restauração: ACL aplicada antes de qualquer leitura, e diário, leitura inicial e relógio da
/// assinatura sempre selados com a chave da máquina.
/// </summary>
public sealed class RestoreStorage
{
    public const string ReportsFolderName = "relatorios";
    public const string RestorerFolderName = "restaurador";

    private RestoreStorage(string root, SecureEnvelope envelope)
    {
        Root = root;
        Envelope = envelope;
    }

    public string Root { get; }
    public SecureEnvelope Envelope { get; }
    public string ReportsDirectory => Path.Combine(Root, ReportsFolderName);
    public string RestorerDirectory => Path.Combine(Root, RestorerFolderName);

    public ChangeJournal Journal() => new(Root, Envelope);
    public MachineBaselineStore Baseline() => new(Root, Envelope);

    /// <summary>
    /// Garante a pasta (<paramref name="ensureFolder"/>: no app, <see cref="ProtectedFolders"/> cria já protegida e
    /// renomeia para o lado uma pasta plantada), confere o dono da chave ANTES de qualquer ACL (aplicar a ACL trocaria o
    /// dono de um arquivo plantado por Administradores) e só então aplica a ACL e lê a chave.
    /// </summary>
    public static RestoreStorage Open(string root, IFolderAclApplier acl, Func<string, IMachineSecretStore> secretStore,
        Action<string>? ensureFolder = null)
    {
        ArgumentNullException.ThrowIfNull(acl);
        ArgumentNullException.ThrowIfNull(secretStore);
        var fullRoot = Path.GetFullPath(root);
        if (ensureFolder is not null) ensureFolder(fullRoot);
        else Directory.CreateDirectory(fullRoot);
        var key = Path.Combine(fullRoot, KeyFileName);
        if (File.Exists(key) && !acl.HasTrustedOwner(key))
            throw new UntrustedDataException("o arquivo da chave da máquina não pertence a Administradores/SYSTEM; nada foi usado");
        // Auditoria R11: com ensureFolder (o app: ProtectedFolders.Ensure já criou com ACL ou conferiu dono e links de
        // tudo), não há segunda passada aplicando ACL pelo caminho de cada filho, que daria corrida com um handle antigo.
        if (ensureFolder is null) acl.Apply(fullRoot, RestoreFolderSecurity.Definition);
        return new RestoreStorage(fullRoot, new SecureEnvelope(secretStore(fullRoot)));
    }

    /// <summary>Mesmo nome de <c>DpapiMachineSecretStore.FileName</c> (a chave selada da máquina).</summary>
    public const string KeyFileName = "chave-maquina.bin";

    /// <summary>Grava o relatório em texto (para pessoas; não é relido pelo restaurador).</summary>
    public string WriteReport(RestoreResult result)
    {
        var utc = result.RanAtUtc.UtcDateTime;
        var path = Path.Combine(ReportsDirectory, $"restauracao-{utc:yyyyMMdd-HHmmss}.txt");
        DurableFile.WriteAllText(path, result.ToReport());
        return path;
    }
}
