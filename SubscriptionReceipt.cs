using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ResetExplode;

/// <summary>
/// Recibo da assinatura emitido pelo servidor de licenças: conta, emissão, vencimento (UTC) e assinatura ECDSA P-256
/// (SHA-256, formato IEEE P1363 de 64 bytes, em Base64) sobre <see cref="CanonicalPayload"/>. É conferido offline
/// com a chave pública embutida no app: o recibo não é segredo, só não pode ser forjado nem alterado.
/// </summary>
public sealed record SubscriptionReceipt(string AccountId, DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc, string Signature)
{
    public const string PayloadPrefix = "BLACKHOLE-RECIBO-v1";

    public static string CanonicalPayload(string accountId, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc) =>
        PayloadPrefix + "\n" + accountId + "\n" +
        issuedAtUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\n" +
        expiresAtUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");

    public byte[] PayloadBytes() => Encoding.UTF8.GetBytes(CanonicalPayload(AccountId, IssuedAtUtc, ExpiresAtUtc));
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

/// <summary>Maior hora já vista para um recibo: atrasar o relógio do Windows não "desvence" a assinatura.</summary>
public sealed record SubscriptionClockState(string ReceiptSignature, DateTimeOffset LastSeenUtc);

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

    public const string ProductionPublicKey = Placeholder;

    public static bool IsPlaceholder(string? publicKey) =>
        string.IsNullOrWhiteSpace(publicKey) || publicKey.StartsWith("PLACEHOLDER", StringComparison.Ordinal);
}

public static class SubscriptionCheck
{
    /// <summary>Tolerância depois do vencimento antes de restaurar.</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(3);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <param name="clock">Última hora vista para o recibo (guardada selada na pasta protegida).</param>
    public static SubscriptionDecision Evaluate(string? receiptJson, string publicKeyBase64, DateTimeOffset now, SubscriptionClockState? clock = null)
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

        // O relógio vale o maior entre agora, a emissão do recibo e a última hora já vista para ele.
        var effective = now;
        if (receipt.IssuedAtUtc > effective) effective = receipt.IssuedAtUtc;
        if (clock is not null && clock.ReceiptSignature == receipt.Signature && clock.LastSeenUtc > effective) effective = clock.LastSeenUtc;
        var state = new SubscriptionClockState(receipt.Signature, effective);

        if (effective <= receipt.ExpiresAtUtc)
            return new(SubscriptionVerdict.Valid, "Assinatura válida.", receipt, state);
        if (effective <= receipt.ExpiresAtUtc + GracePeriod)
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
