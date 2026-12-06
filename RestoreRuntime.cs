using System.IO;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Composição real do diário e da restauração (só no aplicativo; nunca chamada pelos testes).
/// Pasta: <c>%ProgramData%\BlackHole\Restauracao</c> — por máquina (o restaurador mexe em HKLM, serviços e DNS),
/// fora da pasta do app (apagar o app não leva o diário) e fora do perfil (limpar %AppData% também não).
/// </summary>
public static class RestoreRuntime
{
    public const string TaskStateFileName = "tarefa.json";
    public const string ReceiptFileName = "recibo-assinatura.json";
    public const string ClockFileName = "relogio-assinatura.bhse";
    public const string ClockPurpose = "relogio-assinatura";
    private const string RestorerMutexName = @"Global\BlackHole.Restaurador";

    /// <summary>
    /// <c>%ProgramData%\BlackHole\Restauracao</c>, ou a mesma pasta sob a raiz alternativa gravada em HKLM quando uma
    /// BlackHole plantada não pôde ser renomeada (auditoria R10). O restaurador (SYSTEM) lê o mesmo valor.
    /// </summary>
    public static string Root
    {
        get
        {
            ProtectedFolders.RootStore ??= new HklmAlternateRootStore();
            return Path.Combine(ProtectedFolders.AppRoot, ProtectedFolders.RestoreFolderName);
        }
    }

    public static string QuarantineRoot { get; } = Path.Combine(AppSettings.Folder, "quarantine", "clean");

    private static readonly object Gate = new();
    private static RestoreStorage? _storage;
    private static bool _armedThisSession;

    private sealed record TaskState(string Fingerprint, string Command);

    /// <summary>
    /// Abertura normal do app. Elevado: prepara a pasta protegida, liga o diário a todos os motores e faz a
    /// leitura inicial em segundo plano (só acrescenta o que falta). Sem administrador: toda alteração é recusada.
    /// Modo de teste: nada muda (o modo de teste não altera o Windows).
    /// </summary>
    public static void InitializeForApp(bool elevated, bool testMode)
    {
        // M1: a partir daqui um motor sem diário recusa gravar; no modo de teste nada é gravado (nem para desfazer).
        RuntimeGuards.MarkAppStarted();
        if (testMode)
        {
            RuntimeGuards.TestMode = true;
            ChangeRecorder.Ambient = ChangeRecorder.Blocked(RuntimeGuards.TestModeMessage);
            return;
        }
        if (!elevated)
        {
            ChangeRecorder.Ambient = ChangeRecorder.Blocked("Abra o Hermes Optimizer como administrador; nada foi alterado.");
            return;
        }
        try
        {
            var storage = Storage();
            var accessor = WindowsStateAccessors.Create(new WindowsNexDnsBackend());
            var userSid = WindowsIdentity.GetCurrent().User?.Value;
            var journal = storage.Journal();
            ChangeRecorder.Ambient = new ChangeRecorder(journal, accessor, currentUserSid: userSid, changeRecorded: () => EnsureRestoreArmed(userSid));
            _ = Task.Run(() => CaptureBaseline(storage, accessor, journal, userSid));
        }
        catch (Exception ex)
        {
            ChangeRecorder.Ambient = ChangeRecorder.Blocked(
                "O diário de alterações não pôde ser preparado; nada será alterado até isso ser resolvido. " + ex.Message);
        }
    }

    /// <summary><c>--restore-all</c> e <c>--subscription-check</c>, sem janela.</summary>
    public static int RunHeadless(HeadlessCommand command, bool elevated)
    {
        var environment = new HeadlessEnvironment
        {
            IsElevated = elevated,
            TryAcquireSingleInstance = AcquireRestorerLock,
            RunRestore = reason => Engine().Run(reason),
            CheckSubscription = CheckSubscriptionOnline,
            DetectAppPresence = () => RestorerDeployment.DetectAppPresence(new LocalRestorerFileSystem(), Root),
            Armed = !SubscriptionKeys.IsPlaceholder(SubscriptionKeys.ProductionPublicKey),
            AfterRestore = AfterRestore,
            // App apagado e tudo restaurado: o restaurador tira a tarefa, a entrada de desinstalação e a própria pasta.
            FinishUninstall = () => SetupRuntime.Run(AppGoneCleanup.Command, new RestoreAllAdapter()),
            InstalledCopyExists = () => File.Exists(SetupRuntime.DefaultLayout().InstalledExecutable),
            Log = Log,
        };
        return HeadlessCommands.Run(command, environment);
    }

    /// <summary>Onde a restauração vive, para o desinstalador: pasta de dados, cópia do restaurador e tarefa de logon.</summary>
    public static RecoveryFootprint Footprint()
    {
        var dataRoot = Path.GetDirectoryName(Root) ?? Root;
        var restorerDirectory = Path.Combine(Root, RestoreStorage.RestorerFolderName);
        var registered = ReadTaskState()?.Command;
        var restorer = registered is not null && SetupPaths.IsLocalAbsolute(registered) && SetupPaths.IsSameOrInside(registered, restorerDirectory)
            ? registered
            : Path.Combine(restorerDirectory, SetupPaths.CoreExecutableName); // R5: o restaurador é uma cópia do núcleo
        return new RecoveryFootprint(dataRoot, restorer, new[] { RestoreTaskPlanner.TaskName });
    }

    /// <summary>
    /// Restauração pedida pelo app ("Desfazer otimização" e o desinstalador): mesma trava, mesmo motor e mesmo
    /// relatório do restaurador da tarefa de logon. Nulo quando outra restauração já está rodando.
    /// </summary>
    public static RestoreResult? RestoreAll(string reason)
    {
        using var instance = AcquireRestorerLock();
        if (instance is null) return null;
        var result = Engine().Run(reason);
        // O relatório e a tarefa são consequência: se falharem, a restauração já feita continua valendo.
        try { AfterRestore(result); }
        catch (Exception ex) { Log("Depois da restauração (relatório/tarefa): " + ex.Message); }
        return result;
    }

    /// <summary>
    /// "Religar": só os serviços e as políticas do Windows Update. Nunca remove a tarefa de logon. Devolve as duas
    /// metades juntas (auditoria R7) para a conta mostrar o que mudou, o que falhou e as políticas de outros programas.
    /// </summary>
    public static ReligarResult? RestoreWindowsUpdate()
    {
        using var instance = AcquireRestorerLock();
        if (instance is null) return null;
        var result = Engine().Run("Religar o Windows Update (pedido na conta).", WindowsUpdateRestoreScope.Matches);
        // Depois de devolver o que o app mudou, volta aos padrões do Windows (serviços, pausas, políticas do app).
        WindowsUpdateReenableResult? reenable = null;
        string? problem = null;
        if (ChangeRecorder.Ambient is not { IsEnabled: true } recorder)
            problem = "o diário de alterações não está disponível (abra o Hermes Optimizer como administrador).";
        else
        {
            try { reenable = WindowsUpdateReenable.Run(WindowsStateAccessors.Create(new WindowsNexDnsBackend()), recorder, WindowsRegistryListing.ValueNames); }
            catch (Exception ex)
            {
                problem = ex.Message;
                Log("Religar (padrões do Windows): " + ex.Message);
            }
        }
        try { if (result.Items.Count > 0) Storage().WriteReport(result); }
        catch (Exception ex) { Log("Relatório do Religar não gravado: " + ex.Message); }
        return new ReligarResult(result, reenable, problem);
    }

    /// <summary>Registros do diário para o relatório do PC. Diário ilegível ou sem acesso: lista vazia.</summary>
    public static IReadOnlyList<ChangeEntry> JournalEntries()
    {
        try { return Storage().Journal().Load().Entries; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            return Array.Empty<ChangeEntry>();
        }
    }

    private static RestoreEngine Engine() =>
        new(Storage().Journal(), WindowsStateAccessors.Create(new WindowsNexDnsBackend()), null, RestoreAllowList.ForApp(QuarantineRoot));

    /// <summary>O armazenamento protegido do app (o mesmo para a leitura inicial e as alterações).</summary>
    public static RestoreStorage OpenStorage() => Storage();

    private static RestoreStorage Storage()
    {
        lock (Gate)
        {
            if (_storage is not null) return _storage;
            var acl = new WindowsFolderAclApplier();
            // A pasta (e a BlackHole acima dela) nasce protegida; uma plantada antes é renomeada para o lado ou, se
            // estiver presa, dá lugar a uma raiz alternativa (R10). Depois do Ensure não há segunda passada de ACL
            // pelos caminhos dos filhos (R11): o Ensure já conferiu dono e redirecionamentos de tudo o que está dentro.
            ProtectedFolders.RootStore ??= new HklmAlternateRootStore();
            var ensured = Path.GetFullPath(ProtectedFolders.EnsureRestoreRoot());
            return _storage = RestoreStorage.Open(ensured, acl, root => new DpapiMachineSecretStore(root, acl),
                ensureFolder: root =>
                {
                    if (!string.Equals(root, ensured, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(root, Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("A pasta de restauração não é a esperada; nada foi gravado.");
                });
        }
    }

    private static void CaptureBaseline(RestoreStorage storage, ISystemStateAccessor accessor, ChangeJournal journal, string? userSid)
    {
        try
        {
            var store = storage.Baseline();
            var firstRun = store.Load() is null;
            var activeScheme = accessor.Read(WindowsTweaks.ActivePowerSchemeTarget).Data;
            var machine = CatalogTargets.ForMachine(
                SubKeys(CatalogTargets.TcpipInterfaces),
                firstRun ? DnsAdapters() : Array.Empty<string>(),
                SubKeys(CatalogTargets.DisplayClass, key => (key.GetValue("ProviderName") as string ?? "").Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                                                            (key.GetValue("ProviderName") as string ?? "").Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase)),
                SubKeys(CatalogTargets.NetworkClass, key => key.GetValue("NetCfgInstanceId") is string));
            var targets = CatalogTargets.ForBaseline(WindowsTweaks.KnownTargets(AppSettings.Load()), activeScheme, machine);
            store.CaptureIfMissing(targets, accessor, MachineSummary, DateTimeOffset.UtcNow, userSid, journal.Load());
        }
        catch (Exception ex)
        {
            Log("Leitura inicial não concluída (será refeita na próxima abertura): " + ex.Message);
        }
    }

    private static IReadOnlyDictionary<string, string> MachineSummary()
    {
        var summary = new Dictionary<string, string>
        {
            ["Windows"] = Environment.OSVersion.VersionString,
            ["Processadores lógicos"] = Environment.ProcessorCount.ToString(),
            ["64 bits"] = Environment.Is64BitOperatingSystem ? "sim" : "não",
        };
        try
        {
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (cpu?.GetValue("ProcessorNameString") is string name) summary["Processador"] = name.Trim();
            using var version = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (version?.GetValue("DisplayVersion") is string display) summary["Versão do Windows"] = display;
            if (version?.GetValue("CurrentBuild") is string build) summary["Build"] = build;
        }
        catch (Exception) { }
        return summary;
    }

    private static string[] SubKeys(string location, Func<RegistryKey, bool>? keep = null)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(location["HKEY_LOCAL_MACHINE\\".Length..]);
            if (key is null) return Array.Empty<string>();
            return key.GetSubKeyNames().Where(name =>
            {
                if (keep is null) return true;
                try
                {
                    using var child = key.OpenSubKey(name);
                    return child is not null && keep(child);
                }
                catch (Exception) { return false; }
            }).ToArray();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private static string[] DnsAdapters()
    {
        try { return new WindowsNexDnsBackend().CaptureIpv4Adapters().Select(adapter => adapter.InterfaceAlias).ToArray(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    /// <summary>Depois da primeira alteração restaurável: copia o restaurador e registra a tarefa de logon.</summary>
    private static void EnsureRestoreArmed(string? userSid)
    {
        lock (Gate)
        {
            if (_armedThisSession || userSid is null) return;
            var storage = Storage();
            var restorable = storage.Journal().Load().Entries.Count(entry => entry.Target.Kind != ChangeKind.NonRestorable);
            var appDirectory = AppContext.BaseDirectory;
            var executable = Path.GetFileName(Environment.ProcessPath ?? "ResetExplode.exe");
            var restorer = RestorerDeployment.IsRunningFromRestorer(appDirectory, Root)
                ? Path.Combine(storage.RestorerDirectory, executable)
                : RestorerDeployment.Deploy(new LocalRestorerFileSystem(), appDirectory, executable, Root, DateTimeOffset.UtcNow,
                    PublishedCompanionHashes(), StartupReferences()).RestorerExecutable;
            var definition = RestoreTaskPlanner.Define(restorer, userSid);
            if (RestoreTaskPlanner.AfterChange(restorable, ReadTaskState()?.Fingerprint, definition) == RestoreTaskAction.Register)
            {
                new SchtasksRestoreTaskScheduler(Root).Register(definition);
                DurableFile.WriteAllText(Path.Combine(Root, TaskStateFileName),
                    JsonSerializer.Serialize(new TaskState(definition.Fingerprint, definition.Command)));
            }
            _armedThisSession = true;
        }
    }

    /// <summary>
    /// Hashes embutidos na publicação. Exe de arquivo único sem eles (publicação quebrada) não copia nada: sem
    /// conferência, uma DLL de Downloads iria para a pasta que roda como administrador.
    /// </summary>
    private static IReadOnlyDictionary<string, string>? PublishedCompanionHashes()
    {
        var hashes = CompanionManifest.Embedded;
        var singleFile = string.IsNullOrEmpty(typeof(RestoreRuntime).Assembly.Location);
        if (singleFile && hashes.Count == 0)
            throw new InvalidOperationException("Esta versão não traz os hashes das DLLs que acompanham o exe; o restaurador não foi copiado.");
        return hashes.Count > 0 ? hashes : null;
    }

    /// <summary>
    /// Auditoria R4: hashes do exe e das DLLs tirados na abertura, por handles que travam os arquivos até o app sair
    /// (<see cref="RestorerReferences"/>). Publicação de arquivo único sem eles não copia nada. Build de
    /// desenvolvimento (várias DLLs): nulo, a pasta inteira é copiada com o hash lido na hora.
    /// </summary>
    private static IReadOnlyDictionary<string, string>? StartupReferences()
    {
        var singleFile = string.IsNullOrEmpty(typeof(RestoreRuntime).Assembly.Location);
        if (!singleFile) return null;
        return RestorerReferences.Current?.Hashes
               ?? throw new InvalidOperationException("Os arquivos do app não foram conferidos na abertura; o restaurador não foi copiado.");
    }

    private static void AfterRestore(RestoreResult result)
    {
        var storage = Storage();
        storage.WriteReport(result);
        if (RestoreTaskPlanner.AfterRestore(result, ReadTaskState()?.Fingerprint) != RestoreTaskAction.Remove) return;
        new SchtasksRestoreTaskScheduler(Root).Remove(RestoreTaskPlanner.TaskName);
        File.Delete(Path.Combine(Root, TaskStateFileName));
        // "Desfazer otimização" com o app aberto: a próxima alteração volta a registrar a tarefa.
        lock (Gate) _armedThisSession = false;
    }

    private static TaskState? ReadTaskState()
    {
        try
        {
            var path = Path.Combine(Root, TaskStateFileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<TaskState>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Para o login da conta (quando houver servidor): registra, selada na pasta protegida, a conta deste PC. Só o
    /// app elevado grava; a tarefa de logon compara o recibo com ela (R14).
    /// </summary>
    public static void BindSubscriptionAccount(string accountId)
    {
        var storage = Storage();
        DurableFile.WriteAllBytes(Path.Combine(Root, SubscriptionAccountBinding.FileName), SubscriptionAccountBinding.Seal(storage.Envelope, accountId));
    }

    public const string LoginFileName = "login-hermes.bhse";
    private const string LoginPurpose = "login-hermes";

    /// <summary>
    /// Login do Hermes (3 Dez 2026): o app elevado copia o recibo do site para a pasta protegida e guarda o token
    /// selado ao lado, para a tarefa de logon renovar sozinha (ela roda fora do perfil, sem a sessão do usuário).
    /// </summary>
    public static void StoreReceipt(string receiptJson, string token)
    {
        var storage = Storage();
        DurableFile.WriteAllText(Path.Combine(Root, ReceiptFileName), receiptJson);
        if (token.Length > 0) DurableFile.WriteAllBytes(Path.Combine(Root, LoginFileName), storage.Envelope.Seal(LoginPurpose, token));
    }

    /// <summary>
    /// Item 18: maior hora já vista para o recibo da sessão (login sem internet), selada na pasta protegida. Arquivo
    /// próprio, separado do <see cref="ClockFileName"/> da tarefa de logon: uma sessão antiga posta de volta no perfil
    /// grava aqui com o hash dela e nunca apaga a hora guardada para o recibo da pasta protegida.
    /// </summary>
    public const string SessionClockFileName = "relogio-sessao.bhse";
    private const string SessionClockPurpose = "relogio-sessao";

    /// <summary>Falha ao ler (arquivo ausente, estragado ou pasta indisponível): sem hora guardada, como antes.</summary>
    public static SubscriptionClockState? ReadSessionClock()
    {
        try
        {
            var path = Path.Combine(Root, SessionClockFileName);
            return File.Exists(path)
                ? JsonSerializer.Deserialize<SubscriptionClockState>(Storage().Envelope.Open(SessionClockPurpose, File.ReadAllBytes(path)))
                : null;
        }
        catch (Exception) { return null; }
    }

    public static void WriteSessionClock(SubscriptionClockState state)
    {
        try { DurableFile.WriteAllBytes(Path.Combine(Root, SessionClockFileName), Storage().Envelope.Seal(SessionClockPurpose, JsonSerializer.Serialize(state))); }
        catch (Exception) { /* pasta protegida indisponível: o login vale mesmo assim; a próxima conferência tenta de novo */ }
    }

    private static string? StoredLoginToken()
    {
        try
        {
            var path = Path.Combine(Root, LoginFileName);
            return File.Exists(path) ? Storage().Envelope.Open(LoginPurpose, File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UntrustedDataException) { return null; }
    }

    /// <summary>
    /// A tarefa de logon só restaura o PC quando o SITE confirma que a licença acabou: renova o recibo com o token
    /// guardado; licença ativa = recibo novo; "sem licença" = vale o recibo guardado (vence e restaura); sem internet,
    /// site fora, login encerrado ou outro PC = nada é decidido (nunca restaura por falta de conexão).
    /// </summary>
    private static SubscriptionDecision CheckSubscriptionOnline()
    {
        var token = StoredLoginToken();
        if (token is null) return CheckSubscription();
        HermesReply reply;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            reply = HermesAuth.RenewWithToken(token, cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex) { reply = HermesReply.OfflineReply(ex.Message); }
        if (reply.Ok && reply.Receipt is { } receipt)
        {
            try { StoreReceipt(receipt.GetRawText(), ""); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return CheckSubscription();
        }
        if (reply.Error == HermesErrors.NoLicense) return CheckSubscription();
        return new SubscriptionDecision(SubscriptionVerdict.Missing, "O site não confirmou a licença (" + reply.Error + "); nada foi restaurado.");
    }

    /// <summary>MachineId deste PC (MachineGuid): amarra a ativação e aparece na tela de ativação.</summary>
    public static string MachineFingerprint() => MachineId();

    /// <summary>Verdadeiro quando o app já confere recibo de verdade (chave pública real). Com a provisória, só o modo teste abre.</summary>
    public static bool VerificationEnabled => !SubscriptionKeys.IsPlaceholder(SubscriptionKeys.ProductionPublicKey);

    private static string TestActivationPath => Path.Combine(Root, TestActivation.FileName);

    private static bool TestActivated()
    {
        try
        {
            var path = TestActivationPath;
            return File.Exists(path) && TestActivation.IsActivated(Storage().Envelope, File.ReadAllBytes(path), MachineId());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UntrustedDataException) { return false; }
    }

    /// <summary>Como o app está liberado agora: recibo pago, modo teste, ou travado. Usado no boot para decidir a tela.</summary>
    public static ActivationStatus CurrentActivation()
    {
        SubscriptionVerdict verdict;
        try { verdict = CheckSubscription().Verdict; }
        catch (Exception) { verdict = SubscriptionVerdict.Missing; }
        // Com a chave real a liberação de teste não vale mais (só o recibo do site abre).
        return LicenseGate.Decide(verdict, !VerificationEnabled && TestActivated());
    }

    /// <summary>Grava a liberação de teste ("pagamento fake"), presa a este PC. Só abre o app enquanto não há chave real.</summary>
    public static void ActivateTest() =>
        DurableFile.WriteAllBytes(TestActivationPath, TestActivation.Seal(Storage().Envelope, MachineId()));

    /// <summary>Apaga a liberação de teste (para voltar a ver a tela de ativação).</summary>
    public static void ClearTestActivation()
    {
        try { var p = TestActivationPath; if (File.Exists(p)) File.Delete(p); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static SubscriptionDecision CheckSubscription()
    {
        var storage = Storage();
        var receiptPath = Path.Combine(Root, ReceiptFileName);
        var clockPath = Path.Combine(Root, ClockFileName);
        SubscriptionClockState? clock = null;
        try
        {
            if (File.Exists(clockPath))
                clock = JsonSerializer.Deserialize<SubscriptionClockState>(storage.Envelope.Open(ClockPurpose, File.ReadAllBytes(clockPath)));
        }
        catch (Exception ex) when (ex is UntrustedDataException or JsonException or IOException) { clock = null; }

        // Auditoria R14: o recibo precisa ser da conta registrada neste PC (selada na pasta protegida).
        string? boundAccount = null;
        var accountPath = Path.Combine(Root, SubscriptionAccountBinding.FileName);
        try { if (File.Exists(accountPath)) boundAccount = SubscriptionAccountBinding.Open(storage.Envelope, File.ReadAllBytes(accountPath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { boundAccount = null; }
        var decision = SubscriptionCheck.Evaluate(File.Exists(receiptPath) ? File.ReadAllText(receiptPath) : null,
            SubscriptionKeys.ProductionPublicKey, DateTimeOffset.UtcNow, clock, machineId: HermesPc.Hash("machine", MachineId()),
            expectedAccountId: SubscriptionAccountBinding.ExpectedAccount(boundAccount));
        if (decision.ClockState is { } state)
            DurableFile.WriteAllBytes(clockPath, storage.Envelope.Seal(ClockPurpose, JsonSerializer.Serialize(state)));
        return decision;
    }

    /// <summary>
    /// Id do PC para o recibo (M3): MachineGuid do Windows (HKLM, igual para todas as contas e para o SYSTEM).
    /// Sem ele, um id que nunca confere: recibo nenhum é aceito e nada é restaurado pela assinatura.
    /// </summary>
    private static string MachineId()
    {
        try
        {
            using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            if (key?.GetValue("MachineGuid") is string guid && Guid.TryParse(guid, out var parsed)) return parsed.ToString("D");
        }
        catch (Exception) { }
        return "maquina-desconhecida-" + Guid.NewGuid().ToString("N");
    }

    private static IDisposable? AcquireRestorerLock()
    {
        var mutex = new Mutex(false, RestorerMutexName);
        try
        {
            if (!mutex.WaitOne(0))
            {
                mutex.Dispose();
                return null;
            }
        }
        catch (AbandonedMutexException) { }
        return new MutexRelease(mutex);
    }

    private sealed class MutexRelease(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
            mutex.Dispose();
        }
    }

    private static void Log(string line)
    {
        try
        {
            var path = Path.Combine(Root, RestoreStorage.ReportsFolderName, "restaurador.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + "Z " + line + Environment.NewLine);
        }
        catch (Exception) { }
    }
}
