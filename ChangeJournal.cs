using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResetExplode;

/// <summary>
/// O que foi alterado. <see cref="RegistryValue"/>, <see cref="PolicyValue"/>, <see cref="IfeoPerfOptions"/> e
/// <see cref="StartupItem"/> são valores do Registro com regras de alvo próprias na lista permitida.
/// <see cref="NonRestorable"/> é só informativo: exceção declarada, sem volta (temporários apagados, logs de
/// eventos limpos depois de exportados, componentes instalados).
/// Novos nomes só podem ser acrescentados; o diário grava o nome, não o número.
/// </summary>
public enum ChangeKind
{
    RegistryValue,
    ServiceStartType,
    /// <summary>Configuração do powercfg: "hibernate" ou "esquema\subgrupo\configuração" com nome AC ou DC.</summary>
    PowerSetting,
    /// <summary>Servidores DNS IPv4 de um adaptador (alvo = nome do adaptador).</summary>
    Dns,
    StartupItem,
    FileQuarantine,
    NonRestorable,
    Other,
    /// <summary>Valor do BCD (bcdedit), por exemplo useplatformclock ou disabledynamictick.</summary>
    BootSetting,
    /// <summary>Configuração do arquivo de paginação (automático ou tamanho fixo por unidade).</summary>
    PagefileSetting,
    /// <summary>Estado de um recurso opcional do Windows (DISM), por exemplo NetFx3 ou DirectPlay.</summary>
    WindowsFeature,
    /// <summary>Tarefa agendada do Windows ativada ou desativada.</summary>
    ScheduledTaskState,
    /// <summary>Valor de política do Registro (…\SOFTWARE\Policies\…).</summary>
    PolicyValue,
    /// <summary>Plano de energia ativo (GUID).</summary>
    PowerScheme,
    /// <summary>Image File Execution Options\&lt;exe&gt;\PerfOptions (prioridade de CPU de um jogo).</summary>
    IfeoPerfOptions,
    NtfsTrim,
    DeviceOption,
}

public enum ChangeStatus
{
    /// <summary>Registrado antes da alteração; o valor aplicado ainda não foi confirmado.</summary>
    Pending,
    Applied,
    Restored,
    /// <summary>Mantido como está: mudou fora do aplicativo depois da alteração.</summary>
    Kept,
    Failed,
    /// <summary>O alvo ficou indisponível em várias restaurações seguidas (ex.: adaptador removido): não é mais tentado.</summary>
    Obsolete,
}

/// <summary>Formato do dado guardado em <see cref="ChangeValue.Data"/>.</summary>
public static class ChangeDataKinds
{
    public const string DWord = "DWord";
    public const string QWord = "QWord";
    public const string String = "String";
    public const string ExpandString = "ExpandString";
    public const string Binary = "Binary";
    public const string MultiString = "MultiString";
    public const string PowerScheme = "PowerScheme";
    public const string DnsIpv4 = "DnsIpv4";
    public const string ServiceStart = "ServiceStart";
    public const string Quarantine = "Quarantine";
    public const string Info = "Info";
}

/// <summary>Um valor do sistema. <see cref="Exists"/> falso significa "não existia" e restaura apagando.</summary>
public sealed record ChangeValue(bool Exists, string? Data = null, string? DataKind = null)
{
    public static ChangeValue Missing { get; } = new(false);

    public static ChangeValue Of(string data, string? dataKind = null) => new(true, data, dataKind);

    public bool SameAs(ChangeValue? other) =>
        other is not null && Exists == other.Exists &&
        (!Exists ||
         (string.Equals(Data ?? "", other.Data ?? "", StringComparison.Ordinal) &&
          string.Equals(DataKind ?? "", other.DataKind ?? "", StringComparison.OrdinalIgnoreCase)));

    public string Describe() => Exists ? "\"" + (Data ?? "") + "\"" : "(não existia)";
}

/// <summary>O alvo exato de uma alteração: tipo, local e, quando houver, o nome dentro do local.</summary>
public sealed record ChangeTarget(ChangeKind Kind, string Location, string? Name = null)
{
    private const string CurrentUserHive = "HKEY_CURRENT_USER";

    [JsonIgnore]
    public string Key => (Kind + "|" + Location + "|" + Name).ToUpperInvariant();

    public string Describe() => string.IsNullOrEmpty(Name) ? Location : Location + " → " + Name;

    /// <summary>Troca HKEY_CURRENT_USER pelo hive exato do usuário, para o alvo valer em qualquer sessão elevada.</summary>
    public ChangeTarget ForUser(string? userSid)
    {
        if (string.IsNullOrWhiteSpace(userSid) || Kind is not (ChangeKind.RegistryValue or ChangeKind.StartupItem or ChangeKind.PolicyValue)) return this;
        if (Location.Equals(CurrentUserHive, StringComparison.OrdinalIgnoreCase))
            return this with { Location = @"HKEY_USERS\" + userSid };
        return Location.StartsWith(CurrentUserHive + @"\", StringComparison.OrdinalIgnoreCase)
            ? this with { Location = @"HKEY_USERS\" + userSid + Location[CurrentUserHive.Length..] }
            : this;
    }
}

/// <summary>Um registro do diário: uma alteração feita pelo aplicativo num alvo.</summary>
public sealed record ChangeEntry(
    string ActionId,
    string Title,
    ChangeTarget Target,
    ChangeValue Before,
    ChangeValue? Applied,
    DateTimeOffset TimestampUtc,
    ChangeStatus Status,
    long Sequence = 0,
    string? Note = null,
    int? UnavailableRuns = null);

/// <summary>Alteração prestes a acontecer. <see cref="KnownBefore"/> informa o original quando ele já é conhecido.</summary>
public sealed record PlannedChange(string ActionId, string Title, ChangeTarget Target, ChangeValue? KnownBefore = null);

public sealed record ChangeJournalSnapshot(IReadOnlyList<ChangeEntry> Entries, bool RecoveredFromBackup, string? RecoveryNote)
{
    [JsonIgnore]
    public IReadOnlyList<ChangeEntry> NewestFirst => Entries.OrderByDescending(entry => entry.Sequence).ToArray();
}

public sealed class ChangeJournalException : IOException
{
    public ChangeJournalException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Registro único de tudo que o aplicativo alterou no Windows. Um registro por alvo: reaplicar atualiza o
/// valor aplicado e mantém o primeiro "antes"; voltar ao valor original remove o registro. Cada gravação é
/// atômica e durável e deixa uma segunda cópia, usada quando o arquivo principal não pode ser lido.
/// </summary>
public sealed class ChangeJournal
{
    public const int SchemaVersion = 1;
    public const string MainFileName = "diario.json";
    public const string BackupFileName = "diario.copia.json";
    public const string ArchiveFolderName = "arquivo";
    private const string LockFileName = "diario.lock";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public const string SealedMainFileName = "diario.bhse";
    public const string SealedBackupFileName = "diario.copia.bhse";
    public const string SuspectFolderName = "suspeitos";
    /// <summary>Finalidade gravada no selo: um arquivo selado para outra coisa não é aceito como diário.</summary>
    public const string SealPurpose = "diario-de-alteracoes";

    public sealed record Document(int SchemaVersion, long Sequence, string Checksum, ChangeEntry[] Entries);

    private readonly SecureEnvelope? _envelope;

    /// <param name="envelope">
    /// Proteção do aplicativo (AES-256-GCM + HMAC-SHA256 com chave da máquina). Com ela, arquivos sem selo ou com
    /// selo inválido são não confiáveis e nunca são usados. Sem ela (testes de comportamento), JSON com soma SHA-256.
    /// </param>
    public ChangeJournal(string directory, SecureEnvelope? envelope = null)
    {
        Directory = Path.GetFullPath(directory);
        _envelope = envelope;
    }

    public string Directory { get; }
    public bool IsProtected => _envelope is not null;
    public string MainPath => Path.Combine(Directory, IsProtected ? SealedMainFileName : MainFileName);
    public string BackupPath => Path.Combine(Directory, IsProtected ? SealedBackupFileName : BackupFileName);
    public string ArchiveDirectory => Path.Combine(Directory, ArchiveFolderName);
    /// <summary>Cópias dos arquivos recusados (adulterados ou de outra chave), guardadas para inspeção.</summary>
    public string SuspectDirectory => Path.Combine(Directory, SuspectFolderName);

    /// <summary>
    /// Leitura consistente (BUGS 18): pega a mesma trava das gravações, então o principal e a cópia nunca são lidos
    /// no meio de uma gravação, e a leitura nunca faz uma gravação de outro processo falhar.
    /// </summary>
    public ChangeJournalSnapshot Load()
    {
        if (!File.Exists(MainPath) && !File.Exists(BackupPath)) return new ChangeJournalSnapshot(Array.Empty<ChangeEntry>(), false, null);
        using var guard = AcquireLock();
        var (document, recovered, note) = Read();
        return new ChangeJournalSnapshot(document?.Entries ?? Array.Empty<ChangeEntry>(), recovered, note);
    }

    public void Append(ChangeEntry entry) => Append(new[] { entry });

    /// <summary>
    /// Acrescenta ou atualiza registros. Para um alvo já registrado, o primeiro "antes" é mantido e um
    /// "aplicado" nulo conserva o último confirmado. Aplicado igual ao original remove o registro.
    /// </summary>
    public void Append(IEnumerable<ChangeEntry> entries)
    {
        var incoming = entries.ToArray();
        if (incoming.Length == 0) return;
        Mutate((current, nextSequence) =>
        {
            var byTarget = new Dictionary<string, ChangeEntry>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var existing in current)
            {
                if (byTarget.TryAdd(existing.Target.Key, existing)) order.Add(existing.Target.Key);
            }
            foreach (var entry in incoming)
            {
                var key = entry.Target.Key;
                var merged = byTarget.TryGetValue(key, out var previous)
                    ? entry with
                    {
                        Target = previous.Target,
                        Before = previous.Before,
                        Applied = entry.Applied ?? previous.Applied,
                        Sequence = nextSequence(),
                    }
                    : entry with { Sequence = nextSequence() };
                if (previous is null) order.Add(key);
                byTarget[key] = merged;
                if (IsNoNetChange(merged))
                {
                    byTarget.Remove(key);
                    order.Remove(key);
                }
            }
            return order.Select(key => byTarget[key]);
        });
    }

    /// <summary>Lê, transforma e regrava o conjunto de registros numa única operação protegida.</summary>
    public void Update(Func<IReadOnlyList<ChangeEntry>, IEnumerable<ChangeEntry>> mutate) =>
        Mutate((current, _) => mutate(current));

    /// <summary>Move o diário ativo para a pasta de arquivo. Nada é apagado sem antes estar copiado.</summary>
    public string? Archive(DateTimeOffset now)
    {
        if (!File.Exists(MainPath) && !File.Exists(BackupPath)) return null;
        using var guard = AcquireLock();
        var (document, _, _) = Read();
        if (document is null) return null;

        System.IO.Directory.CreateDirectory(ArchiveDirectory);
        var name = "diario-" + now.UtcDateTime.ToString("yyyyMMdd-HHmmss");
        var extension = IsProtected ? ".bhse" : ".json";
        var destination = Path.Combine(ArchiveDirectory, name + extension);
        for (var suffix = 2; File.Exists(destination); suffix++)
            destination = Path.Combine(ArchiveDirectory, name + "-" + suffix + extension);
        // O arquivado tem finalidade própria no selo: nunca pode ser recolocado como diário ativo.
        var json = JsonSerializer.Serialize(document, JsonOptions);
        DurableFile.WriteAllBytes(destination, _envelope is null ? Encoding.UTF8.GetBytes(json) : _envelope.Seal(ArchivePurpose, json));
        if (File.Exists(BackupPath)) File.Delete(BackupPath);
        if (File.Exists(MainPath)) File.Delete(MainPath);
        return destination;
    }

    private static bool IsNoNetChange(ChangeEntry entry) =>
        entry.Target.Kind != ChangeKind.NonRestorable &&
        entry.Status == ChangeStatus.Applied &&
        entry.Applied is not null && entry.Applied.SameAs(entry.Before);

    private void Mutate(Func<IReadOnlyList<ChangeEntry>, Func<long>, IEnumerable<ChangeEntry>> mutate)
    {
        using var guard = AcquireLock();
        var (document, _, _) = Read();
        var sequence = document?.Sequence ?? 0;
        var entries = mutate(document?.Entries ?? Array.Empty<ChangeEntry>(), () => ++sequence).ToArray();
        var json = JsonSerializer.Serialize(
            new Document(SchemaVersion, sequence, Checksum(entries, sequence), entries), JsonOptions);
        // Cada arquivo é selado à parte: nonce novo em cada gravação, nunca reaproveitado.
        DurableFile.WriteAllBytes(MainPath, Encode(json));
        DurableFile.WriteAllBytes(BackupPath, Encode(json));
    }

    public const string ArchivePurpose = "diario-arquivado";

    private byte[] Encode(string json) => _envelope is null ? Encoding.UTF8.GetBytes(json) : _envelope.Seal(SealPurpose, json);

    private (Document? Document, bool Recovered, string? Note) Read()
    {
        var mainExists = File.Exists(MainPath);
        var backupExists = File.Exists(BackupPath);
        if (!mainExists && !backupExists) return (null, false, null);

        string? mainFailure = "o arquivo principal não existe";
        if (mainExists && TryRead(MainPath, out var main, out mainFailure)) return (main, false, null);

        string? backupFailure = "a cópia não existe";
        if (backupExists && TryRead(BackupPath, out var backup, out backupFailure))
            return (backup, true, "Diário recuperado da cópia: " + mainFailure + ".");

        throw new ChangeJournalException(
            $"O diário de alterações não pôde ser lido ({mainFailure}; {backupFailure}). Os arquivos foram preservados.");
    }

    private bool TryRead(string path, out Document? document, out string? failure)
    {
        document = null;
        try
        {
            byte[] bytes;
            // Compartilha exclusão: a leitura nunca impede a troca atômica do arquivo por outra gravação.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
            }
            string text;
            if (_envelope is not null)
            {
                try { text = _envelope.Open(SealPurpose, bytes); }
                catch (UntrustedDataException ex)
                {
                    KeepForInspection(path, bytes);
                    failure = "não confiável: " + ex.Message;
                    return false;
                }
            }
            else if (SecureEnvelope.LooksSealed(bytes))
            {
                failure = "arquivo protegido; esta leitura não tem a chave";
                return false;
            }
            else text = Encoding.UTF8.GetString(bytes);

            var parsed = JsonSerializer.Deserialize<Document>(text, JsonOptions);
            if (parsed is null || parsed.Entries is null || parsed.SchemaVersion != SchemaVersion)
            {
                failure = "formato não reconhecido";
                return false;
            }
            if (parsed.Entries.Any(entry => entry?.Target is null || entry.Before is null) ||
                !string.Equals(parsed.Checksum, Checksum(parsed.Entries, parsed.Sequence), StringComparison.Ordinal))
            {
                failure = "conteúdo não confere com a soma de verificação";
                return false;
            }
            document = parsed;
            failure = null;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            failure = "arquivo ilegível: " + ex.Message;
            return false;
        }
    }

    /// <summary>Guarda uma cópia do arquivo recusado antes que uma gravação o substitua.</summary>
    private void KeepForInspection(string path, byte[] bytes)
    {
        try
        {
            var name = Path.GetFileName(path) + "-" + Convert.ToHexString(SHA256.HashData(bytes))[..16] + ".rejeitado";
            var destination = Path.Combine(SuspectDirectory, name);
            if (!File.Exists(destination)) DurableFile.WriteAllBytes(destination, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem espaço para a cópia: o arquivo original continua onde está até a próxima gravação.
        }
    }

    private static string Checksum(ChangeEntry[] entries, long sequence)
    {
        var payload = JsonSerializer.Serialize(entries, JsonOptions) + "|" + sequence;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    /// <summary>Um processo por vez altera o diário (o app aberto e o restaurador podem coincidir).</summary>
    private FileStream AcquireLock()
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = Path.Combine(Directory, LockFileName);
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 100) { Thread.Sleep(50); }
        }
    }
}
