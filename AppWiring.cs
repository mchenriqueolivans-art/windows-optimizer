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

/// <summary>Restaurador da tarefa de logon: quando ele termina sozinho com o app já apagado, faz a limpeza final.</summary>
public static class AppGoneCleanup
{
    /// <summary>
    /// Só com o app removido e a restauração completa (sem falha, diário arquivado ou vazio). Aí o restaurador roda
    /// <c>--uninstall --quiet</c>: tira a tarefa, a entrada de "Adicionar ou remover programas" e a própria pasta.
    /// </summary>
    /// <param name="installedCopyExists">
    /// BlackHole.exe em Arquivos de Programas. Se ele existe, o que sumiu foi outra cÃ³pia (ex.: a baixada, aberta
    /// com "SÃ³ abrir" e apagada depois): restaurar pode, desinstalar a instalada nÃ£o.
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
        return items;
    }

    /// <summary>
    /// O jogo lembrado. Da biblioteca: pela chave. Fora dela ("exe:caminho"): só se o executável ainda existir,
    /// com o nome da lista de jogos conhecidos ou do arquivo.
    /// </summary>
    public static GamePickerItem? Resolve(string? key, IReadOnlyList<GamePickerItem> items, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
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
