using ResetExplode;
using System.Text;
using static RestoreTestData;

/// <summary>Pastas protegidas em memória: nada toca ACL nem disco de verdade.</summary>
sealed class FakeProtectedFolders : IProtectedFolderSystem
{
    public sealed class Node
    {
        public bool Directory { get; init; }
        public bool Link { get; init; }
        public string? Owner { get; set; }
        public bool Protected { get; set; }
    }

    public Dictionary<string, Node> Nodes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Log { get; } = new();
    /// <summary>Simula outro usuário criando a pasta no instante da criação.</summary>
    public string? HijackOnCreate { get; set; }

    public FakeProtectedFolders Add(string path, bool directory = true, bool link = false, string? owner = RestoreFolderSecurity.AdministratorsSid)
    {
        Nodes[path] = new Node { Directory = directory, Link = link, Owner = owner };
        return this;
    }

    public bool Exists(string path) => Nodes.ContainsKey(path);
    public bool IsDirectory(string path) => Nodes.TryGetValue(path, out var node) && node.Directory;
    public bool IsReparsePoint(string path) => Nodes.TryGetValue(path, out var node) && node.Link;
    public string? OwnerSid(string path) => Nodes.TryGetValue(path, out var node) ? node.Owner : null;

    public IEnumerable<string> Children(string directory) =>
        Nodes.Keys.Where(key => string.Equals(Path.GetDirectoryName(key), directory, StringComparison.OrdinalIgnoreCase)).ToArray();

    public void CreateProtectedDirectory(string path, FolderAclDefinition definition)
    {
        Log.Add("create " + path);
        if (string.Equals(HijackOnCreate, path, StringComparison.OrdinalIgnoreCase))
        {
            Add(path, owner: "S-1-5-21-1-2-3-1002");
            return;
        }
        if (Nodes.ContainsKey(path)) throw new IOException("já existe");
        Nodes[path] = new Node { Directory = true, Owner = definition.OwnerSid, Protected = definition == RestoreFolderSecurity.Definition };
    }

    public void SetProtectedAcl(string path, FolderAclDefinition definition)
    {
        Log.Add("acl " + path);
        Nodes[path].Protected = true;
        Nodes[path].Owner = definition.OwnerSid;
    }

    public void Rename(string path, string newPath)
    {
        Log.Add("rename " + path);
        foreach (var key in Nodes.Keys.Where(key => key.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                                                    key.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            var node = Nodes[key];
            Nodes.Remove(key);
            Nodes[newPath + key[path.Length..]] = node;
        }
    }

    public void DeleteLink(string path)
    {
        if (!Nodes[path].Link) throw new InvalidOperationException("DeleteLink num item que não é link");
        Log.Add("unlink " + path);
        Nodes.Remove(path);
    }
}

/// <summary>Correções da auditoria (SEGURANCA.md, BUGS.md, AJUSTES.md) — uma conferência por achado.</summary>
static class FixSecurityChecks
{
    private const string Foreign = "S-1-5-21-1111-2222-3333-1002";
    private const string ProgramData = @"C:\ProgramData";
    private static readonly string App = Path.Combine(ProgramData, "BlackHole");
    private static readonly string Restore = Path.Combine(App, "Restauracao");
    private static readonly string Logs = Path.Combine(App, "Logs");

    public static void Run(Action<bool, string> check, string root)
    {
        ProtectedFolderChecks(check);
        StorageChecks(check, root);
    }

    private static ProtectedFolderResult Ensure(FakeProtectedFolders fs, string leaf) =>
        ProtectedFolders.Ensure(fs, ProgramData, new[] { "BlackHole", leaf }, () => "id");

    private static void ProtectedFolderChecks(Action<bool, string> check)
    {
        var fresh = new FakeProtectedFolders().Add(ProgramData, owner: RestoreFolderSecurity.SystemSid);
        var made = Ensure(fresh, "Restauracao");
        check(made.Path == Restore && made.Created && fresh.Log.SequenceEqual(new[] { "create " + App, "create " + Restore }) &&
              fresh.Nodes[App].Protected && fresh.Nodes[Restore].Protected,
            "C1: BlackHole and Restauracao are created already protected (ACL at creation, never a plain CreateDirectory)");

        var squatted = new FakeProtectedFolders().Add(ProgramData)
            .Add(App, owner: Foreign).Add(Restore, owner: Foreign).Add(Path.Combine(Restore, "chave-maquina.bin"), directory: false, owner: Foreign);
        var renamed = Ensure(squatted, "Restauracao");
        check(renamed.MovedAside.Single() == App + ".suspeita-id" && squatted.Nodes[App].Owner == RestoreFolderSecurity.AdministratorsSid &&
              !squatted.Exists(Path.Combine(Restore, "chave-maquina.bin")) && squatted.Exists(App + @".suspeita-id\Restauracao\chave-maquina.bin"),
            "C1: a BlackHole folder created first by another user is renamed aside and recreated; nothing inside is reused");

        var plantedKey = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Restore)
            .Add(Path.Combine(Restore, "chave-maquina.bin"), directory: false, owner: Foreign);
        var keyResult = Ensure(plantedKey, "Restauracao");
        check(keyResult.MovedAside.Single() == Restore + ".suspeita-id" && !plantedKey.Exists(Path.Combine(Restore, "chave-maquina.bin")) &&
              plantedKey.Nodes[Restore].Protected,
            "C1: a key file owned by someone else makes the whole restore folder move aside before any ACL is applied");

        var junctionLogs = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Logs, link: true, owner: Foreign);
        var logs = Ensure(junctionLogs, "Logs");
        check((logs.LinksRemoved.Contains(Logs) || logs.MovedAside.Contains(Logs + ".suspeita-id")) &&
              junctionLogs.IsDirectory(Logs) && !junctionLogs.IsReparsePoint(Logs) && junctionLogs.Nodes[Logs].Protected &&
              junctionLogs.Log.Contains("create " + Logs) && !junctionLogs.Log.Contains("acl " + Logs),
            "C2: a Logs junction is never given an ACL; only the link is removed and a real protected folder is created");

        var nestedLink = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Path.Combine(App, "x"))
            .Add(Path.Combine(App, @"x\sistema"), link: true, owner: Foreign);
        var nested = Ensure(nestedLink, "Logs");
        var unlink = nestedLink.Log.IndexOf("unlink " + Path.Combine(App, @"x\sistema"));
        check(nested.LinksRemoved.Single() == Path.Combine(App, @"x\sistema") && unlink >= 0 && unlink < nestedLink.Log.IndexOf("acl " + App),
            "C2: redirections under BlackHole are deleted (only the link) before the folder ACL is applied");

        var race = new FakeProtectedFolders { HijackOnCreate = Restore }.Add(ProgramData).Add(App);
        var raced = false;
        try { Ensure(race, "Restauracao"); }
        catch (IOException) { raced = true; }
        check(raced, "C1: a folder that appears with a foreign owner during creation is refused, never used");

        var components = new FakeProtectedFolders().Add(ProgramData).Add(App).Add(Path.Combine(App, "a"), link: true);
        check(ProtectedFolders.HasReparseComponent(components, App, Path.Combine(App, @"a\b\c.txt")) &&
              !ProtectedFolders.HasReparseComponent(components, App, Path.Combine(App, @"z\c.txt")) &&
              ProtectedFolders.HasReparseComponent(components, App, @"C:\Windows\c.txt"),
            "C2: every path component under the root is checked for redirections");
    }

    private static void StorageChecks(Action<bool, string> check, string root)
    {
        var storageRoot = Path.Combine(root, "fix-storage");
        Directory.CreateDirectory(storageRoot);
        var keyPath = Path.Combine(storageRoot, "chave-maquina.bin");
        File.WriteAllBytes(keyPath, new byte[] { 1, 2, 3 });
        var acl = new FakeAclApplier();
        acl.UntrustedOwners.Add(keyPath);
        var refused = false;
        try { RestoreStorage.Open(storageRoot, acl, _ => new FakeSecretStore()); }
        catch (UntrustedDataException) { refused = true; }
        check(refused && acl.Applied.Count == 0,
            "C1: the key-file owner is checked BEFORE any ACL is applied (Apply would launder the owner)");

        var sandbox = Path.Combine(root, "fix-deploy");
        var app = Path.Combine(sandbox, "app");
        var protectedRoot = Path.Combine(sandbox, "ProgramData", "BlackHole", "Restauracao");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "ResetExplode.exe"), "exe verdadeiro");
        File.WriteAllText(Path.Combine(app, "ResetExplode.dll"), "dll");
        var files = new LocalRestorerFileSystem();
        var deployed = RestorerDeployment.Deploy(files, app, "ResetExplode.exe", protectedRoot, T0);
        var copy = deployed.RestorerExecutable;
        var stamp = File.GetLastWriteTimeUtc(copy);
        File.WriteAllText(copy, "exe impostor!!", Encoding.ASCII);
        File.SetLastWriteTimeUtc(copy, stamp);
        var again = RestorerDeployment.Deploy(files, app, "ResetExplode.exe", protectedRoot, T0);
        check(new FileInfo(copy).Length == new FileInfo(Path.Combine(app, "ResetExplode.exe")).Length &&
              again.CopiedFiles == 1 && File.ReadAllText(copy) == "exe verdadeiro",
            "C1: a deployed restorer with the same size and date but other content is replaced (SHA-256, not size/date)");

        CompanionChecks(check, root);
    }

    private static string Sha(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void CompanionChecks(Action<bool, string> check, string root)
    {
        var files = new LocalRestorerFileSystem();
        var downloads = Path.Combine(root, "fix-companions", "Downloads");
        var protectedRoot = Path.Combine(root, "fix-companions", "ProgramData", "BlackHole", "Restauracao");
        Directory.CreateDirectory(downloads);
        File.WriteAllText(Path.Combine(downloads, "BlackHole.exe"), "exe");
        foreach (var companion in InstallPayload.Companions) File.WriteAllText(Path.Combine(downloads, companion), "original " + companion);
        var expected = InstallPayload.Companions.ToDictionary(name => name, name => Sha("original " + name), StringComparer.OrdinalIgnoreCase);

        // Uma DLL trocada em Downloads e uma BlackHole.dll plantada para virar "build com várias DLLs".
        var swapped = InstallPayload.Companions[0];
        File.WriteAllText(Path.Combine(downloads, swapped), "DLL DO MALWARE");
        File.WriteAllText(Path.Combine(downloads, "BlackHole.dll"), "plantada");
        File.WriteAllText(Path.Combine(downloads, "version.dll"), "plantada");
        var refused = false;
        try { RestorerDeployment.Deploy(files, downloads, "BlackHole.exe", protectedRoot, T0, expected); }
        catch (InvalidOperationException) { refused = true; }
        var restorer = Path.Combine(protectedRoot, RestoreStorage.RestorerFolderName);
        check(refused && !File.Exists(Path.Combine(restorer, swapped)),
            "M7: a companion DLL whose SHA-256 differs from the published one is never copied to the restorer");

        File.WriteAllText(Path.Combine(downloads, swapped), "original " + swapped);
        var deployed = RestorerDeployment.Deploy(files, downloads, "BlackHole.exe", protectedRoot, T0, expected);
        check(deployed.CopiedFiles == 1 + InstallPayload.Companions.Count &&
              !File.Exists(Path.Combine(restorer, "BlackHole.dll")) && !File.Exists(Path.Combine(restorer, "version.dll")),
            "M7: with published hashes the restorer copies only the exe and verified companions (a planted BlackHole.dll does not switch to folder copy)");
    }
}
