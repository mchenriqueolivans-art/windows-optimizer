using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ResetExplode;

/// <summary>
/// Recibo da assinatura emitido pelo servidor de licenças: conta, emissão, vencimento (UTC) e assinatura ECDSA P-256
/// (SHA-256, formato IEEE P1363 de 64 bytes, em Base64) sobre <see cref="CanonicalPayload"/>. É conferido offline
/// com a chave pública embutida no app: o recibo não é segredo, só não pode ser forjado nem alterado.
/// </summary>
/// <remarks>
/// <see cref="MachineId"/> (v2) liga o recibo a um PC: o servidor assina conta + máquina, e o app recusa recibo de outro
/// PC. Sem máquina (v1) o recibo só vale onde nenhuma máquina é exigida (testes antigos).
/// </remarks>
public sealed record SubscriptionReceipt(string AccountId, DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc, string Signature, string? MachineId = null)
{
    public const string PayloadPrefix = "BLACKHOLE-RECIBO-v1";
    public const string BoundPayloadPrefix = "BLACKHOLE-RECIBO-v2";

    public static string CanonicalPayload(string accountId, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc) =>
        PayloadPrefix + "\n" + accountId + "\n" +
        issuedAtUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\n" +
        expiresAtUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");

    /// <summary>Formato v2: conta e máquina assinadas juntas.</summary>
    public static string CanonicalPayload(string accountId, string machineId, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc) =>
        BoundPayloadPrefix + "\n" + accountId + "\n" + machineId + "\n" +
        issuedAtUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\n" +
        expiresAtUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");

    public byte[] PayloadBytes() => Encoding.UTF8.GetBytes(MachineId is null
        ? CanonicalPayload(AccountId, IssuedAtUtc, ExpiresAtUtc)
        : CanonicalPayload(AccountId, MachineId, IssuedAtUtc, ExpiresAtUtc));

    /// <summary>SHA-256 do conteúdo assinado: identifica o recibo sem depender dos bytes da assinatura (que têm duas formas válidas).</summary>
    public string PayloadHash() => Convert.ToHexString(SHA256.HashData(PayloadBytes()));
}

public enum SubscriptionVerdict
{
    /// <summary>A chave embutida ainda é a provisória: nada é decidido pela assinatura.</summary>
    Disabled,
    Missing,
    Invalid,
    Valid,
    /// <summary>Vencida há menos que a tolerância: nada acontece ainda.</summary>
    InGrace,
    Expired,
}

/// <summary>
/// Maior hora já vista para um recibo: atrasar o relógio do Windows não "desvence" a assinatura. Chaveado pelo
/// SHA-256 do conteúdo assinado (<see cref="SubscriptionReceipt.PayloadHash"/>), nunca pelos bytes da assinatura: a
/// segunda forma válida de uma assinatura ECDSA, (r, n−s), não zera a proteção.
/// </summary>
public sealed record SubscriptionClockState(string ReceiptHash, DateTimeOffset LastSeenUtc);

public sealed record SubscriptionDecision(
    SubscriptionVerdict Verdict,
    string Reason,
    SubscriptionReceipt? Receipt = null,
    SubscriptionClockState? ClockState = null)
{
    /// <summary>Só uma assinatura comprovadamente vencida além da tolerância restaura. Ausente ou inválido nunca.</summary>
    public bool ShouldRestore => Verdict == SubscriptionVerdict.Expired;
}

public static class SubscriptionKeys
{
    /// <summary>
    /// PROVISÓRIA — NÃO É UMA CHAVE. Enquanto este valor estiver aqui, a verificação da assinatura fica desligada e
    /// nunca restaura nada. Trocar pela chave pública (SubjectPublicKeyInfo P-256 em Base64) do servidor de licenças.
    /// </summary>
    public const string Placeholder = "PLACEHOLDER-SEM-CHAVE-REAL-A-VERIFICACAO-NUNCA-RESTAURA";

    /// <summary>
    /// Chave pública do site (src/hermes-licenca.js, HERMES_LICENSE_KEY), 3 Dez 2026. A privada fica só no servidor
    /// e numa cópia do dono fora do PC; o app nunca a vê.
    /// </summary>
    public const string ProductionPublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEx3h6UfCozRUVWyW0qohvAInDGdjbU2LZoK8VjV85EOjt26QLIavzApGVQ1ghSI4zR5+WoRpe9RkNQs7/5uohNA==";

    /// <summary>
    /// Chave pública SÓ das atualizações do app (auditoria 11/12, 6 Dez 2026), separada da dos recibos. A privada nunca
    /// vai para o servidor: fica fora dele, com o dono, e o publish.ps1 -Atualizacao assina o pacote no PC dele
    /// ("assinaturaPublicacao" no HermesApp.json). O site só repassa a assinatura; sozinho não consegue publicar versão.
    /// </summary>
    public const string UpdatePublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEW1hMjg4jFpJhg9jOnj80wubuxwqjyKPaR5ZC/N1FfB6eZa2tLMdr6KJH6SAqhpo6UlpxDnG7+TSsNz68HhgyQQ==";

    public static bool IsPlaceholder(string? publicKey) =>
        string.IsNullOrWhiteSpace(publicKey) || publicKey.StartsWith("PLACEHOLDER", StringComparison.Ordinal);
}

/// <remarks>
/// O servidor de licenças precisa emitir recibos v2 (com <c>MachineId</c> = MachineGuid do PC, assinado no payload
/// canônico de 4 campos) ANTES de a chave pública de produção entrar no app: com a máquina exigida, um recibo v1 é
/// sempre <see cref="SubscriptionVerdict.Invalid"/> (nunca restaura). O recibo também precisa ser da conta registrada
/// neste PC (<see cref="SubscriptionAccountBinding"/>, auditoria R14).
/// </remarks>
public static class SubscriptionCheck
{
    /// <summary>Tolerância depois do vencimento antes de restaurar (só para recibos longos, ver <see cref="GraceFor"/>).</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(3);

    /// <summary>
    /// Recibo curto: o site emite 24 h nos 7 dias depois da compra (janela de arrependimento). Recibo de até 1 dia
    /// não tem tolerância (auditoria, item 18): pedir reembolso com o site bloqueado não ganha mais 3 dias de uso.
    /// As duas datas estão no texto assinado, então o site não precisa de campo novo.
    /// </summary>
    public static readonly TimeSpan ShortReceiptMaxLength = TimeSpan.FromDays(1);

    public const string ShortReceiptExpired =
        "Assinatura vencida. Este recibo valia só 24 horas e não tem a tolerância de 3 dias sem internet.";

    public static TimeSpan GraceFor(SubscriptionReceipt receipt) =>
        receipt.ExpiresAtUtc - receipt.IssuedAtUtc <= ShortReceiptMaxLength ? TimeSpan.Zero : GracePeriod;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <param name="clock">Última hora vista para o recibo (guardada selada na pasta protegida).</param>
    /// <param name="machineId">Id deste PC; quando informado, o recibo precisa ser v2 e da mesma máquina.</param>
    /// <param name="expectedAccountId">Conta deste PC; quando informada, o recibo precisa ser dela.</param>
    public static SubscriptionDecision Evaluate(string? receiptJson, string publicKeyBase64, DateTimeOffset now, SubscriptionClockState? clock = null,
        string? machineId = null, string? expectedAccountId = null)
    {
        if (SubscriptionKeys.IsPlaceholder(publicKeyBase64))
            return new(SubscriptionVerdict.Disabled, "Verificação da assinatura desligada: o app ainda usa a chave pública provisória.");
        if (string.IsNullOrWhiteSpace(receiptJson))
            return new(SubscriptionVerdict.Missing, "Recibo da assinatura não encontrado; nada foi restaurado.");

        SubscriptionReceipt? receipt;
        try { receipt = JsonSerializer.Deserialize<SubscriptionReceipt>(receiptJson, JsonOptions); }
        catch (JsonException) { return new(SubscriptionVerdict.Invalid, "Recibo da assinatura ilegível; nada foi restaurado."); }
        if (receipt is null || string.IsNullOrWhiteSpace(receipt.AccountId) || receipt.AccountId.Length > 128 ||
            receipt.AccountId.Any(char.IsControl) || string.IsNullOrWhiteSpace(receipt.Signature) ||
            receipt.ExpiresAtUtc <= receipt.IssuedAtUtc)
            return new(SubscriptionVerdict.Invalid, "Recibo da assinatura incompleto; nada foi restaurado.", receipt);

        if (!VerifySignature(receipt, publicKeyBase64, out var failure))
            return new(SubscriptionVerdict.Invalid, failure + " Nada foi restaurado.", receipt);
        if (machineId is not null && !string.Equals(receipt.MachineId, machineId, StringComparison.OrdinalIgnoreCase))
            return new(SubscriptionVerdict.Invalid, "Recibo emitido para outro PC; nada foi restaurado.", receipt);
        if (expectedAccountId is not null && !string.Equals(receipt.AccountId, expectedAccountId, StringComparison.Ordinal))
            return new(SubscriptionVerdict.Invalid, "Recibo de outra conta; nada foi restaurado.", receipt);

        // O relógio vale o maior entre agora, a emissão do recibo e a última hora já vista para ele.
        var hash = receipt.PayloadHash();
        var effective = now;
        if (receipt.IssuedAtUtc > effective) effective = receipt.IssuedAtUtc;
        if (clock is not null && string.Equals(clock.ReceiptHash, hash, StringComparison.Ordinal) && clock.LastSeenUtc > effective) effective = clock.LastSeenUtc;
        var state = new SubscriptionClockState(hash, effective);

        if (effective <= receipt.ExpiresAtUtc)
            return new(SubscriptionVerdict.Valid, "Assinatura válida.", receipt, state);
        var grace = GraceFor(receipt);
        if (grace == TimeSpan.Zero)
            return new(SubscriptionVerdict.Expired, ShortReceiptExpired, receipt, state);
        if (effective <= receipt.ExpiresAtUtc + grace)
            return new(SubscriptionVerdict.InGrace, "Assinatura vencida, dentro da tolerância de 3 dias.", receipt, state);
        return new(SubscriptionVerdict.Expired, "Assinatura vencida há mais de 3 dias.", receipt, state);
    }

    private static bool VerifySignature(SubscriptionReceipt receipt, string publicKeyBase64, out string failure)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            var parameters = key.ExportParameters(includePrivateParameters: false);
            var curve = parameters.Curve.Oid;
            if (key.KeySize != 256 || !(curve?.Value == "1.2.840.10045.3.1.7" || curve?.FriendlyName is "nistP256" or "ECDSA_P256"))
            {
                failure = "A chave pública embutida não é P-256.";
                return false;
            }
            var signature = Convert.FromBase64String(receipt.Signature);
            if (signature.Length != 64 ||
                !key.VerifyData(receipt.PayloadBytes(), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            {
                failure = "Assinatura do recibo não confere.";
                return false;
            }
            failure = "";
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            failure = "Recibo ou chave pública em formato inválido.";
            return false;
        }
    }
}

/// <summary>
/// A conta deste PC para o recibo (auditoria R14), guardada SELADA na pasta protegida (conta-assinatura.bhse). Quem
/// grava é o login da conta (ainda sem servidor: <see cref="DisconnectedAccount"/>); a tarefa de logon só lê. Sem conta
/// registrada, o id esperado nunca confere: nenhum recibo restaura nada.
/// </summary>
public static class SubscriptionAccountBinding
{
    public const string FileName = "conta-assinatura.bhse";
    public const string Purpose = "conta-assinatura";
    public const string NoAccount = "conta-nao-registrada-neste-pc";

    public static byte[] Seal(SecureEnvelope envelope, string accountId)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrWhiteSpace(accountId) || accountId.Length > 128 || accountId.Any(char.IsControl))
            throw new ArgumentException("Id de conta inválido.", nameof(accountId));
        return envelope.Seal(Purpose, accountId);
    }

    /// <summary>A conta guardada, ou nulo quando o arquivo não é um selo válido desta máquina.</summary>
    public static string? Open(SecureEnvelope envelope, byte[]? sealedData)
    {
        if (sealedData is null || sealedData.Length == 0) return null;
        try { return envelope.Open(Purpose, sealedData) is { Length: > 0 and <= 128 } account && !account.Any(char.IsControl) ? account : null; }
        catch (Exception ex) when (ex is UntrustedDataException or System.Security.Cryptography.CryptographicException or ArgumentException or FormatException) { return null; }
    }

    /// <summary>O id a exigir do recibo: a conta guardada, ou um valor que nunca confere.</summary>
    public static string ExpectedAccount(string? boundAccount) => string.IsNullOrWhiteSpace(boundAccount) ? NoAccount : boundAccount;
}
