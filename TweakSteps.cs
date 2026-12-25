using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResetExplode;

/// <summary>O que o app sabe do PC antes de rodar os botões 1 e 2 (lido sem alterar nada).</summary>
public sealed record MachineProfile
{
    // A ausência de confirmação sempre preserva os aplicativos.
    public bool EdgeInstalled { get; init; }
    public bool AmdSurveyVerified { get; init; }
    public bool IntelAgentVerified { get; init; }
    public bool CoworkVerified { get; init; }
    public bool AppleTaskVerified { get; init; }
    public bool HasSsd { get; init; }
    public bool SteamInstalled { get; init; }
    public bool HasBattery { get; init; }
    /// <summary>"NVIDIA", "AMD", "Intel".</summary>
    public IReadOnlyList<string> GpuVendors { get; init; } = Array.Empty<string>();
    public int WindowsBuild { get; init; }
    /// <summary>Proteção do Sistema ligada no disco do sistema; nulo quando não deu para saber.</summary>
    public bool? SystemProtectionOn { get; init; }
    public bool HagsSupported { get; init; }
    /// <summary>BitLocker protegendo o disco do sistema; nulo quando não deu para saber (o BCD não é tocado).</summary>
    public bool? BitLockerOn { get; init; }
    public long RamBytes { get; init; }
    public int LogicalProcessors { get; init; }
    public string SystemDrive { get; init; } = "C:";
    public long SystemDriveTotalBytes { get; init; }
    public long SystemDriveFreeBytes { get; init; }
    /// <summary>Tamanho já ocupado pelo arquivo de paginação no disco do sistema.</summary>
    public long SystemPagefileAllocatedBytes { get; init; }
    public string? ActivePowerScheme { get; init; }
    public bool HighPerformanceSchemeExists { get; init; }
    /// <summary>Plano "Desempenho máximo" já destravado (desktop o ativa; se faltar, é criado).</summary>
    public bool UltimatePerformanceSchemeExists { get; init; }
    /// <summary>Interfaces de rede ativas (GUID com chaves), para os valores TCP por interface.</summary>
    public IReadOnlyList<string> ActiveInterfaceGuids { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DnsAdapters { get; init; } = Array.Empty<string>();
    /// <summary>Subchaves (0000, 0001...) das placas de vídeo AMD.</summary>
    public IReadOnlyList<string> AmdDisplayIndexes { get; init; } = Array.Empty<string>();
    /// <summary>Subchaves das placas de rede físicas.</summary>
    public IReadOnlyList<string> PhysicalNetworkIndexes { get; init; } = Array.Empty<string>();
    /// <summary>Das placas acima, as que estão com Wake-on-LAN ligado (não recebem o ajuste de energia).</summary>
    public IReadOnlyList<string> WakeOnLanNetworkIndexes { get; init; } = Array.Empty<string>();
    /// <summary>Executáveis (só o nome) dos jogos instalados encontrados.</summary>
    public IReadOnlyList<string> GameExecutables { get; init; } = Array.Empty<string>();
    /// <summary>Caminho completo dos mesmos executáveis (o "pacote" de cada jogo), para as preferências gráficas por jogo.</summary>
    public IReadOnlyList<string> GamePaths { get; init; } = Array.Empty<string>();

    /// <summary>Tempo de VALORANT lido dos logs do jogo (15 Dez 2026); nulo = sem logs ou não lido.</summary>
    public ValorantPlay? Valorant { get; init; }

    /// <summary>Nome do processador (ProcessorNameString), ex.: "AMD Ryzen 9 7950X3D 16-Core Processor"; nulo = não lido.</summary>
    public string? CpuName { get; init; }

    public bool IsDesktop => !HasBattery;

    /// <summary>Nomes das placas de vídeo (DXGI), para saber se o PC só tem vídeo integrado.</summary>
    public IReadOnlyList<string> GpuNames { get; init; } = Array.Empty<string>();
    /// <summary>Só vídeo integrado: o HIDRA aplica a versão leve (<see cref="IntegratedGraphics"/>).</summary>
    public bool IntegratedGraphicsOnly => IntegratedGraphics.Only(GpuNames);

    /// <summary>
    /// Ryzen X3D com dois CCDs (7900X3D, 7950X3D, 9900X3D, 9950X3D): o driver da AMD estaciona os núcleos do CCD sem o
    /// cache extra para o jogo rodar no CCD com 3D V-Cache. Forçar "núcleos sempre acordados" atrapalharia isso.
    /// </summary>
    public bool ParksCoresForCache => CpuName is { } name &&
        System.Text.RegularExpressions.Regex.IsMatch(name, @"(?<!\d)(7900|7950|9900|9950)X3D", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    public bool HasGpu(string vendor) => GpuVendors.Contains(vendor, StringComparer.OrdinalIgnoreCase);
}

public enum ItemOutcomeKind { Applied, AlreadySet, Skipped, Failed }

public sealed record AppliedValue(ChangeTarget Target, ChangeValue Value);

/// <summary>Resultado de um item: aplicado, já estava, pulado (com motivo) ou falhou (com motivo).</summary>
public sealed record ItemOutcome(string StepId, string ItemId, string Title, ItemOutcomeKind Kind, string Detail)
{
    public bool CanRetry { get; init; }
    public int Retries { get; init; }
    public IReadOnlyList<AppliedValue> AppliedValues { get; init; } = Array.Empty<AppliedValue>();

    public string Label => Kind switch
    {
        ItemOutcomeKind.Applied => "aplicado",
        ItemOutcomeKind.AlreadySet => "já estava",
        ItemOutcomeKind.Skipped => "pulado",
        _ => "falhou",
    };
}

/// <summary>O diário recusou o registro antes de qualquer alteração: a execução para e o que já mudou é desfeito.</summary>
public sealed class JournalUnavailableException : InvalidOperationException
{
    public JournalUnavailableException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>O que um item quer gravar, ou o motivo de não gravar nada.</summary>
public sealed record TweakDesired(IReadOnlyList<AppliedValue> Values, string? SkipReason = null)
{
    public static TweakDesired Skip(string reason) => new(Array.Empty<AppliedValue>(), reason);
    public static TweakDesired Set(params AppliedValue[] values) => new(values);
    public static TweakDesired Set(IEnumerable<AppliedValue> values) => new(values.ToArray());
}

/// <summary>
/// Um item de uma etapa. Ou grava valores (lidos antes, registrados no diário, aplicados e conferidos), ou executa
/// uma ação sem volta declarada (que registra "não restaurável" no diário). <see cref="Targets"/> são todos os alvos
/// que o item pode gravar: alimentam a leitura inicial, a lista permitida e a captura da transação.
/// </summary>
public sealed class TweakItem
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>Identificador gravado no diário (1.11 usa <see cref="TweakCatalog.WindowsUpdateActionId"/>).</summary>
    public string ActionId { get; init; } = "";
    public IReadOnlyList<ChangeTarget> Targets { get; init; } = Array.Empty<ChangeTarget>();
    /// <summary>Motivo para não rodar neste PC (notebook, fabricante, versão do Windows...), ou nulo.</summary>
    public Func<MachineProfile, string?> Precondition { get; init; } = _ => null;
    public Func<TweakContext, TweakDesired>? Desired { get; init; }
    public Func<TweakContext, TweakItem, IEnumerable<ItemOutcome>>? Action { get; init; }

    public bool Restorable => Desired is not null;

    public static TweakItem Set(string id, string title, string actionId, params AppliedValue[] values) => new()
    {
        Id = id, Title = title, ActionId = actionId,
        Targets = values.Select(value => value.Target).ToArray(),
        Desired = _ => TweakDesired.Set(values),
    };
}

public sealed class TweakStep
{
    public string Id { get; init; } = "";
    /// <summary>Nome curto mostrado na animação.</summary>
    public string Name { get; init; } = "";
    public TimeSpan Expected { get; init; } = TimeSpan.FromSeconds(2);
    public IReadOnlyList<TweakItem> Items { get; init; } = Array.Empty<TweakItem>();

    public IEnumerable<PlannedChange> PlannedChanges() =>
        Items.SelectMany(item => item.Targets.Select(target => new PlannedChange(item.ActionId, item.Title, target)));
}

/// <summary>Programas e serviços do Windows que não são "um valor": ponto de restauração, winget, limpeza, sfc, logs...</summary>
public interface ITweakSystem
{
    /// <summary>Guarda o original de cada alvo que ainda não está na leitura inicial; devolve quantos entraram.</summary>
    int CaptureBaseline(IReadOnlyList<PlannedChange> targets);
    RestorePointOutcome CreateRestorePoint(string description);
    bool IsRuntimeInstalled(string runtimeId);
    string? FindWinget();
    int InstallPackage(string wingetPath, string packageId);
    CleanupSummary QuarantineTemporaryFiles(ChangeRecorder recorder);
    CleanupSummary DeleteUpdateDownloadCache();
    IReadOnlyDictionary<string, double?> MeasureDnsLatency(IReadOnlyCollection<string> providerIds);
    bool FlushDnsCache();
    /// <summary>Destrava/cria um plano de energia pelo GUID (powercfg -duplicatescheme), mantendo o mesmo GUID.</summary>
    bool CreatePowerScheme(string schemeGuid);
    ProcessResult RunIntegrityScan();
    long? EventLogBytes(string log);
    /// <summary>Cria (se preciso) a pasta só de administradores para as cópias dos logs e devolve o caminho.</summary>
    string PrepareLogFolder(DateTimeOffset now);
    /// <summary>Exporta o log; devolve o tamanho do arquivo criado, ou nulo se a cópia falhou.</summary>
    long? ExportEventLog(string log, string destination);
    bool ClearEventLog(string log);
}

public enum RestorePointResult { Created, Throttled, Unavailable }

public sealed record RestorePointOutcome(RestorePointResult Result, string Detail);

public sealed record CleanupSummary(int Files, long Bytes, int Failures, string? Detail = null);

/// <summary>Tudo que uma execução usa. No aplicativo, leitores reais e o diário; no modo teste e nos testes, simulações.</summary>
public sealed class TweakContext
{
    private readonly Dictionary<string, ChangeTarget> _changed = new(StringComparer.Ordinal);

    public TweakContext(ISystemStateAccessor accessor, ChangeRecorder recorder, MachineProfile profile, ITweakSystem system,
        Func<DateTimeOffset>? clock = null)
    {
        Accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
        Recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        System = system ?? throw new ArgumentNullException(nameof(system));
        Clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public ISystemStateAccessor Accessor { get; }
    public ChangeRecorder Recorder { get; }
    public MachineProfile Profile { get; }
    public ITweakSystem System { get; }
    public Func<DateTimeOffset> Clock { get; }
    public IReadOnlyList<AppliedValue> PreviousValues { get; set; } = Array.Empty<AppliedValue>();
    public Action<int>? Pause { get; init; }
    public List<ItemOutcome> Outcomes { get; } = new();

    /// <summary>
    /// O winget passou do tempo nesta execução (outra instalação segurando a vez dele): os próximos componentes nem
    /// chamam o winget, para o passo 1.3 não esperar 15 min por pacote (segunda revisão, 5 Dez 2026).
    /// </summary>
    public bool WingetTimedOut { get; set; }

    /// <summary>Alvos que esta execução gravou (a reversão da transação só toca neles).</summary>
    public IReadOnlyCollection<ChangeTarget> Changed => _changed.Values;
    internal bool WasChanged(ChangeTarget target) => _changed.ContainsKey(target.Key);
    internal void MarkChanged(ChangeTarget target) => _changed[target.Key] = target;

    /// <summary>Registra uma ação sem volta; se o diário falhar, devolve a nota para o relatório (a ação já aconteceu).</summary>
    public string? RecordNonRestorable(string actionId, string title, string summary)
    {
        try
        {
            Recorder.RecordNonRestorable(actionId, title, summary);
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return " (o diário não registrou: " + ex.Message + ")";
        }
    }
}

/// <summary>Relatório em texto simples de uma execução dos botões 1 ou 2: um item por linha, com o resultado.</summary>
public static class TweakReport
{
    private static readonly string[] Months = { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" };

    public static string ToText(string title, IReadOnlyList<TweakStep> steps, IReadOnlyList<ItemOutcome> outcomes, DateTimeOffset ranAtUtc,
        string? failure = null)
    {
        var utc = ranAtUtc.UtcDateTime;
        int Count(ItemOutcomeKind kind) => outcomes.Count(outcome => outcome.Kind == kind);
        var text = new System.Text.StringBuilder();
        text.AppendLine("HIDRA Optimizer — " + title);
        text.AppendLine($"Data: {utc.Day} {Months[utc.Month - 1]} {utc.Year} {utc:HH:mm} (UTC)");
        text.AppendLine($"Resultado: {(failure is null ? "concluído" : "interrompido — " + failure)} · " +
                        $"{Count(ItemOutcomeKind.Applied)} aplicado(s), {Count(ItemOutcomeKind.AlreadySet)} já estavam, " +
                        $"{Count(ItemOutcomeKind.Skipped)} pulado(s), {Count(ItemOutcomeKind.Failed)} falharam");
        foreach (var step in steps)
        {
            var mine = outcomes.Where(outcome => outcome.StepId == step.Id).ToArray();
            if (mine.Length == 0) continue;
            text.AppendLine();
            text.AppendLine(step.Id + " " + step.Name);
            foreach (var outcome in mine) text.AppendLine($"- {outcome.Title}: {outcome.Label} — {outcome.Detail}");
        }
        return text.ToString();
    }
}

/// <summary>
/// Executa itens e etapas: falha de um item nunca derruba os outros e cada um termina com um resultado.
/// A única coisa que interrompe é o diário recusar o registro antes da alteração (<see cref="JournalUnavailableException"/>).
/// </summary>
public static class TweakRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };

    public sealed record CapturedValue(ChangeTarget Target, ChangeValue? Value, string? Error, string ActionId = "desfazer", string Title = "Desfazer");

    public static IReadOnlyList<ItemOutcome> RunStep(TweakStep step, TweakContext context)
    {
        var outcomes = new List<ItemOutcome>();
        foreach (var item in step.Items)
        {
            IReadOnlyList<ItemOutcome> result;
            try { result = RunItem(step, item, context); }
            catch (JournalUnavailableException) { throw; }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result = new[] { Outcome(step, item, ItemOutcomeKind.Failed, ex.Message) };
            }
            if (context.Pause is { } pause)
            {
                if (item.Restorable && item.Action is null && result.Count == 1 && result[0].CanRetry)
                {
                    var first = result[0];
                    pause(600);
                    var retry = RunSet(step, item, context);
                    result = new[] { retry with { Retries = 1, Detail = $"Primeira tentativa — {first.Detail} Nova tentativa — {retry.Detail}" } };
                }
                if (result.Any(o => o.Kind is ItemOutcomeKind.Applied or ItemOutcomeKind.Failed)) pause(120);
            }
            outcomes.AddRange(result);
            context.Outcomes.AddRange(result);
        }
        return outcomes;
    }

    public static IReadOnlyList<ItemOutcome> RunItem(TweakStep step, TweakItem item, TweakContext context)
    {
        if (item.Precondition(context.Profile) is { } skip) return new[] { Outcome(step, item, ItemOutcomeKind.Skipped, skip) };
        if (item.Action is not null) return item.Action(context, item).ToArray();
        if (item.Desired is null) return new[] { Outcome(step, item, ItemOutcomeKind.Skipped, "Item sem ação.") };
        return new[] { RunSet(step, item, context) };
    }

    private static ItemOutcome RunSet(TweakStep step, TweakItem item, TweakContext context)
    {
        TweakDesired desired;
        try { desired = item.Desired!(context); }
        catch (Exception ex) when (ex is not JournalUnavailableException)
        {
            return Outcome(step, item, ItemOutcomeKind.Failed, "Não foi possível ler o estado atual: " + ex.Message);
        }
        if (desired.SkipReason is { } reason) return Outcome(step, item, ItemOutcomeKind.Skipped, reason);
        if (desired.Values.Count == 0) return Outcome(step, item, ItemOutcomeKind.AlreadySet, "Nada a alterar.");
        foreach (var value in desired.Values)
            if (!item.Targets.Any(target => target.Key == value.Target.Key))
                return Outcome(step, item, ItemOutcomeKind.Failed, "Alvo não declarado no catálogo; nada foi alterado.");

        var befores = new List<(AppliedValue Desired, ChangeValue Before)>();
        foreach (var value in desired.Values)
        {
            try { befores.Add((value, context.Accessor.Read(value.Target))); }
            catch (Exception ex)
            {
                return Outcome(step, item, ItemOutcomeKind.Failed, $"Não foi possível ler {value.Target.Describe()}: {ex.Message}. Nada foi alterado.") with { CanRetry = ex is IOException or TimeoutException };
            }
        }

        var diffs = befores.Where(pair => !pair.Before.SameAs(pair.Desired.Value)).ToArray();
        if (diffs.Length == 0) return Outcome(step, item, ItemOutcomeKind.AlreadySet, "Já estava no valor do catálogo.");

        var planned = diffs.Select(pair => new PlannedChange(item.ActionId, item.Title, pair.Desired.Target)).ToArray();
        var started = false;
        bool transient = false;
        string? failure = null;
        try
        {
            context.Recorder.Run(planned, () =>
            {
                started = true;
                foreach (var pair in diffs)
                {
                    context.MarkChanged(pair.Desired.Target);
                    context.Accessor.Write(pair.Desired.Target, pair.Desired.Value);
                }
            }, context.Accessor);
        }
        catch (Exception ex) when (!started)
        {
            throw new JournalUnavailableException("O diário de alterações recusou o registro; nada foi alterado. " + ex.Message, ex);
        }
        catch (Exception ex)
        {
            transient = ex is IOException or TimeoutException;
            failure = "Não aplicado: " + ex.Message;
        }

        if (failure is null)
        {
            foreach (var pair in diffs)
            {
                ChangeValue current;
                try { current = context.Accessor.Read(pair.Desired.Target); }
                catch (Exception ex)
                {
                    transient = ex is IOException or TimeoutException;
                    failure = "A releitura falhou: " + ex.Message;
                    break;
                }
                if (!current.SameAs(pair.Desired.Value))
                {
                    transient = true;
                    failure = $"O Windows não confirmou {pair.Desired.Target.Describe()}.";
                    break;
                }
            }
        }

        if (failure is null)
            return Outcome(step, item, ItemOutcomeKind.Applied, "Aplicado e conferido.") with
            {
                AppliedValues = diffs.Select(pair => pair.Desired).ToArray(),
            };

        var undo = Undo(item, context, diffs.Select(pair => (pair.Desired.Target, pair.Before)).ToArray());
        return Outcome(step, item, ItemOutcomeKind.Failed, failure + (undo is null ? " O valor anterior foi mantido." : " " + undo))
            with { CanRetry = transient && undo is null };
    }

    /// <summary>Devolve os valores anteriores do que mudou; nulo quando tudo voltou, senão o motivo.</summary>
    private static string? Undo(TweakItem item, TweakContext context, IReadOnlyList<(ChangeTarget Target, ChangeValue Before)> values)
    {
        var failures = new List<string>();
        foreach (var (target, before) in values)
        {
            try
            {
                if (context.Accessor.Read(target).SameAs(before)) continue;
                context.Recorder.Run(new[] { new PlannedChange(item.ActionId, item.Title, target, before) },
                    () => context.Accessor.Write(target, before), context.Accessor, restoring: true);
                if (!context.Accessor.Read(target).SameAs(before)) failures.Add(target.Describe());
            }
            catch (Exception ex) { failures.Add(target.Describe() + ": " + ex.Message); }
        }
        return failures.Count == 0 ? null : "Não voltou ao valor anterior: " + string.Join("; ", failures) + ". O diário guarda o original.";
    }

    public static ItemOutcome Outcome(TweakStep step, TweakItem item, ItemOutcomeKind kind, string detail) =>
        new(step.Id, item.Id, item.Title, kind, detail);

    /// <summary>Estado atual dos alvos restauráveis da etapa (falha de leitura fica anotada, nunca impede a execução).</summary>
    public static string Capture(TweakStep step, TweakContext context)
    {
        var captured = new List<CapturedValue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in step.Items.Where(item => item.Restorable && item.Precondition(context.Profile) is null))
        foreach (var target in item.Targets)
        {
            if (!seen.Add(target.Key)) continue;
            try { captured.Add(new CapturedValue(target, context.Accessor.Read(target), null, item.ActionId, item.Title)); }
            catch (Exception ex) { captured.Add(new CapturedValue(target, null, ex.Message, item.ActionId, item.Title)); }
        }
        return JsonSerializer.Serialize(captured, JsonOptions);
    }

    /// <summary>Volta ao estado capturado só o que esta execução gravou. Lança com a lista do que não voltou.</summary>
    public static void Rollback(string captured, TweakContext context)
    {
        var failures = new List<string>();
        foreach (var value in Parse(captured).Where(value => value.Value is not null && context.WasChanged(value.Target)))
        {
            try
            {
                if (context.Accessor.Read(value.Target).SameAs(value.Value)) continue;
                context.Recorder.Run(new[] { new PlannedChange(value.ActionId, value.Title, value.Target, value.Value) },
                    () => context.Accessor.Write(value.Target, value.Value!), context.Accessor, restoring: true);
            }
            catch (Exception ex) { failures.Add(value.Target.Describe() + ": " + ex.Message); }
        }
        if (failures.Count > 0) throw new InvalidOperationException(string.Join("; ", failures));
    }

    public static bool VerifyRollback(string captured, TweakContext context)
    {
        foreach (var value in Parse(captured).Where(value => value.Value is not null && context.WasChanged(value.Target)))
        {
            try
            {
                if (!context.Accessor.Read(value.Target).SameAs(value.Value)) return false;
            }
            catch (Exception) { return false; }
        }
        return true;
    }

    private static IReadOnlyList<CapturedValue> Parse(string captured) =>
        string.IsNullOrWhiteSpace(captured) ? Array.Empty<CapturedValue>()
        : JsonSerializer.Deserialize<CapturedValue[]>(captured, JsonOptions) ?? Array.Empty<CapturedValue>();

    /// <summary>
    /// As etapas como passos da transação existente: captura tudo antes, aplica etapa por etapa (cada item isolado),
    /// e só uma falha do diário desfaz o que esta execução já gravou. <paramref name="started"/> recebe o índice da etapa.
    /// </summary>
    public static IReadOnlyList<OptimizationTransactionStep> AsTransactionSteps(
        IReadOnlyList<TweakStep> steps, TweakContext context, Action<int>? started = null) =>
        steps.Select((step, index) => new OptimizationTransactionStep(
            "etapa-" + step.Id,
            "catalogo::" + step.Id,
            () => Capture(step, context),
            () =>
            {
                started?.Invoke(index);
                RunStep(step, context);
            },
            () => true,
            captured => Rollback(captured, context),
            captured => VerifyRollback(captured, context))).ToArray();
}
