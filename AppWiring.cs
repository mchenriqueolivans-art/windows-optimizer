using System.IO;
using System.Text.RegularExpressions;

namespace ResetExplode;

// Regras puras que ligam os motores (diário, restauração, desinstalação, Modo de Jogo) à interface.
// Nada aqui toca o Windows: os testes (WiringChecks) exercitam tudo com dados em memória.

/// <summary>Do resultado da restauração para o que o desinstalador entende.</summary>
public static class UninstallOutcomeMapper
{
    /// <summary>
    /// Restantes = o que ainda está como o app deixou (falhou ou foi recusado). -1 quando não dá para saber:
    /// diário ilegível, ou tudo voltou mas o diário não foi arquivado (outro processo gravou durante a restauração).
    /// Só "completo" deixa o desinstalador apagar o diário.
    /// </summary>
    public static UninstallRestoreOutcome From(RestoreResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var remaining = result.JournalFailure is not null && result.Items.Count == 0 ? -1
            : result.Failed.Count + result.Rejected.Count;
        if (remaining == 0 && result.Items.Count > 0 && result.ArchivePath is null) remaining = -1;
        return new UninstallRestoreOutcome(result.Succeeded, result.ToReport(), remaining);
    }
}

/// <summary>
/// O que "Religar" desfaz: só o item 1.11 do catálogo (serviços e políticas do Windows Update).
/// Reconhece o alvo pelo que ele é (serviço ou valor de política), não pelo id da etapa que o gravou.
/// </summary>
public static class WindowsUpdateRestoreScope
{
    public static readonly IReadOnlyList<string> Services = new[] { "wuauserv", "UsoSvc", "WaaSMedicSvc" };

    public static readonly IReadOnlyList<string> PolicyNames = new[]
    {
        "NoAutoUpdate", "AUOptions", "DoNotConnectToWindowsUpdateInternetLocations", "SetDisableUXWUAccess",
    };

    private const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services\";

    public static bool Matches(ChangeTarget? target)
    {
        if (target is null) return false;
        switch (target.Kind)
        {
            case ChangeKind.ServiceStartType:
                return Services.Contains(target.Location?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
            case ChangeKind.PolicyValue:
            case ChangeKind.RegistryValue:
                var key = MachineRelative(target.Location);
                if (key is null || string.IsNullOrEmpty(target.Name)) return false;
                if ((key.Equals(PolicyKey, StringComparison.OrdinalIgnoreCase) || key.Equals(PolicyKey + @"\AU", StringComparison.OrdinalIgnoreCase)) &&
                    PolicyNames.Contains(target.Name, StringComparer.OrdinalIgnoreCase))
                    return true;
                // Serviço protegido (WaaSMedicSvc) gravado direto no valor Start do Registro.
                return target.Name.Equals("Start", StringComparison.OrdinalIgnoreCase) &&
                       key.StartsWith(ServicesKey, StringComparison.OrdinalIgnoreCase) &&
                       Services.Contains(key[ServicesKey.Length..], StringComparer.OrdinalIgnoreCase);
            default:
                return false;
        }
    }

    /// <summary>"HKEY_LOCAL_MACHINE\X" ou "HKLM\X" → "X"; qualquer outra raiz → nulo.</summary>
    private static string? MachineRelative(string? location)
    {
        var text = location?.Trim().TrimEnd('\\') ?? "";
        foreach (var prefix in new[] { @"HKEY_LOCAL_MACHINE\", @"HKLM\" })
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return text[prefix.Length..];
        return null;
    }
}

/// <summary>Resultado do "Religar" depois da restauração: o que mudou, o que falhou e as políticas de outros.</summary>
public sealed record WindowsUpdateReenableResult(IReadOnlyList<string> Changed, IReadOnlyList<string> Failed, IReadOnlyList<string> ForeignPolicies);

/// <summary>
/// Segunda metade do "Religar" (auditoria I3): depois de devolver o que o app gravou, põe o Windows Update nos padrões
/// do Windows, mesmo num PC que outro otimizador já tinha travado antes da leitura inicial: <c>wuauserv</c> Manual,
/// <c>UsoSvc</c> automático com atraso, <c>WaaSMedicSvc</c> Manual, a pausa de <c>UX\Settings</c> apagada e as políticas
/// que o app sabe gravar removidas. Políticas que o app não grava (WSUS, drivers, versão alvo...) ficam como estão e são
/// só relatadas. O que ele grava vai para o diário antes, como escolha da pessoa: a desinstalação NÃO desfaz (R8).
/// Puro: o leitor, o diário e a lista de valores do Registro vêm de fora.
/// <para>No aplicativo: <c>WindowsUpdateReenable.Run(accessor, ChangeRecorder.Ambient, WindowsRegistryListing.ValueNames)</c>
/// logo depois de <c>Engine().Run(..., WindowsUpdateRestoreScope.Matches)</c> em <c>RestoreRuntime.RestoreWindowsUpdate</c>.</para>
/// </summary>
public static class WindowsUpdateReenable
{
    public const string ActionId = "windows-update-religar";
    public const string UxSettings = CatalogTargets.WindowsUpdateUxSettings;
    private const string Policies = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";

    /// <summary>Os valores padrão, na ordem em que são gravados.</summary>
    public static IReadOnlyList<AppliedValue> Defaults()
    {
        var list = new List<AppliedValue>
        {
            Service("wuauserv", ServiceStartTypeAccessor.Demand),
            Service("UsoSvc", ServiceStartTypeAccessor.DelayedAuto),
            Service("WaaSMedicSvc", ServiceStartTypeAccessor.Demand),
        };
        list.AddRange(CatalogTargets.WindowsUpdatePauseValues.Select(name =>
            new AppliedValue(new ChangeTarget(ChangeKind.RegistryValue, UxSettings, name), ChangeValue.Missing)));
        foreach (var name in WindowsUpdateRestoreScope.PolicyNames)
            list.Add(new AppliedValue(new ChangeTarget(ChangeKind.PolicyValue, PolicyLocation(name), name), ChangeValue.Missing));
        return list;
    }

    private static AppliedValue Service(string name, string start) =>
        new(ServiceStartTypeAccessor.TargetFor(name), ChangeValue.Of(start, ChangeDataKinds.ServiceStart));

    private static string PolicyLocation(string name) => name is "NoAutoUpdate" or "AUOptions" ? Policies + @"\AU" : Policies;

    /// <param name="valueNames">Nomes dos valores de uma chave do Registro (vazio se a chave não existe).</param>
    /// <remarks>
    /// Auditoria R8 (decisão do dono): o "Religar" é escolha da pessoa e NÃO é desfeito ao desinstalar, ao vencer nem
    /// no "Desfazer". Por isso o que ele grava entra no diário ANTES da gravação como um único registro não
    /// restaurável (o restaurador só o relata e arquiva). Com o diário bloqueado, lança e nada é gravado.
    /// </remarks>
    public static WindowsUpdateReenableResult Run(ISystemStateAccessor accessor, ChangeRecorder recorder, Func<string, IReadOnlyList<string>> valueNames)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        ArgumentNullException.ThrowIfNull(recorder);
        ArgumentNullException.ThrowIfNull(valueNames);
        var changed = new List<string>();
        var failed = new List<string>();
        var plan = new List<AppliedValue>();
        foreach (var value in Defaults())
        {
            try
            {
                var current = accessor.Read(value.Target);
                // Serviço que não existe neste Windows não é criado; valor já no padrão não é regravado.
                if (value.Target.Kind == ChangeKind.ServiceStartType && !current.Exists) continue;
                if (!current.SameAs(value.Value)) plan.Add(value);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failed.Add(value.Target.Describe() + ": " + ex.Message);
            }
        }

        if (plan.Count > 0)
            recorder.RecordNonRestorable(ActionId + "-" + Guid.NewGuid().ToString("N")[..12], "Religar o Windows Update",
                $"Padrões do Windows Update gravados por escolha da pessoa ({string.Join(", ", plan.Select(value => value.Target.Describe()))}); " +
                "não são desfeitos ao desinstalar, ao vencer nem no Desfazer.");

        foreach (var value in plan)
        {
            var target = value.Target;
            try
            {
                accessor.Write(target, value.Value);
                if (!accessor.Read(target).SameAs(value.Value)) failed.Add(target.Describe() + ": o Windows não confirmou.");
                else changed.Add(target.Describe());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failed.Add(target.Describe() + ": " + ex.Message);
            }
        }

        var foreign = new List<string>();
        foreach (var location in new[] { Policies, Policies + @"\AU" })
        {
            IReadOnlyList<string> names;
            try { names = valueNames(location); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failed.Add(location + ": não foi possível listar as políticas (" + ex.Message + ").");
                continue;
            }
            foreach (var name in names.Where(name => !WindowsUpdateRestoreScope.PolicyNames.Contains(name, StringComparer.OrdinalIgnoreCase)))
                foreign.Add(location + @"\" + name);
        }
        return new WindowsUpdateReenableResult(changed, failed, foreign);
    }

    /// <summary>Uma linha para a tela da conta: avisa das políticas que não são do app.</summary>
    public static string? ForeignPolicyNote(WindowsUpdateReenableResult result) =>
        result.ForeignPolicies.Count == 0 ? null
        : "Ficaram políticas do Windows Update que o Hermes Optimizer não gravou: " + string.Join(", ", result.ForeignPolicies.Select(p => p[(p.LastIndexOf('\\') + 1)..])) + ".";
}

/// <summary>"OTIMIZAÇÃO APLICADA" do relatório TXT, lida do diário: só o que está aplicado, sem dados pessoais.</summary>
public static class JournalReportMapper
{
    private const int MaxValueLength = 60;
    private static readonly Regex UserProfile = new(@"[A-Za-z]:\\Users\\[^\\""\s]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex UserSid = new(@"S-1-5-21(-\d+){3,4}", RegexOptions.CultureInvariant);

    public static List<ReportOptimizationEntry> From(IEnumerable<ChangeEntry>? entries) =>
        (entries ?? Array.Empty<ChangeEntry>())
        .Where(entry => entry is { Status: ChangeStatus.Applied, Applied: not null, Before: not null, Target: not null } &&
                        entry.Target.Kind is not (ChangeKind.NonRestorable or ChangeKind.Other))
        .OrderBy(entry => entry.Sequence)
        .Select(entry => new ReportOptimizationEntry(
            Clean(string.IsNullOrWhiteSpace(entry.Title) ? "Ajuste" : entry.Title.Trim()),
            Describe(entry.Target, entry.Before),
            Describe(entry.Target, entry.Applied!),
            entry.TimestampUtc.ToLocalTime().DateTime))
        .ToList();

    public static string Describe(ChangeTarget target, ChangeValue value)
    {
        if (!value.Exists) return "não existia";
        if (target.Kind == ChangeKind.FileQuarantine) return "arquivos na quarentena";
        if (string.Equals(value.DataKind, ChangeDataKinds.Binary, StringComparison.OrdinalIgnoreCase)) return "dados binários";
        var data = value.Data ?? "";
        if (target.Kind == ChangeKind.ServiceStartType || string.Equals(value.DataKind, ChangeDataKinds.ServiceStart, StringComparison.OrdinalIgnoreCase))
            data = data switch
            {
                ServiceStartTypeAccessor.Auto => "Automático",
                ServiceStartTypeAccessor.DelayedAuto => "Automático (atraso)",
                ServiceStartTypeAccessor.Demand => "Manual",
                ServiceStartTypeAccessor.Disabled => "Desativado",
                ServiceStartTypeAccessor.Boot => "Inicialização",
                ServiceStartTypeAccessor.System => "Sistema",
                _ => data,
            };
        data = Clean(data);
        if (data.Length == 0) return "vazio";
        return data.Length > MaxValueLength ? data[..MaxValueLength] + "…" : data;
    }

    /// <summary>Tira o nome da pasta do usuário e o SID; quebra de linha vira espaço.</summary>
    private static string Clean(string text) =>
        UserSid.Replace(UserProfile.Replace(text.ReplaceLineEndings(" "), "%USERPROFILE%"), "(usuário)").Trim();
}

/// <summary>Qual executável o botão DESINSTALAR chama.</summary>
public static class UninstallLaunch
{
    /// <summary>O instalado, se existir; senão o atual (cópia que nunca passou pelo instalador). Nulo se nenhum serve.</summary>
    public static string? Executable(string installedExecutable, Func<string, bool> fileExists, string? currentExecutable)
    {
        if (SetupPaths.IsLocalAbsolute(installedExecutable) && fileExists(installedExecutable)) return installedExecutable;
        return SetupPaths.IsLocalAbsolute(currentExecutable) && currentExecutable!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? currentExecutable
            : null;
    }

    public const string Arguments = SetupCommands.UninstallFlag;
}

/// <summary>Quais ações locais do painel da conta ficam ligadas (as do servidor continuam em <see cref="IAccountInfo"/>).</summary>
public sealed record LocalAccountActions(bool CanUndo, bool CanReenableWindowsUpdate, bool CanUninstall)
{
    /// <param name="testMode">Simulação: Desfazer e Religar só simulam; Desinstalar fica desligado.</param>
    public static LocalAccountActions From(bool testMode, bool elevated, WindowsUpdateState update, bool busy) => new(
        CanUndo: !busy,
        CanReenableWindowsUpdate: !busy && update == WindowsUpdateState.Blocked,
        CanUninstall: !busy && !testMode && elevated);
}

/// <summary>Resultado curto de "Desfazer otimização" e "Religar", para a linha de estado e a confirmação.</summary>
public static class RestoreSummaryText
{
    private static readonly ChangeKind[] RestartKinds =
        { ChangeKind.ServiceStartType, ChangeKind.BootSetting, ChangeKind.PagefileSetting, ChangeKind.WindowsFeature };

    public static string Line(RestoreResult result)
    {
        if (result.JournalFailure is not null && result.Items.Count == 0) return "Não foi possível ler o diário; nada foi alterado.";
        if (result.Items.Count == 0) return "Nada para desfazer.";
        var back = result.Restored.Count;
        var parts = new List<string> { back == 1 ? "1 ajuste voltou ao original" : $"{back} ajustes voltaram ao original" };
        if (result.Kept.Count > 0) parts.Add(result.Kept.Count == 1 ? "1 mantido (mudado fora do app)" : $"{result.Kept.Count} mantidos (mudados fora do app)");
        var missing = result.Failed.Count + result.Rejected.Count;
        if (missing > 0) parts.Add(missing == 1 ? "1 não voltou" : $"{missing} não voltaram");
        return string.Join(" · ", parts) + ".";
    }

    /// <summary>Serviços, boot, arquivo de paginação e recursos do Windows só valem por inteiro depois de reiniciar.</summary>
    public static bool NeedsRestart(RestoreResult result) =>
        result.Items.Any(item => item.Outcome == RestoreOutcome.Restored && RestartKinds.Contains(item.Entry.Target.Kind));
}

/// <summary>As duas metades do "Religar": o que o diário devolveu e os padrões do Windows (ou por que não foram gravados).</summary>
public sealed record ReligarResult(RestoreResult Restore, WindowsUpdateReenableResult? Reenable, string? ReenableProblem);

/// <summary>
/// Uma mensagem curta para a conta (auditoria R7): o que mudou, o que falhou e as políticas de outros programas.
/// Nunca fica em silêncio: diário indisponível, tudo falhando ou nada a fazer têm cada um a sua frase.
/// </summary>
public static class ReligarSummary
{
    public static string Text(ReligarResult result)
    {
        var parts = new List<string>();
        if (result.Restore.Items.Count > 0 || result.Restore.JournalFailure is not null) parts.Add(RestoreSummaryText.Line(result.Restore));
        var restart = RestoreSummaryText.NeedsRestart(result.Restore);
        if (result.Reenable is { } reenable)
        {
            if (reenable.Changed.Count > 0)
                parts.Add(reenable.Changed.Count == 1 ? "1 ajuste do Windows Update voltou ao padrão do Windows."
                    : $"{reenable.Changed.Count} ajustes do Windows Update voltaram ao padrão do Windows.");
            if (reenable.Failed.Count > 0)
                parts.Add((reenable.Failed.Count == 1 ? "1 não voltou: " : $"{reenable.Failed.Count} não voltaram: ") + reenable.Failed[0] +
                          (reenable.Failed.Count > 1 ? " (e outros no relatório)." : "."));
            if (WindowsUpdateReenable.ForeignPolicyNote(reenable) is { } note) parts.Add(note);
            // Tipo de início de serviço só vale por inteiro depois de reiniciar.
            restart |= reenable.Changed.Any(item => WindowsUpdateRestoreScope.Services.Any(service => item.Contains(service, StringComparison.OrdinalIgnoreCase)));
            if (parts.Count == 0) return "O Windows Update já estava nos padrões do Windows; nada foi mudado.";
        }
        else
        {
            parts.Add("Os padrões do Windows não foram gravados: " + (result.ReenableProblem ?? "motivo desconhecido."));
        }
        var text = string.Join(" ", parts.Select(part => part.TrimEnd()).Select(part => part.EndsWith('.') ? part : part + "."));
        return restart ? text + " Reinicie o PC para concluir." : text;
    }
}


/// <summary>Restaurador da tarefa de logon: quando ele termina sozinho com o app já apagado, faz a limpeza final.</summary>
public static class AppGoneCleanup
{
    /// <summary>
    /// Só com o app removido e a restauração completa (sem falha, diário arquivado ou vazio). Aí o restaurador roda
    /// <c>--uninstall --quiet</c>: tira a tarefa, a entrada de "Adicionar ou remover programas" e a própria pasta.
    /// </summary>
    /// <param name="installedCopyExists">
    /// BlackHole.exe em Arquivos de Programas. Se ele existe, o que sumiu foi outra cópia (ex.: a baixada, aberta
    /// com "Só abrir" e apagada depois): restaurar pode, desinstalar a instalada não.
    /// </param>
    public static bool ShouldUninstall(AppPresence presence, RestoreResult result, bool installedCopyExists) =>
        presence == AppPresence.Removed && !installedCopyExists && result.Succeeded &&
        (result.ArchivePath is not null || result.Items.Count == 0);

    public static readonly SetupCommand Command = new(SetupAction.Uninstall, Quiet: true);
}

// ---------------- Modo de Jogo ----------------

/// <summary>Um jogo na lista de escolha (com o jogo aberto agora, se houver, em primeiro).</summary>
public sealed record GamePickerItem(string Key, string Name, string Store, string? ExePath, string? InstallDir, bool IsRunning)
{
    public GameIdentity ToIdentity() => new(Name, Store, ExePath, InstallDir);
}

public static class GamePicker
{
    public const string RunningKeyPrefix = "exe:";
    /// <summary>Opção "Jogo de navegador": o jogo roda numa aba; o Modo de Jogo protege e prioriza o navegador padrão.</summary>
    public const string BrowserKey = "browser:default";

    public static bool IsBrowserKey(string? key) => string.Equals(key, BrowserKey, StringComparison.OrdinalIgnoreCase);
    private static GamePickerItem BrowserItem() => new(BrowserKey, "Jogo de navegador", "Navegador", null, null, false);

    /// <summary>Biblioteca + jogo aberto. O aberto, se for da biblioteca, vira o item dela marcado; senão entra como item próprio.</summary>
    public static IReadOnlyList<GamePickerItem> Build(IEnumerable<LibGame>? library, RunningGame? running)
    {
        var items = new List<GamePickerItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        GamePickerItem? runningItem = null;
        foreach (var game in library ?? Array.Empty<LibGame>())
        {
            if (game is null || string.IsNullOrWhiteSpace(game.Name) || string.IsNullOrWhiteSpace(game.Id) || !seen.Add(game.Key)) continue;
            var dir = string.IsNullOrWhiteSpace(game.InstallDir) ? null : game.InstallDir;
            var item = new GamePickerItem(game.Key, game.Name.Trim(), game.Store, game.ExePath, dir, false);
            if (runningItem is null && running?.Process.ExePath is { } path && GameProcessFinder.Matches(path, dir, game.ExePath))
                runningItem = item with { IsRunning = true, ExePath = item.ExePath ?? path };
            else items.Add(item);
        }
        items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        if (runningItem is null && running?.Process.ExePath is { } exe && !string.IsNullOrWhiteSpace(running.Name))
        {
            var identity = running.ToIdentity();
            runningItem = new GamePickerItem(RunningKeyPrefix + GameModeCatalog.CleanPath(exe), running.Name.Trim(),
                string.IsNullOrWhiteSpace(running.Store) ? "" : running.Store, exe, identity.InstallDir, true);
        }
        if (runningItem is not null) items.Insert(0, runningItem);
        items.Add(BrowserItem()); // sempre disponível, no fim da lista
        return items;
    }

    /// <summary>
    /// O jogo lembrado. Da biblioteca: pela chave. Fora dela ("exe:caminho"): só se o executável ainda existir,
    /// com o nome da lista de jogos conhecidos ou do arquivo.
    /// </summary>
    public static GamePickerItem? Resolve(string? key, IReadOnlyList<GamePickerItem> items, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (IsBrowserKey(key)) return BrowserItem();
        var found = items.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;
        if (!key.StartsWith(RunningKeyPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        var exe = key[RunningKeyPrefix.Length..];
        if (!Path.IsPathFullyQualified(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !fileExists(exe)) return null;
        var name = KnownGames.Find(Path.GetFileName(exe))?.Title ?? Path.GetFileNameWithoutExtension(exe);
        var dir = Path.GetDirectoryName(exe);
        return new GamePickerItem(key, name, "", exe, GameModeCatalog.IsSpecificGameDirectory(dir) ? dir : null, false);
    }
}

/// <summary>Textos curtos do Modo de Jogo: o que fecharia (simulação) e a linha do resultado.</summary>
public static class GameModeText
{
    /// <summary>Nomes do que o plano fecharia ou desligaria, sem repetir.</summary>
    public static IReadOnlyList<string> WouldClose(GameModePlan plan) =>
        plan.ToAsk.Concat(plan.ToCloseWindowless)
            .Select(decision => decision.Process.Name?.Trim() ?? "")
            .Where(name => name.Length > 0)
            .Select(name => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name)
            .Concat(plan.VmShutdowns.Select(vm => GameModeCatalog.VmLabel(vm.Product)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Até <paramref name="max"/> nomes, e "e mais N".</summary>
    public static string List(IReadOnlyList<string> names, int max = 8)
    {
        if (names.Count == 0) return "nada";
        var shown = string.Join(", ", names.Take(max));
        return names.Count > max ? $"{shown} e mais {names.Count - max}" : shown;
    }

    /// <summary>Uma linha: programas fechados e memória liberada.</summary>
    public static string ResultLine(GameModeResult result)
    {
        var closed = result.Items.Count(item => item.Outcome == GameModeOutcome.Closed);
        var open = result.Count(GameModeOutcome.AskedStillOpen);
        var memory = result.AfterSteps.FirstOrDefault(step => step.Id == GameModeSteps.FreeMemory);
        var freed = result.EstimatedFreedBytes;
        var line = closed == 0 ? "Nada precisou fechar" : closed == 1 ? "1 programa fechado" : $"{closed} programas fechados";
        line += freed > 0 ? $" · {GameModeExecutor.FormatBytes(freed)} liberados" : memory?.State == GameModeStepState.Failed ? " · memória não liberada" : "";
        if (open > 0) line += open == 1 ? " · 1 ficou aberto" : $" · {open} ficaram abertos";
        return line + ".";
    }

    public static string PreviewLine(IReadOnlyList<string> wouldClose) =>
        wouldClose.Count == 0 ? "Simulação: nada seria fechado."
        : wouldClose.Count == 1 ? "Simulação: 1 programa seria fechado."
        : $"Simulação: {wouldClose.Count} programas seriam fechados.";
}

/// <summary>Um passo para liberar o Modo de Jogo e se já foi feito.</summary>
public sealed record GameModeUnlockStep(string Label, bool Done);

/// <summary>
/// Textos do painel do Modo de Jogo (pedido do dono, 3 Dez 2026): o que falta para liberar, a prévia do que vai
/// acontecer e o resultado medido. Só texto: quem lê o Windows e mede é a janela.
/// </summary>
public static class GameModePanelText
{
    public static readonly IReadOnlyList<string> UnlockLabels = new[] { "Etapa 1 · Preparar", "1º reinício", "Etapa 2 · Otimizar", "2º reinício" };

    /// <summary>Os 4 passos com o que já foi feito. Vazio quando o estado não diz quanto falta (relógio atrasado, reinício não confirmado).</summary>
    public static IReadOnlyList<GameModeUnlockStep> UnlockSteps(OptimizationStage stage)
    {
        int done = stage switch
        {
            OptimizationStage.Prepare => 0,
            OptimizationStage.AwaitingFirstRestart => 1,
            OptimizationStage.Finish => 2,
            OptimizationStage.AwaitingSecondRestart => 3,
            OptimizationStage.GameMode => 4,
            _ => -1,
        };
        if (done < 0) return Array.Empty<GameModeUnlockStep>();
        return UnlockLabels.Select((label, index) => new GameModeUnlockStep(label, index < done)).ToList();
    }

    /// <summary>O próximo passo que falta, ou nulo.</summary>
    public static string? NextStep(IReadOnlyList<GameModeUnlockStep> steps) => steps.FirstOrDefault(step => !step.Done)?.Label;

    /// <summary>Prévia: quantos programas o plano fecharia agora.</summary>
    public static string ClosePreview(int count) =>
        count == 0 ? "Nenhum programa precisa fechar." : count == 1 ? "Fecha 1 programa." : $"Fecha {count} programas.";

    // ----- Inicialização dentro do Modo de Jogo (dono, 5 Dez 2026) -----

    /// <summary>Prévia: os "Pode desligar" que deixam de abrir com o Windows e a memória que usam agora (0 = não medida).</summary>
    public static string StartupPreview(int count, long bytesNow) =>
        count == 0 ? "Nada pesado abre com o Windows."
        : bytesNow <= 0 ? (count == 1 ? "1 programa para de abrir com o Windows." : $"{count} programas param de abrir com o Windows.")
        : count == 1 ? $"1 programa para de abrir com o Windows ({GameModeExecutor.FormatBytes(bytesNow)} agora)."
        : $"{count} programas param de abrir com o Windows ({GameModeExecutor.FormatBytes(bytesNow)} agora).";

    /// <summary>Simulação: o que pararia de abrir com o Windows.</summary>
    public static string StartupSimulation(int count) =>
        count == 0 ? "Nada pesado abre com o Windows." : count == 1 ? "1 programa pararia de abrir com o Windows." : $"{count} programas parariam de abrir com o Windows.";

    /// <summary>Resultado medido: quantos foram desligados de verdade (com os nomes) e os que o Windows recusou.</summary>
    public static string StartupResult(IReadOnlyList<string> done, IReadOnlyList<string> failed)
    {
        var text = done.Count == 0 ? (failed.Count == 0 ? "Nada pesado abre com o Windows." : "")
            : done.Count == 1 ? $"1 programa não abre mais com o Windows: {Names(done)}. Volta pelo Desfazer."
            : $"{done.Count} programas não abrem mais com o Windows: {Names(done)}. Volta pelo Desfazer.";
        // " · " separa os pedaços para a tradução valer em cada um.
        if (failed.Count > 0) text = text.Length == 0 ? $"Não deu para desligar: {Names(failed)}." : text + $" · Não deu para desligar: {Names(failed)}.";
        return text;
    }

    /// <summary>Até <paramref name="max"/> nomes e "+N" (sem palavras: os nomes não se traduzem).</summary>
    public static string Names(IReadOnlyList<string> names, int max = 5) =>
        names.Count == 0 ? "" : string.Join(", ", names.Take(max)) + (names.Count > max ? $" +{names.Count - max}" : "");

    /// <summary>Resultado: programas fechados de verdade.</summary>
    public static string ClosedResult(int closed) =>
        closed == 0 ? "Nada precisou fechar." : closed == 1 ? "1 programa fechado." : $"{closed} programas fechados.";

    /// <summary>Resultado: os que receberam o pedido e continuam abertos (nunca são forçados).</summary>
    public static string? StillOpenResult(int open) =>
        open <= 0 ? null : open == 1 ? "1 ficou aberto (pode estar pedindo para salvar)." : $"{open} ficaram abertos (podem estar pedindo para salvar).";

    /// <summary>A memória dos programas fechados é uma estimativa (o que eles usavam), e o texto diz isso.</summary>
    public static string? EstimatedMemory(long bytes) =>
        bytes <= 0 ? null : $"Os programas fechados usavam cerca de {GameModeExecutor.FormatBytes(bytes)} de memória.";

    /// <summary>
    /// Jogo, OBS ou Riot Client aberto (3 Dez 2026): o Modo de Jogo roda e só o reinício do vídeo fica de fora, porque
    /// derrubaria o jogo ou a captura. Os nomes não se traduzem.
    /// </summary>
    public static string VideoKept(IReadOnlyList<string> open) =>
        string.Format("Vídeo não reiniciado: {0} aberto. O resto rodou normal.", string.Join(", ", open));

    /// <summary>Prévia com algo aberto: o que fica de fora e por quê.</summary>
    public static string VideoKeptPreview(IReadOnlyList<string> open) =>
        string.Format("{0} aberto: o vídeo não reinicia no fim (evita derrubar o jogo ou a captura). O resto roda normal.", string.Join(", ", open));
}
