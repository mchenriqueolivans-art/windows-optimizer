using ResetExplode;
using System.Security.Cryptography;
using System.Text.Json;
using static RestoreTestData;

/// <summary>Recibo da assinatura com um par de chaves descartável gerado no teste.</summary>
static class SubscriptionTests
{
    public static void Run(Action<bool, string> check)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var otherPublicKey = Convert.ToBase64String(otherKey.ExportSubjectPublicKeyInfo());
        var issued = T0.AddDays(-30);
        var expires = T0;

        string Receipt(ECDsa signer, string account = "conta-123", DateTimeOffset? issuedAt = null, DateTimeOffset? expiresAt = null)
        {
            var i = issuedAt ?? issued;
            var e = expiresAt ?? expires;
            var payload = System.Text.Encoding.UTF8.GetBytes(SubscriptionReceipt.CanonicalPayload(account, i, e));
            var signature = Convert.ToBase64String(signer.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            return JsonSerializer.Serialize(new SubscriptionReceipt(account, i, e, signature));
        }

        var valid = Receipt(key);
        var decision = SubscriptionCheck.Evaluate(valid, publicKey, T0.AddDays(-1));
        check(decision is { Verdict: SubscriptionVerdict.Valid, ShouldRestore: false } && decision.Receipt!.AccountId == "conta-123" &&
              decision.ClockState!.LastSeenUtc == T0.AddDays(-1),
            "A valid signed receipt does nothing");
        check(SubscriptionCheck.Evaluate(valid, publicKey, T0.AddDays(2)) is { Verdict: SubscriptionVerdict.InGrace, ShouldRestore: false } &&
              SubscriptionCheck.GracePeriod == TimeSpan.FromDays(3) &&
              SubscriptionCheck.Evaluate(valid, publicKey, T0.AddDays(3)) is { Verdict: SubscriptionVerdict.InGrace },
            "An expired subscription inside the 3-day grace does nothing yet");
        var expired = SubscriptionCheck.Evaluate(valid, publicKey, T0.AddDays(3).AddMinutes(1));
        check(expired is { Verdict: SubscriptionVerdict.Expired, ShouldRestore: true },
            "Expired beyond the grace period restores");

        var tampered = JsonSerializer.Deserialize<SubscriptionReceipt>(valid)! with { ExpiresAtUtc = T0.AddYears(5) };
        var tamperedJson = JsonSerializer.Serialize(tampered);
        check(SubscriptionCheck.Evaluate(tamperedJson, publicKey, T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Invalid, ShouldRestore: false } &&
              SubscriptionCheck.Evaluate(Receipt(key, "conta-999"), publicKey, T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Expired },
            "An edited expiry date breaks the signature and never restores");
        check(SubscriptionCheck.Evaluate(Receipt(otherKey), publicKey, T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Invalid, ShouldRestore: false } &&
              SubscriptionCheck.Evaluate(valid, otherPublicKey, T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Invalid } &&
              SubscriptionCheck.Evaluate(Receipt(p384), Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo()), T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Invalid },
            "A receipt signed by another key, or a non P-256 key, is invalid and never restores");

        // Relógio atrasado: a última hora vista para o recibo vale mais que o relógio do Windows.
        var seen = SubscriptionCheck.Evaluate(valid, publicKey, T0.AddDays(10)).ClockState;
        var setBack = SubscriptionCheck.Evaluate(valid, publicKey, T0.AddDays(-20), seen!);
        var beforeIssue = SubscriptionCheck.Evaluate(Receipt(key, issuedAt: T0.AddDays(5), expiresAt: T0.AddDays(6)), publicKey, T0.AddDays(-30));
        check(setBack is { Verdict: SubscriptionVerdict.Expired, ShouldRestore: true } && setBack.ClockState!.LastSeenUtc == T0.AddDays(10) &&
              beforeIssue.ClockState!.LastSeenUtc == T0.AddDays(5) &&
              SubscriptionCheck.Evaluate(valid, publicKey, T0.AddDays(-20), seen! with { ReceiptHash = "outro" }).Verdict == SubscriptionVerdict.Valid,
            "Setting the clock back does not un-expire a receipt; the clock never goes below the receipt's issue time");

        check(SubscriptionCheck.Evaluate(null, publicKey, T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Missing, ShouldRestore: false } &&
              SubscriptionCheck.Evaluate("{ quebrado", publicKey, T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Invalid, ShouldRestore: false } &&
              SubscriptionCheck.Evaluate("{\"AccountId\":\"x\"}", publicKey, T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Invalid } &&
              SubscriptionCheck.Evaluate(valid, "não-é-base64", T0.AddDays(10)) is { Verdict: SubscriptionVerdict.Invalid },
            "Missing, malformed or incomplete receipts fail safe: nothing is restored");

        check(SubscriptionKeys.IsPlaceholder(SubscriptionKeys.Placeholder) &&
              SubscriptionCheck.Evaluate(valid, SubscriptionKeys.Placeholder, T0.AddYears(1)) is { Verdict: SubscriptionVerdict.Disabled, ShouldRestore: false } &&
              SubscriptionCheck.Evaluate(null, SubscriptionKeys.Placeholder, T0.AddYears(1)).ShouldRestore == false,
            "While the embedded key is the placeholder the production check never restores");

        // Login do Hermes (3 Dez 2026): a chave de produção é a pública P-256 do site, e um recibo de outra chave não passa.
        bool realKey;
        try
        {
            using var production = ECDsa.Create();
            production.ImportSubjectPublicKeyInfo(Convert.FromBase64String(SubscriptionKeys.ProductionPublicKey), out _);
            realKey = production.KeySize == 256 && !SubscriptionKeys.IsPlaceholder(SubscriptionKeys.ProductionPublicKey);
        }
        catch (Exception) { realKey = false; }
        check(realKey && SubscriptionCheck.Evaluate(valid, SubscriptionKeys.ProductionPublicKey, T0.AddDays(-1)).Verdict == SubscriptionVerdict.Invalid,
            "The production key is the site's real P-256 public key, and receipts signed by any other key are refused");
    }
}
