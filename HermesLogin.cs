using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResetExplode;

/// <summary>
/// Login do Hermes pelo Discord + licença presa a 1 PC (dono, 3 Dez 2026). Partes puras (testáveis):
/// peças do PC embaralhadas, o pedido que volta do navegador, as respostas do site e a decisão de abrir o app.
/// O servidor é o site (src/hermes-licenca.js): ele sabe quem comprou, quem foi reembolsado e qual é o PC da conta.
/// </summary>
public static class HermesLogin
{
    public const string ServerBase = "https://blackholecup.com.br";
    /// <summary>
    /// Só para testar com o site local, e só no build de desenvolvimento (DEBUG): o app publicado nunca lê esta variável
    /// (qualquer programa da conta a grava em HKCU\Environment). Recibo de outro servidor não passa: a chave pública é a embutida.
    /// </summary>
    public const string ServerOverrideVariable = "HERMES_SERVIDOR";
    public const string CallbackPath = "/hermes-login";

    public static string Server()
    {
#if DEBUG
        return ServerFrom(Environment.GetEnvironmentVariable(ServerOverrideVariable));
#else
        return ServerBase;
#endif
    }

    /// <summary>O endereço pedido (https, ou http só em 127.0.0.1/localhost), ou o site oficial.</summary>
    public static string ServerFrom(string? custom) =>
        custom is { Length: > 0 } &&
        Uri.TryCreate(custom.TrimEnd('/'), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback)
            ? uri.GetLeftPart(UriPartial.Authority)
            : ServerBase;

    public static string LoginUrl(string server, int port, string state) =>
        $"{server}/hermes/entrar?porta={port}&estado={Uri.EscapeDataString(state)}";

    /// <summary>Estado aleatório do login (vai e volta pelo navegador; só aceita a resposta com ele).</summary>
    public static string NewState() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string PlansUrl() => Server() + "/loja?produto=hermes-30-dias";
}

/// <summary>Peças do PC que o site compara (nunca o valor: sha256 com prefixo). Fortes: Windows, placa-mãe, disco.</summary>
public sealed record HermesPc(string Machine, string Board, string Disk, string Cpu, string Gpu, string Label)
{
    public static string Hash(string part, string? value)
    {
        var clean = (value ?? "").Trim();
        if (clean.Length == 0) return "";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("hermes:" + part + ":" + clean.ToLowerInvariant()))).ToLowerInvariant();
    }

    /// <summary>UUID de placa-mãe que não identifica nada (zeros, Fs, o famoso 03000200-...-0009 dos fabricantes).</summary>
    public static bool IsGenericUuid(string? uuid)
    {
        var u = (uuid ?? "").Trim().Trim('{', '}').ToUpperInvariant();
        if (!Guid.TryParse(u, out _)) return true;
        var digits = u.Replace("-", "");
        if (digits.Distinct().Count() <= 2) return true;
        return u is "03000200-0400-0500-0006-000700080009" or "00020003-0004-0005-0006-000700080009";
    }

    public static HermesPc From(string? machineGuid, string? boardUuid, string? diskSerial, string? cpuId, string? gpuPnp, string label) =>
        new(Hash("machine", machineGuid),
            IsGenericUuid(boardUuid) ? "" : Hash("board", boardUuid),
            Hash("disk", diskSerial), Hash("cpu", cpuId), Hash("gpu", gpuPnp),
            label.Length > 90 ? label[..90] : label);

    /// <summary>O "pc" do corpo JSON.</summary>
    // Dicionario (nao anonimo): o embaralhamento apaga os nomes dos tipos anonimos e o JSON quebraria.
    public object Payload() => new Dictionary<string, object?>
    {
        ["machine"] = Machine, ["board"] = Board, ["disk"] = Disk, ["cpu"] = Cpu, ["gpu"] = Gpu,
    };
}

/// <summary>O que o navegador trouxe para 127.0.0.1: GET /hermes-login?codigo=...&amp;estado=...</summary>
public sealed record HermesCallback(string Code, string State)
{
    /// <summary>Primeira linha do pedido HTTP. Nulo quando não é a volta do login (favicon, outro caminho, formato errado).</summary>
    public static HermesCallback? Parse(string? requestLine)
    {
        var parts = (requestLine ?? "").Split(' ');
        if (parts.Length < 2 || parts[0] != "GET") return null;
        var target = parts[1];
        var q = target.IndexOf('?');
        if (q < 0 || target[..q] != HermesLogin.CallbackPath) return null;
        string? code = null, state = null;
        foreach (var pair in target[(q + 1)..].Split('&'))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var key = pair[..eq];
            var value = Uri.UnescapeDataString(pair[(eq + 1)..]);
            if (key == "codigo") code = value;
            else if (key == "estado") state = value;
        }
        if (code is null || state is null) return null;
        if (code.Length != 32 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        if (state.Length is < 16 or > 64 || !state.All(char.IsAsciiLetterOrDigit)) return null;
        return new HermesCallback(code, state);
    }
}

public sealed class HermesAccountJson
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("nome")] public string Name { get; set; } = "";
    [JsonPropertyName("usuario")] public string User { get; set; } = "";
    [JsonPropertyName("avatar")] public string Avatar { get; set; } = "";
}

public sealed class HermesLicenseJson
{
    [JsonPropertyName("ativa")] public bool Active { get; set; }
    [JsonPropertyName("ate")] public DateTimeOffset? Until { get; set; }
    [JsonPropertyName("plano")] public string Plan { get; set; } = "";
    [JsonPropertyName("equipe")] public bool Staff { get; set; }
}

/// <summary>Versão nova oferecida na renovação (src/hermes-atualizacao.js). Só vale depois de <see cref="AppUpdate.Accept"/>.</summary>
public sealed class HermesUpdateJson
{
    [JsonPropertyName("versao")] public string Version { get; set; } = "";
    [JsonPropertyName("tamanho")] public long Size { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("notas")] public string Notes { get; set; } = "";
    /// <summary>Assinatura antiga, feita pelo site com a chave dos recibos: não vale mais para atualizar (auditoria 11/12).</summary>
    [JsonPropertyName("assinatura")] public string Signature { get; set; } = "";
    /// <summary>Assinatura da publicação, feita fora do servidor (publish.ps1 -Atualizacao) e conferida com <see cref="SubscriptionKeys.UpdatePublicKey"/>.</summary>
    [JsonPropertyName("assinaturaPublicacao")] public string PublisherSignature { get; set; } = "";
}

/// <summary>Resposta do site (/api/hermes/*): sucesso traz token/recibo; recusa traz erro + o que mostrar.</summary>
public sealed class HermesReply
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("erro")] public string Error { get; set; } = "";
    [JsonPropertyName("mensagem")] public string Message { get; set; } = "";
    [JsonPropertyName("token")] public string? Token { get; set; }
    [JsonPropertyName("recibo")] public JsonElement? Receipt { get; set; }
    [JsonPropertyName("conta")] public HermesAccountJson? Account { get; set; }
    [JsonPropertyName("licenca")] public HermesLicenseJson? License { get; set; }
    [JsonPropertyName("pc_atual")] public string? CurrentPc { get; set; }
    [JsonPropertyName("pode_trocar")] public bool CanSwap { get; set; }
    [JsonPropertyName("troca_em")] public DateTimeOffset? SwapAt { get; set; }
    [JsonPropertyName("atualizacao")] public HermesUpdateJson? Update { get; set; }

    /// <summary>Sem internet, site fora do ar ou resposta que não é do site: nada é decidido (o recibo guardado vale).</summary>
    public bool Offline => Error == HermesErrors.Offline;
    /// <summary>O site disse que ESTE login não vale mais: o app esquece a sessão e pede login de novo.</summary>
    public bool EndsSession => Error is HermesErrors.NoLicense or HermesErrors.SessionEnded or HermesErrors.OtherPc;

    public static HermesReply OfflineReply(string message) => new() { Error = HermesErrors.Offline, Message = message };

    public static HermesReply Parse(string? json)
    {
        try
        {
            var reply = JsonSerializer.Deserialize<HermesReply>(json ?? "");
            if (reply is null || (!reply.Ok && reply.Error.Length == 0)) return OfflineReply("Resposta inesperada do site.");
            if (reply.Ok && (reply.Receipt is null || reply.Receipt.Value.ValueKind != JsonValueKind.Object)) return OfflineReply("Resposta incompleta do site.");
            return reply;
        }
        catch (JsonException) { return OfflineReply("Resposta inesperada do site."); }
    }
}

public static class HermesErrors
{
    public const string Offline = "offline";
    public const string NoLicense = "sem_licenca";
    public const string SessionEnded = "sessao_encerrada";
    public const string OtherPc = "outro_pc";
    public const string CodeExpired = "codigo_invalido";
    /// <summary>"ok" sem recibo assinado pela chave embutida, deste PC e no prazo: não abre (e não é "sem internet").</summary>
    public const string InvalidReceipt = "recibo_invalido";
}

/// <summary>Sessão guardada no PC (cifrada pelo Windows para este usuário): só precisa logar 1 vez.</summary>
public sealed class HermesSession
{
    public string Token { get; set; } = "";
    public string ReceiptJson { get; set; } = "";
    public string AccountId { get; set; } = "";
    public string Name { get; set; } = "";
    public string User { get; set; } = "";
    public string Avatar { get; set; } = "";
    public string Plan { get; set; } = "";
    public DateTimeOffset? Until { get; set; }
    public bool Staff { get; set; }
    public DateTimeOffset CheckedAtUtc { get; set; }

    public static HermesSession? FromReply(HermesReply reply, string? keepToken, DateTimeOffset now)
    {
        if (!reply.Ok || reply.Receipt is not { } receipt) return null;
        var token = reply.Token ?? keepToken;
        if (string.IsNullOrEmpty(token)) return null;
        var receiptJson = receipt.GetRawText();
        string account;
        try { account = receipt.GetProperty("accountId").GetString() ?? ""; }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException) { return null; }
        return new HermesSession
        {
            Token = token, ReceiptJson = receiptJson, AccountId = account,
            Name = reply.Account?.Name ?? "", User = reply.Account?.User ?? "", Avatar = reply.Account?.Avatar ?? "",
            Plan = reply.License?.Plan ?? "", Until = reply.License?.Until, Staff = reply.License?.Staff ?? false,
            CheckedAtUtc = now,
        };
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    public static HermesSession? FromJson(string? json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<HermesSession>(json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>A conta logada, para o painel CONFIGURAR CONTA (tudo vem do site; nada inventado).</summary>
public sealed class HermesAccount : IAccountInfo
{
    private readonly HermesSession _session;
    public HermesAccount(HermesSession session) => _session = session;

    public bool IsConnected => true;
    public string? Email => null;
    public string? AccountName => _session.Name.Length > 0 ? _session.Name : null;
    public string? DiscordLogin => _session.User.Length > 0 ? "@" + _session.User : null;
    public string? PlanName => _session.Staff ? "Equipe BLACK HOLE" : _session.Plan.Length > 0 ? _session.Plan : null;
    /// <summary>Equipe não vence: sem data.</summary>
    public DateTimeOffset? ValidUntil => _session.Staff ? null : _session.Until;
    public string? MaskedPaymentMethod => null;
    public IReadOnlyList<AccountPayment> Payments { get; } = Array.Empty<AccountPayment>();
    public bool CanSignIn => true;
    public bool CanManagePayment => true;
    public bool CanReenableWindowsUpdate => true;
    public bool CanUninstall => true;
}

/// <summary>Abrir ou não o app com a sessão guardada, SEM internet: o recibo assinado decide.</summary>
public static class HermesGate
{
    /// <summary>
    /// Recibo do site, conferido com a chave pública embutida: tem que ser desta conta e DESTE PC (peça "machine")
    /// e estar no prazo (vale 7 dias + 3 de tolerância sem internet; nos 7 primeiros dias depois da compra o site
    /// emite recibo de 24 h, que não tem tolerância; online o app renova a cada abertura).
    /// </summary>
    public static SubscriptionVerdict Check(HermesSession? session, string publicKey, string machineHash, DateTimeOffset now) =>
        Evaluate(session, publicKey, machineHash, now, clock: null).Verdict;

    /// <summary>
    /// Igual a <see cref="Check"/>, com a maior hora já vista para o recibo (selada na pasta protegida, item 18):
    /// atrasar o relógio do Windows não estende o recibo. Quem chama grava o <see cref="SubscriptionDecision.ClockState"/> devolvido.
    /// </summary>
    public static SubscriptionDecision Evaluate(HermesSession? session, string publicKey, string machineHash, DateTimeOffset now, SubscriptionClockState? clock)
    {
        if (session is null || string.IsNullOrEmpty(session.ReceiptJson))
            return new(SubscriptionVerdict.Missing, "Recibo da assinatura não encontrado.");
        return SubscriptionCheck.Evaluate(session.ReceiptJson, publicKey, now, clock, machineId: machineHash,
            expectedAccountId: session.AccountId.Length > 0 ? session.AccountId : SubscriptionAccountBinding.ExpectedAccount(null));
    }

    public static bool Opens(SubscriptionVerdict verdict) => verdict is SubscriptionVerdict.Valid or SubscriptionVerdict.InGrace;

    /// <summary>
    /// Resposta online (login e renovação): "ok" só vale com o recibo NOVO assinado pela chave embutida, desta conta,
    /// DESTE PC e no prazo. Sem isso (servidor falso, HERMES_SERVIDOR, proxy), vira o erro "recibo_invalido" — nunca
    /// "sem internet", para não cair no recibo guardado sem aviso. Recusa do site passa como veio.
    /// </summary>
    public static HermesReply RequireSignedReceipt(HermesReply reply, string? keepToken, string publicKey, string machineHash, DateTimeOffset now)
    {
        if (!reply.Ok) return reply;
        var session = HermesSession.FromReply(reply, keepToken, now);
        if (session is not null && Check(session, publicKey, machineHash, now) == SubscriptionVerdict.Valid) return reply;
        return new HermesReply
        {
            Error = HermesErrors.InvalidReceipt,
            Message = "A resposta do site não confere com este PC. Confira se a data e a hora do Windows estão certas e tente de novo.",
        };
    }
}
