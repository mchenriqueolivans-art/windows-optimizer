# Diário e Restauração — plano de implementação

Data: 23 Nov 2026. Spec: `docs/superpowers/specs/2026-11-22-otimizador-modo-de-jogo-design.md` (REGRA PRINCIPAL e META) e `2026-11-23-catalogo-de-ajustes.md` (regras 1, 2 e 6).

**Objetivo:** na primeira execução o app lê e guarda o valor original de tudo que sabe alterar; cada alteração real passa por um diário único; ao desinstalar ou quando a assinatura vence, um motor desfaz tudo que ainda está como o app deixou e gera um relatório. Nada fica residente: uma tarefa de logon roda, decide e sai.

**Arquitetura:** arquivos puros (sem WPF, sem tocar no Windows) com toda a regra, testados por fakes; o Windows fica atrás de interfaces (`ISystemStateAccessor`, `IRestoreTaskScheduler`, `IRestorerFileSystem`); a composição real mora em `RestoreRuntime.cs` e nunca é chamada pelos testes.

## Restrições

- Trabalhar só em `C:\Users\Henrique\Pictures\teste\NEX-Performance`, ramo `feature/reset-codebase`. Sem git destrutivo, sem push.
- Testes só com pastas temporárias e fakes. Nunca rodar o app, `schtasks`, `powercfg`, `sc`, escrita no Registro, `%ProgramData%` ou `HKLM` a partir de testes.
- Diário no nível do motor (pedido da coordenação): não editar `MainWindow.xaml`, `Theme.xaml`, `MainWindow.Dns.cs`, `MainWindow.Clean.cs`, `MainWindow.OptimizationPage.cs`, `MainWindow.Dash.cs`, `MainWindow.Disks.cs`, `OptimizationPageState.cs`. Em `MainWindow.Workflow.cs` e `MainWindow.xaml.cs`, só as linhas que passam o diário às chamadas.
- Não criar arquivos `GameMode*.cs` nem `ProcessClassifier*.cs`.
- Sem aviso de vencimento dentro do app. Textos em português. Namespace `ResetExplode`.
- Cada etapa: teste falhando primeiro, depois código, `dotnet build ResetExplode.csproj -nologo -v q` e `dotnet run --project NexPerformance.Tests`, commit.

## Onde ficam os dados (produção)

`%ProgramData%\BlackHole\Restauracao\` (`RestoreRuntime.Root`), criada só por processo elevado, dono Administradores, acesso só Administradores e SYSTEM.

| Arquivo | Conteúdo |
|---|---|
| `diario.json` + `diario.copia.json` | Diário de alterações e a cópia de recuperação |
| `arquivo\diario-AAAAMMDD-HHmmss.json` | Diário arquivado depois de uma restauração completa |
| `leitura-inicial.json` + `.copia.json` | Leitura global (valores originais + ficha do PC) |
| `relatorios\restauracao-*.txt` | Relatório de cada restauração |
| `recibo-assinatura.json`, `relogio-assinatura.json` | Recibo assinado e a marca de relógio dele |
| `instalacao.json`, `tarefa.json` | Onde o app está instalado; qual tarefa está registrada |
| `restaurador\` | Cópia dos arquivos executáveis do app, usada pela tarefa de logon |

Por quê: é por máquina (o motor roda elevado e mexe em HKLM, serviços, DNS), fica fora da pasta do app (apagar a pasta não leva o diário junto) e fora do perfil (limpar `%AppData%` não leva junto). A pasta precisa ser só de administradores porque o restaurador roda elevado e obedece ao diário. Valores de `HKEY_CURRENT_USER` são gravados no diário como `HKEY_USERS\<SID>`, para serem o alvo exato.

## Mapa de arquivos

Puros, ligados em `NexPerformance.Tests.csproj`:

| Arquivo | Responsabilidade |
|---|---|
| `DurableFile.cs` | Escrita atômica e durável (temporário + flush + troca) |
| `ChangeJournal.cs` | Modelo (`ChangeKind`, `ChangeValue`, `ChangeTarget`, `ChangeEntry`, `PlannedChange`) e o diário |
| `SystemStateAccessor.cs` | `ISystemStateAccessor` e `CompositeStateAccessor` (roteia por tipo) |
| `MachineBaseline.cs` | Leitura global idempotente |
| `RestoreEngine.cs` | Motor de restauração, resultado e relatório em texto |
| `ChangeRecorder.cs` | Envolve uma alteração: antes → diário → aplica → relê → diário |
| `StateAccessors.cs` | Adaptadores puros: DNS, preferências por jogo, quarentena, tipo de início de serviço |
| `SubscriptionReceipt.cs` | Recibo ECDSA P-256, chave embutida (PLACEHOLDER) e decisão |
| `HeadlessCommands.cs` | `--restore-all`, `--subscription-check`, gatilhos |
| `RestoreTaskPlanner.cs` | Definição exata da tarefa de logon e quando criar/remover |
| `RestorerDeployment.cs` | Cópia do restaurador para fora da pasta do app e detecção de app removido |

Só no app (tocam o Windows; nunca executados por testes): `WindowsStateAccessors.cs` (Registro, plano de energia, leitura de serviço), `SchtasksRestoreTaskScheduler.cs`, `RestoreRuntime.cs` (composição).

Alterados: `WindowsTweaks.cs`, `OptimizationTransaction.cs`, `OptimizationPreparationService.cs`, `NexDnsOptimizationEngine.cs`, `NexCleanQuarantineEngine.cs`, `GamePreferenceRestoreService.cs`, `StartupManager.cs`, `App.xaml.cs`, `MainWindow.Workflow.cs` e `MainWindow.xaml.cs` (linhas mínimas), `NexPerformance.Tests/*`.

## Interfaces públicas

```csharp
// ChangeJournal.cs
public enum ChangeKind { RegistryValue, ServiceStartType, PowerSetting, Dns, StartupItem, FileQuarantine, NonRestorable, Other }
public enum ChangeStatus { Pending, Applied, Restored, Kept, Failed }
public sealed record ChangeValue(bool Exists, string? Data = null, string? DataKind = null)
{ public static ChangeValue Missing { get; } public static ChangeValue Of(string data, string? dataKind = null); public bool SameAs(ChangeValue? other); }
public sealed record ChangeTarget(ChangeKind Kind, string Location, string? Name = null)
{ public string Key { get; } public ChangeTarget ForUser(string? userSid); }
public sealed record ChangeEntry(string ActionId, string Title, ChangeTarget Target, ChangeValue Before,
    ChangeValue? Applied, DateTimeOffset TimestampUtc, ChangeStatus Status, long Sequence = 0, string? Note = null);
public sealed record PlannedChange(string ActionId, string Title, ChangeTarget Target, ChangeValue? KnownBefore = null);
public sealed record ChangeJournalSnapshot(IReadOnlyList<ChangeEntry> Entries, bool RecoveredFromBackup, string? RecoveryNote);
public sealed class ChangeJournal
{
    public ChangeJournal(string directory);
    public ChangeJournalSnapshot Load();                       // principal; se ilegível, a cópia
    public void Append(ChangeEntry entry);
    public void Append(IEnumerable<ChangeEntry> entries);      // um registro por alvo; mantém o PRIMEIRO Before
    public void Update(Func<IReadOnlyList<ChangeEntry>, IEnumerable<ChangeEntry>> mutate);
    public string? Archive(DateTimeOffset now);
}

// SystemStateAccessor.cs
public interface ISystemStateAccessor { ChangeValue Read(ChangeTarget target); void Write(ChangeTarget target, ChangeValue value); }
public sealed class CompositeStateAccessor : ISystemStateAccessor { public CompositeStateAccessor Register(ChangeKind kind, ISystemStateAccessor accessor); }

// MachineBaseline.cs
public sealed record BaselineEntry(string ActionId, string Title, ChangeTarget Target, ChangeValue? Original, string? ReadFailure = null);
public sealed record MachineBaseline(int SchemaVersion, DateTimeOffset CapturedAtUtc, IReadOnlyDictionary<string, string> Machine, IReadOnlyList<BaselineEntry> Entries);
public sealed record MachineBaselineCapture(MachineBaseline Baseline, bool Created, int AddedTargets);
public sealed class MachineBaselineStore
{
    public MachineBaselineStore(string directory);
    public MachineBaseline? Load();
    public MachineBaselineCapture CaptureIfMissing(IEnumerable<PlannedChange> targets, ISystemStateAccessor reader,
        Func<IReadOnlyDictionary<string, string>> machineSummary, DateTimeOffset now, string? userSid = null, ChangeJournalSnapshot? journal = null);
}

// RestoreEngine.cs
public enum RestoreOutcome { Restored, AlreadyOriginal, Kept, Failed, NotRestorable }
public sealed record RestoreItem(ChangeEntry Entry, RestoreOutcome Outcome, string Detail, ChangeValue? Current = null);
public sealed record RestoreResult(DateTimeOffset RanAtUtc, string Reason, IReadOnlyList<RestoreItem> Items,
    bool JournalRecoveredFromBackup, string? JournalFailure, string? ArchivePath) { public bool Succeeded { get; } public string ToReport(); }
public sealed class RestoreEngine
{
    public RestoreEngine(ChangeJournal journal, ISystemStateAccessor accessor, Func<DateTimeOffset>? clock = null);
    public RestoreResult Run(string reason);
}

// ChangeRecorder.cs
public sealed class ChangeRecorder
{
    public static ChangeRecorder? Ambient { get; set; }        // produção: definido por RestoreRuntime; testes: null
    public static ChangeRecorder Disabled { get; }             // nunca registra (uso do próprio motor de restauração)
    public static ChangeRecorder Blocked(string reason);       // recusa qualquer alteração (app sem administrador)
    public ChangeRecorder(ChangeJournal journal, ISystemStateAccessor accessor, Func<DateTimeOffset>? clock = null,
        string? currentUserSid = null, Action? changeRecorded = null);
    public void Run(IReadOnlyList<PlannedChange> changes, Action apply, ISystemStateAccessor? accessor = null);
    public void RecordNonRestorable(string actionId, string title, string summary);
}

// WindowsTweaks.cs
public sealed record TweakTarget(ChangeTarget Target, string BackupKey, string LegacyDataKind);
// Tweak: IReadOnlyList<TweakTarget> Targets; IReadOnlyList<PlannedChange> PlanChanges(AppSettings s);
//        void Apply(bool on, AppSettings s, ChangeRecorder? recorder = null);
// WindowsTweaks.RestoreAll(IEnumerable<Tweak> tweaks, AppSettings s, ChangeRecorder? recorder = null)

// SubscriptionReceipt.cs
public sealed record SubscriptionReceipt(string AccountId, DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc, string Signature);
public enum SubscriptionVerdict { Disabled, Missing, Invalid, Valid, InGrace, Expired }
public sealed record SubscriptionClockState(string ReceiptSignature, DateTimeOffset LastSeenUtc);
public sealed record SubscriptionDecision(SubscriptionVerdict Verdict, string Reason, SubscriptionReceipt? Receipt = null, SubscriptionClockState? ClockState = null)
{ public bool ShouldRestore { get; } }
public static class SubscriptionCheck
{
    public static readonly TimeSpan GracePeriod;               // 3 dias
    public static SubscriptionDecision Evaluate(string? receiptJson, string publicKeyBase64, DateTimeOffset now, SubscriptionClockState? clock = null);
}

// HeadlessCommands.cs
public enum HeadlessCommand { None, RestoreAll, SubscriptionCheck, Invalid }
public enum AppPresence { Present, Removed, Unknown }
public sealed record AutomaticRestoreDecision(bool Restore, string Reason);
public static class RestoreTrigger { public static AutomaticRestoreDecision Decide(SubscriptionDecision subscription, AppPresence presence, bool armed); }
public static class HeadlessCommands
{
    public static HeadlessCommand Parse(IEnumerable<string> arguments);
    public static int Run(HeadlessCommand command, HeadlessEnvironment environment);   // 0 = ok, 1 = falhou
}

// RestoreTaskPlanner.cs
public sealed record RestoreTaskDefinition(string Name, string Command, string Arguments, string UserSid) { public string ToXml(); public string Fingerprint { get; } }
public interface IRestoreTaskScheduler { void Register(RestoreTaskDefinition definition); void Remove(string taskName); }
public enum RestoreTaskAction { None, Register, Remove }
public static class RestoreTaskPlanner
{
    public static RestoreTaskDefinition Define(string restorerExecutablePath, string userSid);
    public static RestoreTaskAction AfterChange(int restorableEntries, string? registeredFingerprint, RestoreTaskDefinition desired);
    public static RestoreTaskAction AfterRestore(RestoreResult result, string? registeredFingerprint);
}

// RestorerDeployment.cs
public interface IRestorerFileSystem { /* FileExists, DirectoryExists, ListFiles, CopyFile, DeleteFile, ReadText, WriteText, EnsureDirectory */ }
public static class RestorerDeployment
{
    public static RestorerDeploymentResult Deploy(IRestorerFileSystem files, string appDirectory, string appExecutableName, string restoreRoot);
    public static AppPresence DetectAppPresence(IRestorerFileSystem files, string restoreRoot);
}
```

## Regras de decisão

- **Diário:** um registro por alvo. Reaplicar atualiza o valor aplicado e mantém o primeiro "antes". Se depois de uma ação o valor atual é igual ao "antes", o registro sai (nada a desfazer). Entrada `NonRestorable` é só informativa.
- **Restauração (do mais novo para o mais antigo):** atual = antes → já original; atual = aplicado (ou registro interrompido) → grava o antes e relê; atual diferente dos dois → mantido, "alterado fora do aplicativo"; exceção → falhou e segue. Sem falhas, o diário vai para `arquivo\`.
- **Assinatura:** chave PLACEHOLDER → inativo; recibo ausente ou inválido → não restaura e explica; válido → nada; vencido há menos de 3 dias → nada; vencido além disso → restaura. Relógio: vale o maior entre agora, a emissão do recibo e a última hora vista para aquele recibo.
- **Gatilhos da tarefa de logon:** app removido (marcador aponta para um executável que sumiu, com a unidade presente) ou assinatura vencida. Enquanto a chave for PLACEHOLDER nenhum gatilho automático dispara; só `--restore-all` explícito restaura.
- **Tarefa:** deve existir a partir da primeira alteração restaurável; é removida depois de uma restauração completa.

## Testes (em `NexPerformance.Tests`, um arquivo por unidade)

1. `ChangeJournalTests`: ida e volta; primeiro "antes" preservado; "antes" ausente; sem alteração líquida remove; arquivo principal corrompido cai na cópia; os dois corrompidos falham sem sobrescrever; sem temporários sobrando; tamanho limitado ao número de alvos; arquivar.
2. `BaselineTests`: captura de todos os alvos do catálogo; todo ajuste declara alvos; segunda execução não sobrescreve; novo alvo é acrescentado; backup legado e diário têm prioridade; leitura que falha fica registrada; cópia de recuperação.
3. `RestoreEngineTests`: restaura e confere; alterado fora; "antes" ausente apaga; falha parcial não para o resto; execução dupla; interrupção no meio converge; diário corrompido usa a cópia; serviço e política do Windows Update; não restaurável; relatório.
4. `ChangeRecorderTests` e fiação: ajuste, transação com rollback, preparação, DNS, quarentena, preferências por jogo; diário gravado antes da mutação; falha do diário impede a alteração.
5. `HeadlessTests`: argumentos, códigos de saída, instância única, nada automático sem gatilho.
6. `SubscriptionTests`: válido, vencido, tolerância, adulterado, chave errada, relógio atrasado, ausente, malformado, PLACEHOLDER inerte.
7. `RestoreTaskTests`: XML da tarefa, quando registrar/remover, cópia do restaurador em pasta temporária, app removido.

## Fora do escopo

Interface de qualquer parte disto, painel da conta, botão Desinstalar, instalador, servidor de licenças, pagamento, aviso de vencimento, novos ajustes do catálogo, um restaurador pequeno e separado do app.

## Segurança (acréscimo de 23 Nov 2026 — prioridade do dono)

O restaurador roda como administrador e obedece ao diário; o diário não pode virar porta de entrada.

- **Pasta** (`RestoreStorage`, `RestoreFolderSecurity.Definition`): dono Administradores, herança cortada, regras antigas apagadas, só Administradores e SYSTEM com controle total; usuários comuns sem acesso. A ACL é aplicada antes de ler a chave ou qualquer arquivo; o real é `WindowsFolderAclApplier` (só no app).
- **Chave da máquina** (`IMachineSecretStore`): 32 bytes; no app `DpapiMachineSecretStore` (DPAPI `LocalMachine` + entropia, `chave-maquina.bin`, dono conferido). Chave ilegível = não confiável.
- **Selo** (`SecureEnvelope`): `"BHSE" | versão | nonce 12 | etiqueta 16 | AES-256-GCM | HMAC-SHA256`; chaves por HKDF; finalidade do arquivo nos dados associados e no HMAC (diário, arquivado, leitura inicial, relógio da assinatura não se trocam). Nonce aleatório por gravação.
- **Não confiável** (sem selo, adulterado, outra chave, versão desconhecida): nunca reaplicado; cópia em `suspeitos\`; a cópia de recuperação é usada se for autêntica; sem nenhuma autêntica, nada é alterado.
- **Lista permitida** (`RestoreAllowList`, `IRestoreTargetPolicy` obrigatório no `RestoreEngine`): só alvos do catálogo/ajustes e padrões estreitos (interfaces TCP, placas, jogos, inicialização, quarentena do app), com o formato do valor conferido. Fora dela: `Rejected`, nada gravado, aparece no relatório, diário não é arquivado.
- **Restaurador**: cópia do app em `restaurador\` dentro da pasta protegida (usuário comum não troca o executável que a tarefa roda elevado).

## Andamento

Feito: diário, leitura inicial com o catálogo inteiro (`CatalogTargets`), motor, fiação (ajustes via Write/Restore/RestoreState, transação, preparação, DNS, quarentena, preferências por jogo, inicialização, plano da sessão de jogo), selo + ACL + lista permitida, recibo, comandos sem janela, tarefa, cópia do restaurador, composição (`RestoreRuntime`, `WindowsStateAccessors`, `WindowsRestoreSecurity`).

Lacunas conhecidas: atalho removido da pasta Inicializar (arquivo movido; só o estado StartupApproved vai ao diário); `-duplicatescheme` do Alto desempenho; leitores/gravadores de BCD, pagefile, recurso do Windows e tarefa agendada (não há ação que os altere ainda; a leitura inicial registra a falha e refaz); `RecordNonRestorable` pronto, mas ainda não há ação que apague temporários ou instale runtimes. Nada disso foi executado contra o Windows real.
