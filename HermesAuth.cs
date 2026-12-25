using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Parte do login que fala com o Windows e com o site (só no app; a lógica pura está em <see cref="HermesLogin"/>).
///  - PC: lê as 5 peças (MachineGuid, UUID da placa-mãe, serial do disco do Windows, processador, placa de vídeo).
///  - Sessão: %LocalAppData%\HermesOptimizer\sessao.bin, cifrada pelo Windows (DPAPI) para este usuário.
///  - Login: abre o navegador em /hermes/entrar e espera a volta em 127.0.0.1 (porta aleatória, estado de uso único).
///  - Renovar: a cada abertura e a cada 6 h; o site diz se a licença continua (reembolso/revogação travam na hora).
/// </summary>
public static class HermesAuth
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("HermesOptimizer.sessao.v1");
    private static HermesPc? _pc;
    private static readonly object Gate = new();

    public static string SessionPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HermesOptimizer", SessionFileName);

    public static string AppVersion =>
        typeof(HermesAuth).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";

    // ---- sessão guardada ------------------------------------------------------------------------------
    // A pasta é do usuário e o app roda como administrador: ler, gravar e apagar sessao.bin sempre pelo handle da pasta,
    // sem seguir junção nem link (auditoria R2). Uma pasta trocada por redirecionamento faz a operação falhar, nunca ir longe.
    private const string SessionFileName = "sessao.bin";

    public static HermesSession? Load()
    {
        try
        {
            using var folder = SafeUserFiles.OpenFolder(Path.GetDirectoryName(SessionPath)!, create: false);
            if (!folder.Exists(SessionFileName)) return null;
            var plain = ProtectedData.Unprotect(folder.ReadAllBytes(SessionFileName, 1024 * 1024), Entropy, DataProtectionScope.CurrentUser);
            return HermesSession.FromJson(Encoding.UTF8.GetString(plain));
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException) { return null; }
    }

    public static void Save(HermesSession session)
    {
        var sealedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(session.ToJson()), Entropy, DataProtectionScope.CurrentUser);
        SafeUserFiles.WriteAllBytes(SessionPath, sealedBytes);
        SyncProtectedReceipt(session);
    }

    public static void Clear()
    {
        try
        {
            using var folder = SafeUserFiles.OpenFolder(Path.GetDirectoryName(SessionPath)!, create: false);
            if (folder.Exists(SessionFileName)) folder.DeleteEntry(SessionFileName); // um link plantado some como link
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Cópia elevada: grava o recibo também na pasta protegida (a tarefa de logon confere a assinatura por ele e
    /// restaura o PC se a licença acabar) e registra a conta deste PC. Sem administrador não há o que fazer aqui.
    /// </summary>
    public static void SyncProtectedReceipt(HermesSession session)
    {
        if (!App.IsElevated() || RuntimeGuards.TestMode) return;
        try
        {
            RestoreRuntime.StoreReceipt(session.ReceiptJson, session.Token);
            RestoreRuntime.BindSubscriptionAccount(session.AccountId);
        }
        catch (Exception) { /* pasta protegida indisponível: o login vale mesmo assim; a próxima abertura tenta de novo */ }
    }

    /// <summary>
    /// Abre com a sessão guardada, sem internet (recibo assinado, desta conta e deste PC, no prazo). Item 18: o
    /// relógio vale a maior hora já vista para o recibo, selada na pasta protegida; atrasar o Windows não estende nada.
    /// </summary>
    public static SubscriptionVerdict OfflineVerdict(HermesSession? session)
    {
        var protectedClock = App.IsElevated() && !RuntimeGuards.TestMode;
        var decision = HermesGate.Evaluate(session, SubscriptionKeys.ProductionPublicKey, Pc().Machine, DateTimeOffset.UtcNow,
            protectedClock ? RestoreRuntime.ReadSessionClock() : null);
        if (protectedClock && decision.ClockState is { } state) RestoreRuntime.WriteSessionClock(state);
        return decision.Verdict;
    }

    // ---- peças do PC -------------------------------------------------------------------------------------
    public static HermesPc Pc()
    {
        lock (Gate) return _pc ??= ReadPc();
    }

    private static HermesPc ReadPc()
    {
        string? guid = null, board = null, disk = null, cpu = null, gpu = null, cpuName = null, gpuName = null;
        try
        {
            using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            if (key?.GetValue("MachineGuid") is string g && Guid.TryParse(g, out var parsed)) guid = parsed.ToString("D");
        }
        catch (Exception) { }
        board = Wmi("SELECT UUID FROM Win32_ComputerSystemProduct", "UUID");
        disk = SystemDiskSerial();
        cpu = Wmi("SELECT ProcessorId FROM Win32_Processor", "ProcessorId");
        cpuName = Wmi("SELECT Name FROM Win32_Processor", "Name");
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController");
            foreach (ManagementObject o in searcher.Get())
                using (o)
                {
                    var pnp = o["PNPDeviceID"] as string;
                    if (pnp is null || !pnp.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) continue;
                    gpu ??= pnp;
                    gpuName ??= (o["Name"] as string)?.Trim();
                }
        }
        catch (Exception) { }
        var label = string.Join(" · ", new[] { Short(cpuName), Short(gpuName) }.Where(s => s.Length > 0));
        return HermesPc.From(guid ?? "maquina-desconhecida", board, disk, cpu is null ? null : cpu + "|" + cpuName, gpu, label.Length > 0 ? label : Environment.MachineName);
    }

    private static string Short(string? name) =>
        string.Join(' ', (name ?? "").Replace("(R)", "").Replace("(TM)", "").Replace("(tm)", "").Replace(" CPU", "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static string? Wmi(string query, string property)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            foreach (ManagementObject o in searcher.Get())
                using (o)
                    if (o[property] is string s && s.Trim().Length > 0) return s.Trim();
        }
        catch (Exception) { }
        return null;
    }

    /// <summary>Serial do disco onde está o Windows (C:), filtrado como os periféricos (serial falso vira vazio).</summary>
    private static string? SystemDiskSerial()
    {
        try
        {
            var drive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
            using var parts = new ManagementObjectSearcher($"ASSOCIATORS OF {{Win32_LogicalDisk.DeviceID='{drive}'}} WHERE AssocClass=Win32_LogicalDiskToPartition");
            foreach (ManagementObject part in parts.Get())
                using (part)
                {
                    using var disks = new ManagementObjectSearcher($"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{part["DeviceID"]}'}} WHERE AssocClass=Win32_DiskDriveToDiskPartition");
                    foreach (ManagementObject d in disks.Get())
                        using (d)
                            if (Peripherals.RealSerial(d["SerialNumber"] as string) is { } serial) return serial;
                }
        }
        catch (Exception) { }
        return null;
    }

    // ---- site -----------------------------------------------------------------------------------------------
    // Corpo JSON como dicionario (nao anonimo): o Obfuscar apaga os nomes dos tipos anonimos e o System.Text.Json quebra ao serializar.
    private static Dictionary<string, object?> Corpo(params (string Nome, object? Valor)[] campos)
    {
        var d = new Dictionary<string, object?>();
        foreach (var (nome, valor) in campos) d[nome] = valor;
        return d;
    }

    private static async Task<HermesReply> Post(string path, object body, string? token, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, HermesLogin.Server() + path)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
            if (token is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            request.Headers.UserAgent.ParseAdd("HermesOptimizer/" + AppVersion);
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            // 5xx, 429 e página que não é a API (proxy, Wi-Fi de hotel): nada decidido.
            if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var busy = HermesReply.Parse(text);
                return HermesReply.OfflineReply(busy.Message.Length > 0 && !busy.Offline ? busy.Message : "O site não respondeu. Tente de novo em instantes.");
            }
            return HermesReply.Parse(text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return HermesReply.OfflineReply("Sem conexão com o site. Confira a internet e tente de novo.");
        }
    }

    public static async Task<HermesReply> Activate(string code, bool swap, CancellationToken ct)
    {
        var pc = Pc();
        var reply = await Post("/api/hermes/ativar", Corpo(("codigo", code), ("pc", pc.Payload()), ("nome_pc", pc.Label), ("versao", AppVersion), ("trocar", swap)), null, ct)
            .ConfigureAwait(false);
        return SignedOnly(reply, keepToken: null);
    }

    /// <summary>
    /// Ponto central (login, renovação, conferência de 6 h e tarefa de logon): "ok" do site só vale com o recibo novo
    /// assinado pela chave embutida, deste PC e no prazo; senão vira "recibo_invalido" (nunca abre o app).
    /// </summary>
    private static HermesReply SignedOnly(HermesReply reply, string? keepToken) =>
        HermesGate.RequireSignedReceipt(reply, keepToken, SubscriptionKeys.ProductionPublicKey, Pc().Machine, DateTimeOffset.UtcNow);

    /// <summary>
    /// Confere a licença no site e guarda o recibo novo. Site disse que acabou: apaga a sessão. Sem internet:
    /// devolve Offline e a sessão guardada continua valendo até o recibo vencer.
    /// </summary>
    public static async Task<HermesReply> Renew(CancellationToken ct)
    {
        var session = Load();
        if (session is null || session.Token.Length == 0) return new HermesReply { Error = HermesErrors.SessionEnded, Message = "Entre com o Discord." };
        var reply = await RenewWithToken(session.Token, ct).ConfigureAwait(false);
        if (reply.Ok && HermesSession.FromReply(reply, session.Token, DateTimeOffset.UtcNow) is { } fresh) Save(fresh);
        else if (reply.EndsSession) Clear();
        return reply;
    }

    /// <summary>Só a chamada ao site (a tarefa de logon usa com o token da pasta protegida, sem a sessão do usuário).</summary>
    public static async Task<HermesReply> RenewWithToken(string token, CancellationToken ct) =>
        SignedOnly(await Post("/api/hermes/renovar", Corpo(("pc", Pc().Payload()), ("versao", AppVersion)), token, ct).ConfigureAwait(false), token);

    private static readonly HttpClient DownloadHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// Baixa a atualização com o login deste PC para <paramref name="destination"/>, conferindo tamanho e SHA-256
    /// enquanto grava. Não confere: apaga o arquivo e devolve o motivo. Certo: nulo.
    /// </summary>
    public static async Task<string?> DownloadUpdateAsync(AppUpdateOffer offer, string destination, IProgress<double>? progress, CancellationToken ct)
    {
        var session = Load();
        if (session is null || session.Token.Length == 0) return "Entre com o Discord para atualizar.";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, HermesLogin.Server() + "/api/hermes/atualizacao/baixar")
            {
                Content = new StringContent(JsonSerializer.Serialize(Corpo(("pc", Pc().Payload()), ("versao", AppVersion))), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.Token);
            request.Headers.UserAgent.ParseAdd("HermesOptimizer/" + AppVersion);
            using var response = await DownloadHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var reply = HermesReply.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                return reply.Message.Length > 0 ? reply.Message : $"O site recusou o download ({(int)response.StatusCode}).";
            }
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long written = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    written += read;
                    if (written > offer.Size) break;
                    sha.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    progress?.Report((double)written / offer.Size);
                }
            }
            var hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (written == offer.Size && hash == offer.Sha256) return null;
            TryDelete(destination);
            return "O arquivo baixado não confere com a versão publicada. Nada foi instalado.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            TryDelete(destination);
            return "O download parou: " + ex.Message;
        }
        catch (OperationCanceledException)
        {
            TryDelete(destination);
            throw;
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Telemetria opcional (Configurações > Ativar Telemetria): manda o relatório com o login deste PC. Só confere se
    /// o site aceitou (2xx); qualquer falha devolve false e nada muda no app (tenta de novo mais tarde).
    /// </summary>
    public static async Task<bool> SendTelemetryAsync(Dictionary<string, object?> report, CancellationToken ct)
    {
        var session = Load();
        if (session is null || session.Token.Length == 0) return false;
        try
        {
            var body = new Dictionary<string, object?>(report) { ["pc"] = Pc().Payload() };
            using var request = new HttpRequestMessage(HttpMethod.Post, HermesLogin.Server() + "/api/hermes/telemetria")
            {
                Content = new StringContent(Telemetry.Serialize(body), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.Token);
            request.Headers.UserAgent.ParseAdd("HermesOptimizer/" + AppVersion);
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or NotSupportedException) { return false; }
    }

    /// <summary>Sair: apaga o login deste PC (o PC continua sendo o da conta no site).</summary>
    public static async Task Logout()
    {
        var session = Load();
        Clear();
        if (session?.Token is { Length: > 0 } token)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await Post("/api/hermes/sair", Corpo(), token, cts.Token).ConfigureAwait(false);
        }
    }

    // ---- login pelo navegador --------------------------------------------------------------------------------
    /// <summary>
    /// Abre o navegador no site e espera o código voltar em http://127.0.0.1:porta/hermes-login (até 5 min).
    /// Nulo: cancelado ou tempo esgotado.
    /// </summary>
    public static async Task<string?> WaitBrowserCode(Action<string> opened, CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var state = HermesLogin.NewState();
            var url = HermesLogin.LoginUrl(HermesLogin.Server(), port, state);
            try { LinkOpener.Open(url); } catch (Exception) { }
            opened(url);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(timeout.Token).ConfigureAwait(false);
                client.ReceiveTimeout = 5000;
                using var stream = client.GetStream();
                var line = await ReadRequestLine(stream, timeout.Token).ConfigureAwait(false);
                var callback = HermesCallback.Parse(line);
                var valid = callback is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(callback.State), Encoding.ASCII.GetBytes(state));
                await Respond(stream, valid).ConfigureAwait(false);
                if (valid) return callback!.Code;
            }
        }
        catch (OperationCanceledException) { return null; }
        finally { listener.Stop(); }
    }

    private static async Task<string> ReadRequestLine(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var read = 0;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (read < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(read), cts.Token).ConfigureAwait(false);
                if (n == 0) break;
                read += n;
                var text = Encoding.ASCII.GetString(buffer, 0, read);
                var end = text.IndexOf("\r\n", StringComparison.Ordinal);
                if (end >= 0) return text[..end];
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return "";
    }

    private static async Task Respond(NetworkStream stream, bool ok)
    {
        var title = ok ? Loc.T("Pronto!") : "HIDRA Optimizer";
        var text = ok ? Loc.T("Pode fechar esta aba e voltar para o HIDRA.") : Loc.T("Este link não é do login atual. Volte para o HIDRA e clique em Entrar com Discord.");
        var html = "<!doctype html><html><head><meta charset=\"utf-8\"><title>HIDRA Optimizer</title><style>" +
                   "body{margin:0;min-height:100vh;display:grid;place-items:center;background:radial-gradient(70% 60% at 50% 25%,#dbe7ff,#f3f6fb 70%);font-family:Segoe UI,system-ui,sans-serif;color:#172033}" +
                   "main{text-align:center;padding:2.2rem 2.4rem;border-radius:22px;border:1px solid #c7d8fa;background:#fff;box-shadow:0 30px 80px -34px rgba(37,99,235,.55)}" +
                   "b{display:block;font-size:1.6rem;margin-bottom:.4rem;color:#1e40af}span{color:#5b6678}</style></head><body><main><b>" +
                   WebUtility.HtmlEncode(title) + "</b><span>" + WebUtility.HtmlEncode(text) + "</span></main></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {(ok ? "200 OK" : "400 Bad Request")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
        try
        {
            await stream.WriteAsync(head).ConfigureAwait(false);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
        }
        catch (IOException) { }
    }
}
