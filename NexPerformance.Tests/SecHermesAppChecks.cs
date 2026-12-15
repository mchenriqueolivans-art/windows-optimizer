using ResetExplode;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>
/// Auditoria de segurança do app (6 Dez 2026), itens 3, 4, 13, 14, 15 e 16: DLL só do System32, arquivos do perfil
/// sempre pelo handle (R2), ganchos HERMES_* só no build de desenvolvimento, login online só com recibo assinado e
/// rascunho do PDF na pasta protegida. As pastas usam as classes REAIS do Windows, sem administrador.
/// </summary>
static class SecHermesAppChecks
{
    public static void Run(Action<bool, string> check)
    {
        DllSearchChecks(check);
        ProfileFileChecks(check);
        CrashLogCleanupChecks(check);
        EnvironmentHookChecks(check);
        SignedReceiptChecks(check);
        PdfWorkFolderChecks(check);
        ShortReceiptChecks(check);
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }

    private static string[] AppSources()
    {
        var root = Path.GetDirectoryName(Fix2Checks.SourcePath("ResetExplode.csproj"))!;
        return Directory.GetFiles(root, "*.cs", SearchOption.TopDirectoryOnly);
    }

    // ---------------------------------------------------------------- 3: nvml.dll e DLLs do P/Invoke

    private static void DllSearchChecks(Action<bool, string> check)
    {
        var attribute = (DefaultDllImportSearchPathsAttribute?)Attribute.GetCustomAttribute(typeof(Nvml).Assembly, typeof(DefaultDllImportSearchPathsAttribute));
        var nvml = Fix2Checks.Source("Nvml.cs");
        check(attribute?.Paths == DllImportSearchPath.System32 &&
              nvml.Contains("[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]", StringComparison.Ordinal),
            "Sec 3: every P/Invoke of the app looks for its DLL only in System32 (never the current folder or the PATH)");

        var system = Environment.SystemDirectory;
        var nvsmi = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI");
        var paths = Nvml.TrustedLibraryPaths();
        check(paths.Count == 2 && paths.All(Path.IsPathFullyQualified) &&
              string.Equals(paths[0], Path.Combine(system, "nvml.dll"), StringComparison.OrdinalIgnoreCase) &&
              string.Equals(paths[1], Path.Combine(nvsmi, "nvml.dll"), StringComparison.OrdinalIgnoreCase),
            "Sec 3: nvml.dll is accepted only by full path, from System32 or Program Files\\NVIDIA Corporation\\NVSMI");
        check(nvml.Contains("NativeLibrary.SetDllImportResolver(typeof(Nvml).Assembly, Resolve)", StringComparison.Ordinal) &&
              nvml.Contains("throw new DllNotFoundException(", StringComparison.Ordinal) &&
              !nvml.Contains("GetEnvironmentVariable", StringComparison.Ordinal),
            "Sec 3: without nvml.dll in those folders the app gives up (the resolver throws; the runtime never searches the PATH)");

        // Todo DllImport do app aponta para uma DLL do Windows (System32) ou para a nvml (resolvida acima).
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "advapi32.dll", "cfgmgr32.dll", "d3d12.dll", "dxgi.dll", "gdi32.dll", "iphlpapi.dll", "kernel32.dll", "ntdll.dll", "pdh.dll",
            "powrprof.dll", "setupapi.dll", "shell32.dll", "shlwapi.dll", "tbs.dll", "user32.dll", "dwmapi.dll", "winmm.dll", "uxtheme.dll",
            "ole32.dll", "version.dll", "wtsapi32.dll", "userenv.dll", "netapi32.dll", "crypt32.dll", "wintrust.dll", "psapi.dll", "dbghelp.dll",
            "ws2_32.dll", "ntdll", "kernel32", "user32",
            "mfplat.dll", // Media Foundation (System32): só lista os compressores de vídeo da placa (14 Dez 2026)
        };
        var foreign = AppSources()
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "(?:DllImport|LibraryImport)\\(\\s*\"([^\"]+)\"")
                .Select(match => Path.GetFileName(file) + ": " + match.Groups[1].Value))
            .Where(entry => !allowed.Contains(entry[(entry.IndexOf(": ", StringComparison.Ordinal) + 2)..]))
            .ToList();
        check(foreign.Count == 0, "Sec 3: no P/Invoke of the app names a DLL outside Windows' System32 " + string.Join(", ", foreign));
    }

    // ---------------------------------------------------------------- 4 / 14: arquivos do perfil pelo handle (R2)

    private static void ProfileFileChecks(Action<bool, string> check)
    {
        var sandbox = Fix2Checks.Sandbox("sec4");
        try
        {
            var outside = Path.Combine(sandbox, "fora");
            Directory.CreateDirectory(outside);
            var bait = new[] { new HealthHistory.Sample(new DateTime(2026, 12, 1), 55) };
            File.WriteAllText(Path.Combine(outside, "saude.json"), JsonSerializer.Serialize(bait));
            File.WriteAllText(Path.Combine(outside, "diagnostics.json"), "{\"Version\":2,\"Key\":\"isca\"}");
            var before = Directory.GetFileSystemEntries(outside).OrderBy(x => x).ToArray();
            Fix2Checks.Junction(Path.Combine(sandbox, "BlackHole"), outside);
            var redirected = Path.Combine(sandbox, "BlackHole");

            var history = new[] { new HealthHistory.Sample(new DateTime(2026, 12, 6), 80) };
            HealthHistory.Save(history, Path.Combine(redirected, "saude.json"));
            DiagnosticsCache.Save(new DiagnosticsCache { Key = "novo" }, Path.Combine(redirected, "diagnostics.json"));
            check(Directory.GetFileSystemEntries(outside).OrderBy(x => x).SequenceEqual(before) &&
                  HealthHistory.Load(Path.Combine(outside, "saude.json")).Single().Score == 55 &&
                  File.ReadAllText(Path.Combine(outside, "diagnostics.json")).Contains("isca", StringComparison.Ordinal),
                "Sec 4: the health history and the diagnostics cache are never written through a junction (nothing changes behind it)");
            check(HealthHistory.Load(Path.Combine(redirected, "saude.json")).Count == 0 &&
                  DiagnosticsCache.Load(Path.Combine(redirected, "diagnostics.json")) is null,
                "Sec 4: they are never read through a junction either (a planted file behind it is ignored)");

            // Caminho normal: grava atômico (sem o .tmp de nome fixo) e lê de volta.
            var folder = Path.Combine(sandbox, "normal");
            HealthHistory.Save(history, Path.Combine(folder, "saude.json"));
            DiagnosticsCache.Save(new DiagnosticsCache { Key = "pc-1", SavedAt = DateTimeOffset.UnixEpoch }, Path.Combine(folder, "diagnostics.json"));
            check(HealthHistory.Load(Path.Combine(folder, "saude.json")).Single().Score == 80 &&
                  DiagnosticsCache.Load(Path.Combine(folder, "diagnostics.json"))?.Key == "pc-1" &&
                  Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(x => x).SequenceEqual(new[] { "diagnostics.json", "saude.json" }),
                "Sec 4: in a normal profile folder both still save atomically and load back (no fixed-name .tmp left)");
            check(HealthHistory.Load(Path.Combine(sandbox, "nao-existe", "saude.json")).Count == 0 &&
                  DiagnosticsCache.Load(Path.Combine(sandbox, "nao-existe", "diagnostics.json")) is null,
                "Sec 4: a missing folder just means no history/cache yet");
        }
        finally { Fix2Checks.Cleanup(sandbox); }

        // Fonte (como as conferências R2): nenhum desses arquivos volta a mexer no perfil por caminho comum.
        foreach (var file in new[] { "HealthHistory.cs", "DiagnosticsCache.cs", "PcInfoCache.cs" })
        {
            var source = Fix2Checks.Source(file);
            check(source.Contains("SafeUserFiles.WriteAllText(", StringComparison.Ordinal) && source.Contains("SafeUserFiles.OpenFolder(", StringComparison.Ordinal) &&
                  !new[] { "File.Move(", "File.WriteAllText(", "File.ReadAllText(", "File.Exists(", "Directory.CreateDirectory(" }
                      .Any(call => source.Contains(call, StringComparison.Ordinal)),
                $"Sec 4: {file} reads and writes only through SafeUserFiles (no path-based File/Directory calls in the user's profile)");
        }
        var auth = Fix2Checks.Source("HermesAuth.cs");
        var sessionPart = auth[auth.IndexOf("// ---- sessão guardada", StringComparison.Ordinal)..auth.IndexOf("public static void SyncProtectedReceipt", StringComparison.Ordinal)];
        check(sessionPart.Contains("SafeUserFiles.WriteAllBytes(SessionPath", StringComparison.Ordinal) &&
              sessionPart.Contains("folder.DeleteEntry(SessionFileName)", StringComparison.Ordinal) &&
              sessionPart.Contains("folder.ReadAllBytes(SessionFileName", StringComparison.Ordinal) &&
              !new[] { "DurableFile.", "File.Delete(", "File.ReadAllBytes(", "File.Exists(", "Directory.CreateDirectory(" }
                  .Any(call => sessionPart.Contains(call, StringComparison.Ordinal)),
            "Sec 14: the login session (sessao.bin) is saved, read and deleted only through the folder handle (never through a junction or link)");
        var update = Fix2Checks.Source("MainWindow.Update.cs");
        check(update.Contains("AppUpdate.ClearCrashLogs(CrashLog.DefaultFolder)", StringComparison.Ordinal) &&
              !update.Contains("ClearFolder(CrashLog", StringComparison.Ordinal),
            "Sec 14: after an update the old crash logs are cleared through the folder handle, not by path");
    }

    private static void CrashLogCleanupChecks(Action<bool, string> check)
    {
        var sandbox = Fix2Checks.Sandbox("sec14");
        try
        {
            var target = Path.Combine(sandbox, "alvo");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "importante.dll"), "não apagar");
            File.WriteAllText(Path.Combine(target, "outro.sys"), "não apagar");

            // A própria pasta "erros" virou junção para uma pasta do sistema: nada do destino é apagado.
            var redirected = Path.Combine(sandbox, "BlackHole-j", "erros");
            Directory.CreateDirectory(Path.GetDirectoryName(redirected)!);
            Fix2Checks.Junction(redirected, target);
            check(AppUpdate.ClearCrashLogs(redirected) && File.Exists(Path.Combine(target, "importante.dll")) && File.Exists(Path.Combine(target, "outro.sys")),
                "Sec 14: if the crash-log folder is a junction, the post-update cleanup deletes nothing behind it");

            // Uma pasta acima virou junção: também recusa.
            var above = Path.Combine(sandbox, "acima");
            Directory.CreateDirectory(Path.Combine(target, "erros"));
            File.WriteAllText(Path.Combine(target, "erros", "erro-1.txt"), "fica");
            Fix2Checks.Junction(above, target);
            check(AppUpdate.ClearCrashLogs(Path.Combine(above, "erros")) && File.Exists(Path.Combine(target, "erros", "erro-1.txt")),
                "Sec 14: a junction above the crash-log folder is refused too");

            // Pasta normal: apaga os registros e os links (só o link), deixa as subpastas e o destino dos links.
            var errors = Path.Combine(sandbox, "BlackHole", "erros");
            Directory.CreateDirectory(Path.Combine(errors, "sub"));
            File.WriteAllText(Path.Combine(errors, "erro-20261201.txt"), "x");
            File.WriteAllText(Path.Combine(errors, "erro-20261202.txt"), "y");
            File.WriteAllText(Path.Combine(errors, "sub", "dentro.txt"), "z");
            Fix2Checks.Junction(Path.Combine(errors, "link"), target);
            check(AppUpdate.ClearCrashLogs(errors) &&
                  !File.Exists(Path.Combine(errors, "erro-20261201.txt")) && !File.Exists(Path.Combine(errors, "erro-20261202.txt")) &&
                  !Directory.Exists(Path.Combine(errors, "link")) && File.Exists(Path.Combine(errors, "sub", "dentro.txt")) &&
                  File.Exists(Path.Combine(target, "importante.dll")),
                "Sec 14: in a normal folder the old crash logs go away; a link inside is removed as a link (its target stays)");
            check(AppUpdate.ClearCrashLogs(Path.Combine(sandbox, "nao-existe")),
                "Sec 14: no crash-log folder means nothing to clean");
        }
        finally { Fix2Checks.Cleanup(sandbox); }
    }

    // ---------------------------------------------------------------- 13 / 15: ganchos HERMES_* só em DEBUG

    /// <summary>Toda leitura de variável de ambiente no arquivo fica dentro de um bloco <c>#if DEBUG</c>.</summary>
    private static bool EnvironmentReadsOnlyInDebug(string source, out int reads)
    {
        reads = 0;
        var at = 0;
        while ((at = source.IndexOf("Environment.GetEnvironmentVariable(", at, StringComparison.Ordinal)) >= 0)
        {
            reads++;
            var before = source[..at];
            var opened = before.LastIndexOf("#if DEBUG", StringComparison.Ordinal);
            var closed = Math.Max(before.LastIndexOf("#endif", StringComparison.Ordinal), before.LastIndexOf("#else", StringComparison.Ordinal));
            if (opened < 0 || closed > opened) return false;
            at++;
        }
        return reads > 0;
    }

    private static void EnvironmentHookChecks(Action<bool, string> check)
    {
        foreach (var (file, variable) in new[]
        {
            ("LocWpf.cs", "HERMES_LOC_MISSES"), ("MainWindow.Disks.cs", "HERMES_REPORT_TO"),
            ("MainWindow.Parts.cs", "HERMES_PARTS_DEMO"), ("HermesLogin.cs", "ServerOverrideVariable"),
        })
        {
            var source = Fix2Checks.Source(file);
            check(source.Contains(variable, StringComparison.Ordinal) && EnvironmentReadsOnlyInDebug(source, out _),
                $"Sec 13/15: {file} reads its test hook ({variable}) only in the development build (#if DEBUG), never in the published admin app");
        }

        check(HermesLogin.ServerFrom("https://teste.example.com/") == "https://teste.example.com" &&
              HermesLogin.ServerFrom("http://127.0.0.1:8080/api") == "http://127.0.0.1:8080" &&
              HermesLogin.ServerFrom("http://evil.example.com") == HermesLogin.ServerBase &&
              HermesLogin.ServerFrom("") == HermesLogin.ServerBase && HermesLogin.ServerFrom(null) == HermesLogin.ServerBase,
            "Sec 15: the developer server override accepts only https or http on loopback");
        var previous = Environment.GetEnvironmentVariable(HermesLogin.ServerOverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(HermesLogin.ServerOverrideVariable, "http://127.0.0.1:8080");
#if DEBUG
            check(HermesLogin.Server() == "http://127.0.0.1:8080",
                "Sec 15: HERMES_SERVIDOR still works in the development (DEBUG) build");
#else
            check(HermesLogin.Server() == HermesLogin.ServerBase,
                "Sec 15: the published (Release) build ignores HERMES_SERVIDOR and always talks to the official site");
#endif
        }
        finally { Environment.SetEnvironmentVariable(HermesLogin.ServerOverrideVariable, previous); }
    }

    // ---------------------------------------------------------------- 15: login online só com recibo assinado

    private static void SignedReceiptChecks(Action<bool, string> check)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var machine = HermesPc.Hash("machine", "3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        string Receipt(ECDsa signer, string account, string machineId, DateTimeOffset issued, DateTimeOffset expires)
        {
            var payload = Encoding.UTF8.GetBytes(SubscriptionReceipt.CanonicalPayload(account, machineId, issued, expires));
            var signature = Convert.ToBase64String(signer.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            return JsonSerializer.Serialize(new
            {
                accountId = account, machineId,
                issuedAtUtc = issued.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                expiresAtUtc = expires.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                signature,
            });
        }
        HermesReply Ok(string receipt, bool withToken = true) => HermesReply.Parse(
            "{\"ok\":true," + (withToken ? "\"token\":\"tok\"," : "") + "\"recibo\":" + receipt +
            ",\"licenca\":{\"ativa\":true,\"equipe\":true}}");
        HermesReply Gate(HermesReply reply, string? keep = null) => HermesGate.RequireSignedReceipt(reply, keep, publicKey, machine, now);

        // O crack do achado 15: servidor falso responde ok com um recibo qualquer.
        var fake = Gate(Ok("{\"accountId\":\"a\"}"));
        check(!fake.Ok && fake.Error == HermesErrors.InvalidReceipt && !fake.Offline && !fake.EndsSession && fake.Message.Length > 0,
            "Sec 15: an 'ok' with an unsigned receipt (fake server) is refused as recibo_invalido — not offline, so the stored receipt does not kick in");
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var good = Receipt(key, "discord:1", machine, now.AddMinutes(-1), now.AddDays(7));
        check(Gate(Ok(Receipt(otherKey, "discord:1", machine, now.AddMinutes(-1), now.AddDays(7)))).Error == HermesErrors.InvalidReceipt &&
              Gate(Ok(Receipt(key, "discord:1", HermesPc.Hash("machine", "outro"), now.AddMinutes(-1), now.AddDays(7)))).Error == HermesErrors.InvalidReceipt &&
              Gate(Ok(Receipt(key, "discord:1", machine, now.AddDays(-10), now.AddDays(-2)))).Error == HermesErrors.InvalidReceipt,
            "Sec 15: a receipt signed by another key, for another PC, or already expired (even in grace) does not open online");
        var accepted = Gate(Ok(good));
        check(accepted.Ok && HermesSession.FromReply(accepted, null, now)?.AccountId == "discord:1",
            "Sec 15: a fresh receipt signed by the embedded key, for this PC, still logs in");
        check(Gate(Ok(good, withToken: false), keep: "antigo").Ok && Gate(Ok(good, withToken: false)).Error == HermesErrors.InvalidReceipt,
            "Sec 15: renewing keeps the stored token; a login without any token is refused");
        var refusal = HermesReply.Parse("{\"ok\":false,\"erro\":\"sem_licenca\",\"mensagem\":\"x\"}");
        var offline = HermesReply.OfflineReply("sem rede");
        check(ReferenceEquals(Gate(refusal), refusal) && ReferenceEquals(Gate(offline), offline),
            "Sec 15: refusals and offline answers pass through unchanged");

        var auth = Fix2Checks.Source("HermesAuth.cs");
        var activate = auth[auth.IndexOf("public static async Task<HermesReply> Activate(", StringComparison.Ordinal)..];
        activate = activate[..activate.IndexOf("public static async Task<HermesReply> Renew(", StringComparison.Ordinal)];
        var renewWithToken = auth[auth.IndexOf("public static async Task<HermesReply> RenewWithToken(", StringComparison.Ordinal)..];
        renewWithToken = renewWithToken[..renewWithToken.IndexOf(';')];
        check(activate.Contains("return SignedOnly(reply, keepToken: null);", StringComparison.Ordinal) &&
              activate.Contains("HermesGate.RequireSignedReceipt(reply, keepToken, SubscriptionKeys.ProductionPublicKey, Pc().Machine, DateTimeOffset.UtcNow)", StringComparison.Ordinal) &&
              renewWithToken.Contains("SignedOnly(await Post(\"/api/hermes/renovar\"", StringComparison.Ordinal),
            "Sec 15: login, renewal, the 6-hour check and the logon task all go through one central signed-receipt check (HermesAuth)");
    }

    // ---------------------------------------------------------------- 16: PDF pelo Edge elevado

    private static void PdfWorkFolderChecks(Action<bool, string> check)
    {
        var pdf = Fix2Checks.Source("PdfExport.cs");
        var save = pdf[pdf.IndexOf("public static async Task<bool> SaveAsync", StringComparison.Ordinal)..];
        check(pdf.Contains("Elevation.IsElevated ? ProtectedFolders.EnsureReportFolder() : Path.GetTempPath()", StringComparison.Ordinal) &&
              pdf.Contains("EnsureUnderAppRoot(ReportFolderName)", StringComparison.Ordinal) && ProtectedFoldersReportName(pdf) == "Relatorio",
            "Sec 16: as administrator the PDF draft (HTML, browser profile, PDF) lives in the protected folder (Administrators/SYSTEM only), never in the user's %TEMP%");
        check(save.Contains("NoFollowDirectory.OpenTrusted(work)", StringComparison.Ordinal) && save.Contains("folder.ReadAllBytes(\"relatorio.pdf\"", StringComparison.Ordinal) &&
              !save.Contains("File.Copy(", StringComparison.Ordinal),
            "Sec 16: the finished PDF is read through the folder handle (no link, junction or hard link followed), not copied by path");
    }

    // ---------------------------------------------------------------- 18: recibo curto (janela de arrependimento)

    private static void ShortReceiptChecks(Action<bool, string> check)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var issued = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var machine = HermesPc.Hash("machine", "3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        string Receipt(DateTimeOffset expires)
        {
            var payload = Encoding.UTF8.GetBytes(SubscriptionReceipt.CanonicalPayload("discord:1", machine, issued, expires));
            var signature = Convert.ToBase64String(key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            return JsonSerializer.Serialize(new
            {
                accountId = "discord:1", machineId = machine,
                issuedAtUtc = issued.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                expiresAtUtc = expires.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                signature,
            });
        }
        SubscriptionDecision Eval(string receipt, DateTimeOffset now, SubscriptionClockState? clock = null) =>
            SubscriptionCheck.Evaluate(receipt, publicKey, now, clock, machineId: machine, expectedAccountId: "discord:1");

        // O site emite 24 h nos 7 dias depois da compra: venceu, acabou (sem os 3 dias de tolerância).
        var shortReceipt = Receipt(issued.AddHours(24));
        var expired = Eval(shortReceipt, issued.AddHours(24).AddMinutes(1));
        check(Eval(shortReceipt, issued.AddHours(24)).Verdict == SubscriptionVerdict.Valid &&
              expired is { Verdict: SubscriptionVerdict.Expired, ShouldRestore: true } && expired.Reason == SubscriptionCheck.ShortReceiptExpired &&
              Eval(shortReceipt, issued.AddDays(3)).Verdict == SubscriptionVerdict.Expired,
            "Sec 18: a 24-hour receipt (refund window) has no 3-day grace: one minute after it ends it is Expired, not InGrace");
        var longReceipt = Receipt(issued.AddDays(7));
        check(Eval(longReceipt, issued.AddDays(9)).Verdict == SubscriptionVerdict.InGrace &&
              Eval(longReceipt, issued.AddDays(10).AddMinutes(1)).Verdict == SubscriptionVerdict.Expired &&
              Eval(Receipt(issued.AddDays(1).AddMinutes(1)), issued.AddDays(2)).Verdict == SubscriptionVerdict.InGrace &&
              Eval(Receipt(issued.AddDays(1)), issued.AddDays(1).AddSeconds(1)).Verdict == SubscriptionVerdict.Expired &&
              SubscriptionCheck.ShortReceiptMaxLength == TimeSpan.FromDays(1) && SubscriptionCheck.GracePeriod == TimeSpan.FromDays(3),
            "Sec 18: receipts longer than 1 day keep the 3-day grace; exactly 1 day or less has none");
        check(!SubscriptionCheck.ShortReceiptExpired.Contains("há mais de 3 dias", StringComparison.Ordinal) &&
              SubscriptionCheck.ShortReceiptExpired.Contains("24 horas", StringComparison.Ordinal),
            "Sec 18: the short-receipt message does not claim the 3-day grace passed");

        var session = new HermesSession { Token = "t", AccountId = "discord:1", ReceiptJson = shortReceipt };
        check(HermesGate.Opens(HermesGate.Check(session, publicKey, machine, issued.AddHours(23))) &&
              !HermesGate.Opens(HermesGate.Check(session, publicKey, machine, issued.AddHours(25))) &&
              !HermesGate.Opens(HermesGate.Check(session, publicKey, machine, issued.AddDays(3))),
            "Sec 18: offline, the stored 24-hour receipt opens the app only until it ends (refund + blocked site no longer gives 3 more days)");

        // Atrasar o relógio do Windows depois de ver o recibo vencido não o "desvence" (a hora vista fica selada).
        var seen = HermesGate.Evaluate(session, publicKey, machine, issued.AddHours(25), clock: null);
        var setBack = HermesGate.Evaluate(session, publicKey, machine, issued.AddHours(2), seen.ClockState);
        check(seen.ClockState is { } state && state.LastSeenUtc == issued.AddHours(25) &&
              setBack.Verdict == SubscriptionVerdict.Expired && setBack.ClockState?.LastSeenUtc == issued.AddHours(25) &&
              HermesGate.Check(session, publicKey, machine, issued.AddHours(2)) == SubscriptionVerdict.Valid &&
              HermesGate.Evaluate(session, publicKey, machine, issued.AddHours(2), seen.ClockState! with { ReceiptHash = "outro" }).Verdict == SubscriptionVerdict.Valid &&
              HermesGate.Evaluate(null, publicKey, machine, issued, null) is { Verdict: SubscriptionVerdict.Missing, ClockState: null },
            "Sec 18: with the sealed last-seen time, setting the Windows clock back does not extend the stored receipt (another receipt's time is ignored)");

        var auth = Fix2Checks.Source("HermesAuth.cs");
        var offline = auth[auth.IndexOf("public static SubscriptionVerdict OfflineVerdict(", StringComparison.Ordinal)..];
        offline = offline[..offline.IndexOf("public static HermesPc Pc()", StringComparison.Ordinal)];
        var runtime = Fix2Checks.Source("RestoreRuntime.cs");
        check(offline.Contains("HermesGate.Evaluate(session,", StringComparison.Ordinal) &&
              offline.Contains("RestoreRuntime.ReadSessionClock()", StringComparison.Ordinal) &&
              offline.Contains("RestoreRuntime.WriteSessionClock(state)", StringComparison.Ordinal) &&
              !offline.Contains("HermesGate.Check(", StringComparison.Ordinal) &&
              runtime.Contains("SessionClockFileName = \"relogio-sessao.bhse\"", StringComparison.Ordinal) &&
              runtime.Contains("ClockFileName = \"relogio-assinatura.bhse\"", StringComparison.Ordinal) &&
              runtime.Contains("Storage().Envelope.Open(SessionClockPurpose,", StringComparison.Ordinal) &&
              runtime.Contains("Storage().Envelope.Seal(SessionClockPurpose,", StringComparison.Ordinal),
            "Sec 18: the offline login (LoginWindow and the 6-hour check) reads and saves the sealed clock in the protected folder, in its own file");

        // Texto novo traduzido nos 5 idiomas, como o resto do app.
        var langDir = Path.Combine(Path.GetDirectoryName(Fix2Checks.SourcePath("ResetExplode.csproj"))!, "Lang");
        var refused = "A resposta do site não confere com este PC. Confira se a data e a hora do Windows estão certas e tente de novo.";
        var invalid = HermesGate.RequireSignedReceipt(HermesReply.Parse("{\"ok\":true,\"token\":\"t\",\"recibo\":{}}"), null, publicKey, machine, issued);
        foreach (var code in new[] { "en", "es", "hi", "ja", "ko" })
        {
            var raw = File.ReadAllText(Path.Combine(langDir, code + ".json"));
            check(Loc.TranslateWith(raw, invalid.Message) is var t1 && t1 != refused && t1.Length > 0 && invalid.Message == refused &&
                  Loc.TranslateWith(raw, SubscriptionCheck.ShortReceiptExpired) is var t2 && t2 != SubscriptionCheck.ShortReceiptExpired && t2.Contains("24"),
                $"Sec 18: the 'site does not match this PC' and short-receipt messages are translated ({code})");
        }
    }

    private static string ProtectedFoldersReportName(string source)
    {
        var match = System.Text.RegularExpressions.Regex.Match(source, "ReportFolderName\\s*=\\s*\"([^\"]+)\"");
        return match.Success ? match.Groups[1].Value : "";
    }
}
