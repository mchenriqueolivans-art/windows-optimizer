using ResetExplode;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>Login do Hermes pelo Discord + licença presa a 1 PC (3 Dez 2026): partes puras.</summary>
static class HermesLoginChecks
{
    public static void Run(Action<bool, string> check)
    {
        // ---- peças do PC: só hash, nunca o valor; UUID genérico de placa não conta ----
        var h = HermesPc.Hash("machine", "ABC-123");
        check(h.Length == 64 && h == HermesPc.Hash("machine", " abc-123 ") && h != HermesPc.Hash("disk", "ABC-123") && HermesPc.Hash("gpu", null) == "",
            "Hermes: PC parts are sent as salted sha256 (case/space-insensitive, part-specific), empty stays empty");
        check(HermesPc.IsGenericUuid("03000200-0400-0500-0006-000700080009") && HermesPc.IsGenericUuid("FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF") &&
              HermesPc.IsGenericUuid("00000000-0000-0000-0000-000000000000") && HermesPc.IsGenericUuid("não-é-uuid") &&
              !HermesPc.IsGenericUuid("4C4C4544-0042-3510-8054-B4C04F563432"),
            "Hermes: generic motherboard UUIDs are ignored, real ones count");
        var pc = HermesPc.From("guid", "03000200-0400-0500-0006-000700080009", "SER1", "BFEBFBFF|i5", "PCI\\VEN_10DE", new string('x', 200));
        check(pc.Board == "" && pc.Machine.Length == 64 && pc.Label.Length == 90 &&
              JsonSerializer.Serialize(pc.Payload()).Contains("\"machine\":\"" + pc.Machine + "\"", StringComparison.Ordinal),
            "Hermes: the request body carries the 5 hashed parts and a short label");

        // ---- volta do navegador ----
        var code = new string('a', 30) + "-_";
        var state = HermesLogin.NewState();
        check(HermesCallback.Parse($"GET /hermes-login?codigo={code}&estado={state} HTTP/1.1") is { } cb && cb.Code == code && cb.State == state &&
              state.Length == 48,
            "Hermes: the browser callback carries the one-time code and the state");
        check(HermesCallback.Parse($"POST /hermes-login?codigo={code}&estado={state} HTTP/1.1") is null &&
              HermesCallback.Parse($"GET /outra?codigo={code}&estado={state} HTTP/1.1") is null &&
              HermesCallback.Parse($"GET /hermes-login?codigo=curto&estado={state} HTTP/1.1") is null &&
              HermesCallback.Parse($"GET /hermes-login?codigo={code}&estado=a<b>c HTTP/1.1") is null &&
              HermesCallback.Parse("GET /favicon.ico HTTP/1.1") is null && HermesCallback.Parse(null) is null,
            "Hermes: anything else on the loopback port is ignored");
        check(HermesLogin.LoginUrl("https://blackholecup.com.br", 51234, state) == $"https://blackholecup.com.br/hermes/entrar?porta=51234&estado={state}",
            "Hermes: the login page URL carries only the port and the state (no personal data)");

        // ---- respostas do site ----
        var offline = HermesReply.Parse("<html>proxy</html>");
        check(offline.Offline && !offline.EndsSession && HermesReply.Parse("{\"ok\":true}").Offline && HermesReply.Parse("{\"ok\":false}").Offline,
            "Hermes: non-API or incomplete answers decide nothing (offline)");
        var other = HermesReply.Parse("{\"ok\":false,\"erro\":\"outro_pc\",\"mensagem\":\"m\",\"pc_atual\":\"i5 · RTX\",\"pode_trocar\":false,\"troca_em\":\"2027-01-05T12:00:00.000Z\"}");
        check(other.Error == HermesErrors.OtherPc && other.EndsSession && other.CurrentPc == "i5 · RTX" && !other.CanSwap &&
              other.SwapAt == new DateTimeOffset(2027, 1, 5, 12, 0, 0, TimeSpan.Zero),
            "Hermes: 'other PC' answer brings the PC label and when the swap opens");
        check(HermesReply.Parse("{\"ok\":false,\"erro\":\"sem_licenca\",\"mensagem\":\"x\"}").EndsSession &&
              HermesReply.Parse("{\"ok\":false,\"erro\":\"sessao_encerrada\",\"mensagem\":\"x\"}").EndsSession &&
              !HermesReply.Parse("{\"ok\":false,\"erro\":\"codigo_invalido\",\"mensagem\":\"x\"}").EndsSession,
            "Hermes: refund/revocation, ended session and other PC end the stored login; a stale code does not");

        // ---- recibo assinado (mesmo formato do site) ----
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var machine = HermesPc.Hash("machine", "3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        string Receipt(string account, string machineId, DateTimeOffset expires)
        {
            var issued = now.AddMinutes(-1);
            var payload = Encoding.UTF8.GetBytes(SubscriptionReceipt.CanonicalPayload(account, machineId, issued, expires));
            var signature = Convert.ToBase64String(key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            return JsonSerializer.Serialize(new
            {
                accountId = account, machineId,
                issuedAtUtc = issued.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                expiresAtUtc = expires.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                signature,
            });
        }
        var receipt = Receipt("discord:123", machine, now.AddDays(7));
        var okJson = "{\"ok\":true,\"token\":\"tok\",\"recibo\":" + receipt +
                     ",\"conta\":{\"id\":\"123\",\"nome\":\"Fulano\",\"usuario\":\"fulano\",\"avatar\":\"\"},\"licenca\":{\"ativa\":true,\"ate\":\"2027-01-02T00:00:00.000Z\",\"plano\":\"Hermes 30 dias\",\"equipe\":false}}";
        var reply = HermesReply.Parse(okJson);
        var session = HermesSession.FromReply(reply, null, now);
        check(reply.Ok && session is { Token: "tok", AccountId: "discord:123", Name: "Fulano", Plan: "Hermes 30 dias" } &&
              HermesSession.FromJson(session.ToJson()) is { AccountId: "discord:123", Token: "tok" } restored && restored.ReceiptJson == session.ReceiptJson,
            "Hermes: a successful login becomes a stored session (and survives the round trip)");
        var renewed = HermesSession.FromReply(HermesReply.Parse(okJson.Replace("\"token\":\"tok\",", "")), "antigo", now);
        check(renewed?.Token == "antigo" && HermesSession.FromReply(HermesReply.Parse(okJson.Replace("\"token\":\"tok\",", "")), null, now) is null,
            "Hermes: renewing keeps the stored token; no token at all is not a session");

        check(HermesGate.Check(session, publicKey, machine, now) == SubscriptionVerdict.Valid &&
              HermesGate.Opens(HermesGate.Check(session, publicKey, machine, now.AddDays(9))) &&
              HermesGate.Check(session, publicKey, machine, now.AddDays(11)) == SubscriptionVerdict.Expired,
            "Hermes: the stored receipt opens the app offline for 7 days + 3 of grace, then it needs the site");
        check(HermesGate.Check(session, publicKey, HermesPc.Hash("machine", "outro-pc"), now) == SubscriptionVerdict.Invalid,
            "Hermes: a session copied to another PC does not open");
        var swapped = new HermesSession { Token = "t", AccountId = "discord:999", ReceiptJson = receipt };
        check(HermesGate.Check(swapped, publicKey, machine, now) == SubscriptionVerdict.Invalid && HermesGate.Check(null, publicKey, machine, now) == SubscriptionVerdict.Missing,
            "Hermes: a receipt of another account, or no session, does not open");
        var forged = new HermesSession { Token = "t", AccountId = "discord:123", ReceiptJson = receipt.Replace(now.AddDays(7).UtcDateTime.ToString("yyyy-MM-dd"), "2030-01-01") };
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        check(HermesGate.Check(forged, publicKey, machine, now) == SubscriptionVerdict.Invalid &&
              HermesGate.Check(session, Convert.ToBase64String(otherKey.ExportSubjectPublicKeyInfo()), machine, now) == SubscriptionVerdict.Invalid,
            "Hermes: an edited expiry or a receipt checked with another key does not open");

        // ---- painel da conta ----
        var account = new HermesAccount(session!);
        var view = AccountView.From(account);
        check(account.IsConnected && view.AccountName == "Fulano" && view.Discord == "@fulano" && view.Plan == "Hermes 30 dias" &&
              new HermesAccount(new HermesSession { Staff = true, Until = now }).ValidUntil is null &&
              AccountView.From(new HermesAccount(new HermesSession { Staff = true })).Plan == "Equipe BLACK HOLE",
            "Hermes: the account panel shows the Discord name, login and plan from the site");

        // Dono, 5 Dez 2026: a tela principal só é montada depois do login conferido. Nada de abrir pelo recibo e pedir
        // o login depois; o recibo guardado só vale quando o site não responde (sem internet).
        var app = Fix2Checks.Source("App.xaml.cs");
        var gate = app[app.IndexOf("internal static bool PassesHermesLogin", StringComparison.Ordinal)..];
        gate = gate[..gate.IndexOf("new LoginWindow(", StringComparison.Ordinal)];
        var login = Fix2Checks.Source("LoginWindow.xaml.cs");
        check(!gate.Contains("return true", StringComparison.Ordinal) && !gate.Contains("OfflineVerdict", StringComparison.Ordinal) &&
              login.Contains("reply.Error == HermesErrors.Offline && HermesAuth.Load() is { } saved", StringComparison.Ordinal),
            "Hermes: the main window is built only after the login screen checks the license online (saved receipt only when offline)");
    }
}
