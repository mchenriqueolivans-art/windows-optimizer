using ResetExplode;
using System.Security.Cryptography;
using System.Text;
using static RestoreTestData;

/// <summary>Segredo da máquina em memória: nunca toca o DPAPI real.</summary>
sealed class FakeSecretStore : IMachineSecretStore
{
    private readonly byte[] _secret;
    public int Reads { get; private set; }
    public bool Broken { get; set; }

    public FakeSecretStore(byte[]? secret = null) => _secret = secret ?? RandomNumberGenerator.GetBytes(32);

    public byte[] GetOrCreateSecret()
    {
        Reads++;
        if (Broken) throw new CryptographicException("DPAPI simulado: chave ilegível");
        return _secret.ToArray();
    }
}

/// <summary>Registra as ACLs pedidas; nada é aplicado de verdade.</summary>
sealed class FakeAclApplier : IFolderAclApplier
{
    public List<(string Directory, FolderAclDefinition Definition)> Applied { get; } = new();
    public HashSet<string> UntrustedOwners { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Apply(string directory, FolderAclDefinition definition) => Applied.Add((directory, definition));

    public bool HasTrustedOwner(string path) => !UntrustedOwners.Contains(path);
}

static class SecurityTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        Envelope(check);
        Journal(check, root);
        Baseline(check, root);
        Acl(check, root);
    }

    private static void Envelope(Action<bool, string> check)
    {
        var secret = new FakeSecretStore();
        var envelope = new SecureEnvelope(secret);
        const string text = "{\"segredo\":\"HKEY_LOCAL_MACHINE\\\\SOFTWARE\"}";
        var first = envelope.Seal("teste", text);
        var second = envelope.Seal("teste", text);
        check(envelope.Open("teste", first) == text && first[4] == SecureEnvelope.FormatVersion &&
              Encoding.ASCII.GetString(first, 0, 4) == "BHSE" &&
              !Encoding.UTF8.GetString(first).Contains("segredo", StringComparison.Ordinal) &&
              !SecureEnvelope.NonceOf(first).SequenceEqual(SecureEnvelope.NonceOf(second)) && !first.SequenceEqual(second),
            "Sealed payloads round-trip, carry a version header, are not readable in clear and never reuse a nonce");

        var flippedEverywhere = true;
        foreach (var position in new[] { 0, 4, 5, 17, 21, 40, first.Length - 33, first.Length - 1 })
        {
            var tampered = first.ToArray();
            tampered[position] ^= 0x01;
            try { envelope.Open("teste", tampered); flippedEverywhere = false; }
            catch (UntrustedDataException) { }
        }
        check(flippedEverywhere, "Flipping any single byte (header, nonce, tag, content or MAC) makes the file untrusted");

        bool Rejects(Func<string> open)
        {
            try { open(); return false; }
            catch (UntrustedDataException) { return true; }
        }
        check(Rejects(() => new SecureEnvelope(new FakeSecretStore()).Open("teste", first)) &&
              Rejects(() => envelope.Open("outra-finalidade", first)) &&
              Rejects(() => envelope.Open("teste", Encoding.UTF8.GetBytes(text))) &&
              Rejects(() => new SecureEnvelope(new FakeSecretStore { Broken = true }).Open("teste", first)),
            "A wrong key, another file's purpose, an unsealed file and an unreadable machine key are all untrusted");

        var nextVersion = first.ToArray();
        nextVersion[4] = 2;
        check(Rejects(() => envelope.Open("teste", nextVersion)), "An unknown format version is untrusted until a migration exists");
    }

    private static void Journal(Action<bool, string> check, string root)
    {
        var target = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_USERS\" + UserSid + @"\Software\Microsoft\GameBar", "AutoGameModeEnabled");
        var secret = new FakeSecretStore();
        ChangeJournal Sealed(string name, FakeSecretStore? key = null) => new(Path.Combine(root, name), new SecureEnvelope(key ?? secret));

        var journal = Sealed("secure-journal");
        var nonces = new List<string>();
        for (var minute = 0; minute < 5; minute++)
        {
            journal.Append(Applied("gamemode", target, Dword(0), Dword(minute + 1), minute));
            nonces.Add(Convert.ToHexString(SecureEnvelope.NonceOf(File.ReadAllBytes(journal.MainPath))));
            nonces.Add(Convert.ToHexString(SecureEnvelope.NonceOf(File.ReadAllBytes(journal.BackupPath))));
        }
        check(nonces.Distinct().Count() == nonces.Count && journal.MainPath.EndsWith(".bhse", StringComparison.Ordinal) &&
              !File.ReadAllText(journal.MainPath).Contains("GameBar", StringComparison.Ordinal) &&
              Sealed("secure-journal").Load().Entries.Single().Applied!.SameAs(Dword(5)),
            "The protected journal is encrypted on disk, readable with the machine key, and every write uses a fresh nonce");

        // Um byte trocado no principal: a cópia válida é usada; o adulterado é guardado para inspeção.
        var bytes = File.ReadAllBytes(journal.MainPath);
        bytes[bytes.Length / 2] ^= 0x80;
        File.WriteAllBytes(journal.MainPath, bytes);
        var state = new FakeSystemState();
        state[target] = Dword(5);
        var recovered = new RestoreEngine(Sealed("secure-journal"), state, () => T0, TestPolicy.Any).Run("teste");
        check(recovered.Succeeded && recovered.JournalRecoveredFromBackup && state[target].SameAs(Dword(0)) &&
              recovered.ToReport().Contains("não confiável", StringComparison.Ordinal) &&
              Directory.GetFiles(journal.SuspectDirectory).Any(file => File.ReadAllBytes(file).SequenceEqual(bytes)),
            "A tampered main journal is never replayed; the valid backup is used and the tampered file is kept for inspection");

        // Os dois adulterados (ou chave errada): nada é gravado e os arquivos ficam como estão.
        var both = Sealed("secure-both");
        both.Append(Applied("gamemode", target, Dword(0), Dword(1)));
        foreach (var path in new[] { both.MainPath, both.BackupPath })
        {
            var raw = File.ReadAllBytes(path);
            raw[^1] ^= 0x01;
            File.WriteAllBytes(path, raw);
        }
        var mainBefore = File.ReadAllBytes(both.MainPath);
        var untouched = new FakeSystemState();
        untouched[target] = Dword(1);
        var refused = new RestoreEngine(Sealed("secure-both"), untouched, () => T0, TestPolicy.Any).Run("teste");
        check(!refused.Succeeded && refused.JournalFailure is not null && untouched.Writes.Count == 0 &&
              File.ReadAllBytes(both.MainPath).SequenceEqual(mainBefore),
            "With no authentic copy left the restorer changes nothing and keeps both files");

        var other = Sealed("secure-wrong-key");
        other.Append(Applied("gamemode", target, Dword(0), Dword(1)));
        var wrongKeyState = new FakeSystemState();
        wrongKeyState[target] = Dword(1);
        var wrongKey = new RestoreEngine(Sealed("secure-wrong-key", new FakeSecretStore()), wrongKeyState, () => T0, TestPolicy.Any).Run("teste");
        check(!wrongKey.Succeeded && wrongKeyState.Writes.Count == 0 && wrongKey.JournalFailure!.Contains("não confiável", StringComparison.Ordinal),
            "A journal sealed with another machine's key is rejected");

        // Diário em texto plano colocado no lugar (sem a chave): recusado.
        var planted = Sealed("secure-planted");
        var plain = new ChangeJournal(Path.Combine(root, "secure-planted-source"));
        plain.Append(Applied("x", target, Dword(7), Dword(1)));
        Directory.CreateDirectory(planted.Directory);
        File.Copy(plain.MainPath, planted.MainPath);
        File.Copy(plain.BackupPath, planted.BackupPath);
        var plantedState = new FakeSystemState();
        plantedState[target] = Dword(1);
        var plantedRun = new RestoreEngine(planted, plantedState, () => T0, TestPolicy.Any).Run("teste");
        check(!plantedRun.Succeeded && plantedState.Writes.Count == 0, "A plain journal planted in the protected folder is never replayed");

        // Arquivado tem finalidade própria: não volta a ser diário ativo.
        var archiving = Sealed("secure-archive");
        archiving.Append(Applied("gamemode", target, Dword(0), Dword(1)));
        var archiveState = new FakeSystemState();
        archiveState[target] = Dword(1);
        var archived = new RestoreEngine(archiving, archiveState, () => T0, TestPolicy.Any).Run("teste");
        File.Copy(archived.ArchivePath!, archiving.MainPath);
        archiveState[target] = Dword(1);
        var replay = new RestoreEngine(Sealed("secure-archive"), archiveState, () => T0, TestPolicy.Any).Run("teste");
        check(archived.Succeeded && SecureEnvelope.LooksSealed(File.ReadAllBytes(archived.ArchivePath!)) &&
              !replay.Succeeded && archiveState[target].SameAs(Dword(1)),
            "Archived journals are sealed too and can never be put back as the active journal");

        // Chave ilegível: o app não altera nada (o diário não pode ser gravado).
        var brokenKey = new FakeSecretStore { Broken = true };
        var recorder = new ChangeRecorder(Sealed("secure-broken-key", brokenKey), new FakeSystemState(), () => T0, UserSid);
        var changed = false;
        try { recorder.Run(new[] { new PlannedChange("gamemode", "Modo de Jogo", target) }, () => changed = true); }
        catch (InvalidOperationException) { }
        check(!changed, "An unreadable machine key stops every change before it happens");

        // Lista permitida também vale para um diário autêntico.
        var signed = Sealed("secure-allow");
        var evil = new ChangeTarget(ChangeKind.ServiceStartType, "WinDefend");
        signed.Append(Applied("x", evil, ChangeValue.Of("disabled", ChangeDataKinds.ServiceStart), ChangeValue.Of("auto", ChangeDataKinds.ServiceStart)));
        var services = new FakeSystemState();
        services[evil] = ChangeValue.Of("auto", ChangeDataKinds.ServiceStart);
        var allowRun = new RestoreEngine(Sealed("secure-allow"), services, () => T0, RestoreAllowList.ForApp(Path.Combine(root, "q"))).Run("teste");
        check(allowRun.Rejected.Count == 1 && services.Writes.Count == 0 && services[evil].Data == "auto",
            "A validly sealed journal entry for a target outside the allow-list is rejected");
    }

    private static void Baseline(Action<bool, string> check, string root)
    {
        var secret = new FakeSecretStore();
        var directory = Path.Combine(root, "secure-baseline");
        var store = new MachineBaselineStore(directory, new SecureEnvelope(secret));
        var targets = CatalogTargets.Fixed().Take(5).ToArray();
        store.CaptureIfMissing(targets, new FakeSystemState(), () => new Dictionary<string, string> { ["Processador"] = "CPU" }, T0, UserSid);
        var raw = File.ReadAllBytes(store.MainPath);
        raw[10] ^= 0x01;
        File.WriteAllBytes(store.MainPath, raw);
        var fromBackup = new MachineBaselineStore(directory, new SecureEnvelope(secret)).Load();
        var backup = File.ReadAllBytes(store.BackupPath);
        backup[^2] ^= 0x01;
        File.WriteAllBytes(store.BackupPath, backup);
        var failed = false;
        try { new MachineBaselineStore(directory, new SecureEnvelope(secret)).Load(); }
        catch (InvalidDataException) { failed = true; }
        check(fromBackup is { Entries.Count: 5 } && failed && !Encoding.UTF8.GetString(raw).Contains("Processador", StringComparison.Ordinal),
            "The baseline is sealed too: a tampered main falls back to the backup, and two tampered copies are refused");
    }

    private static void Acl(Action<bool, string> check, string root)
    {
        var definition = RestoreFolderSecurity.Definition;
        var nonAdmins = new[] { RestoreFolderSecurity.UsersSid, RestoreFolderSecurity.EveryoneSid, RestoreFolderSecurity.AuthenticatedUsersSid };
        check(definition.InheritanceDisabled && definition.RemoveExistingRules && definition.OwnerSid == RestoreFolderSecurity.AdministratorsSid &&
              definition.Allow.All(rule => rule.Sid is RestoreFolderSecurity.SystemSid or RestoreFolderSecurity.AdministratorsSid) &&
              definition.Allow.Count(rule => rule.Rights == FolderRights.FullControl && rule.AppliesToChildren) == 2 &&
              !definition.Allow.Any(rule => nonAdmins.Contains(rule.Sid)) &&
              !RestoreFolderSecurity.GrantsWriteToNonAdmins(definition),
            "The restore folder ACL gives Users, Everyone and Authenticated Users nothing; only Administrators and SYSTEM, inheritance off");
        check(RestoreFolderSecurity.GrantsWriteToNonAdmins(definition with
              {
                  Allow = definition.Allow.Append(new FolderAccessRule(RestoreFolderSecurity.UsersSid, "Usuários", FolderRights.FullControl, true)).ToArray(),
              }) && RestoreFolderSecurity.GrantsWriteToNonAdmins(definition with { InheritanceDisabled = false }),
            "The ACL check flags any write for ordinary users or inherited permissions");

        var acl = new FakeAclApplier();
        var secret = new FakeSecretStore();
        var readsWhenApplied = -1;
        var storage = RestoreStorage.Open(Path.Combine(root, "secure-storage"), acl, _ =>
        {
            readsWhenApplied = acl.Applied.Count;
            return secret;
        });
        storage.Journal().Append(Applied("gamemode", Reg("Valor"), Dword(0), Dword(1)));
        check(acl.Applied.Single().Definition == definition && acl.Applied.Single().Directory == storage.Root &&
              readsWhenApplied == 1 && secret.Reads == 1 && storage.Journal().IsProtected && storage.Baseline().IsProtected,
            "The storage applies the ACL before touching the key, and journal and baseline are always sealed");
    }
}
