using System.Diagnostics;
using System.Globalization;

namespace ResetExplode;

/// <summary>
/// Executa um <see cref="GameModePlan"/>. Ordem fixa:
/// 1) máquinas virtuais, desligadas de forma limpa pelo próprio produto (Docker antes do WSL);
/// 2) pedido normal de fechar para quem tem janela, com um prazo único para todos;
///    depois do prazo, só é forçado o que o plano permitiu E sumiu da tela ou travou — quem continua com janela
///    respondendo (pode estar perguntando "deseja salvar?") fica aberto e aparece no resultado;
/// 3) processos de listas conhecidas sem janela;
/// 4) etapas finais (liberar memória, limpar o DNS), que aparecem mesmo quando ainda não foram ligadas.
///
/// Cada item roda isolado: a falha de um não interrompe os outros. Rodar de novo é seguro: o que já fechou vira
/// "já estava fechado". Nada aqui altera o registro, e nada é reaberto depois.
/// </summary>
public sealed class GameModeExecutor
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly IProcessCloser _closer;
    private readonly IVmController _vms;
    private readonly GameModeExecutorOptions _options;
    private readonly IReadOnlyList<GameModeAfterStep> _afterSteps;

    public GameModeExecutor(IProcessCloser closer, IVmController vms, GameModeExecutorOptions? options = null, IReadOnlyList<GameModeAfterStep>? afterSteps = null)
    {
        _closer = closer ?? throw new ArgumentNullException(nameof(closer));
        _vms = vms ?? throw new ArgumentNullException(nameof(vms));
        _options = options ?? new GameModeExecutorOptions();
        _afterSteps = afterSteps ?? Array.Empty<GameModeAfterStep>();
    }

    public GameModeResult Execute(GameModePlan? plan, CancellationToken ct = default)
    {
        var items = new List<GameModeItemResult>();
        if (plan == null)
        {
            var steps0 = RunAfterSteps(ct);
            return new GameModeResult(items, steps0, steps0.Sum(s => s.FreedBytes), Summarize(items, steps0, "Nenhum plano para executar."));
        }

        var handled = new HashSet<(int, DateTime?)>();
        bool Claim(ProcessSnapshot p) => handled.Add((p.Pid, p.StartTimeUtc));

        // ---------------- 1. Máquinas virtuais ----------------
        bool dockerFailed = false;
        foreach (var vm in plan.VmShutdowns.Where(v => v != null).DistinctBy(v => v.Product))
        {
            string label = GameModeCatalog.VmLabel(vm.Product);
            if (ct.IsCancellationRequested) { items.Add(VmItem(vm.Product, GameModeOutcome.Skipped, "Cancelado antes da vez dele.", 0)); continue; }
            if (vm.Product == VmProduct.Wsl && dockerFailed)
            {
                items.Add(VmItem(vm.Product, GameModeOutcome.Skipped, "O Docker Desktop não desligou; o WSL fica ligado para não derrubá-lo.", 0));
                continue;
            }
            var result = Isolated(() =>
            {
                var probe = _vms.Probe(vm.Product);
                switch (probe)
                {
                    case VmProbe.NotInstalled: return VmItem(vm.Product, GameModeOutcome.Skipped, $"{label} não está instalado.", 0);
                    case VmProbe.Idle: return VmItem(vm.Product, GameModeOutcome.AlreadyClosed, $"{label} sem máquina ligada.", 0);
                    case VmProbe.Unknown: return VmItem(vm.Product, GameModeOutcome.Skipped, $"Não foi possível confirmar se o {label} está ligado; nada foi feito.", 0);
                }
                var r = _vms.ShutDownCleanly(vm.Product, _options.VmTimeout);
                if (r == null || !r.Success)
                    return VmItem(vm.Product, GameModeOutcome.Failed, $"{label} não desligou: {r?.Detail ?? "sem resposta"}. Nada foi encerrado à força.", 0);
                long freed = plan.Decisions.Where(d => d.Action == GameModeAction.VmShutdown && d.Vm == vm.Product).Sum(d => Math.Max(0, d.Process.MemoryBytes));
                string detail = r.MachinesAffected > 0 ? $"{label} desligado de forma limpa ({r.MachinesAffected} máquina(s))." : $"{label} desligado de forma limpa.";
                if (!string.IsNullOrWhiteSpace(r.Detail)) detail += " " + r.Detail.Trim();
                return VmItem(vm.Product, GameModeOutcome.Closed, detail, freed);
            }, label, null, GameModeAction.VmShutdown) with { Vm = vm.Product };
            if (vm.Product == VmProduct.DockerDesktop && result.Outcome == GameModeOutcome.Failed) dockerFailed = true;
            items.Add(result);
        }

        // ---------------- 2. Pedido normal de fechar ----------------
        var pending = new List<ProcessDecision>();
        foreach (var d in plan.ToAsk)
        {
            if (d?.Process == null || !Claim(d.Process)) continue;
            if (ct.IsCancellationRequested) { items.Add(Item(d, GameModeOutcome.Skipped, "Cancelado antes da vez dele.")); continue; }
            var early = Isolated<GameModeItemResult?>(() =>
            {
                var state = _closer.Inspect(d.Process);
                if (!state.Exists) return Item(d, GameModeOutcome.AlreadyClosed, "Já estava fechado.");
                if (!state.SameIdentity) return Item(d, GameModeOutcome.Skipped, "O número do processo agora pertence a outro programa; nada foi feito.");
                bool asked = _closer.RequestClose(d.Process, d.GracefulExitArgs);
                if (!asked && !d.AllowForce) return Item(d, GameModeOutcome.AskedStillOpen, "Não aceitou o pedido de fechar. Não foi forçado.");
                pending.Add(d);
                return null;
            }, d);
            if (early != null) items.Add(early);
        }

        var clock = Stopwatch.StartNew();
        foreach (var d in pending)
        {
            var result = Isolated(() =>
            {
                var remaining = _options.AskTimeout - clock.Elapsed;
                if (remaining < TimeSpan.Zero || ct.IsCancellationRequested) remaining = TimeSpan.Zero;
                if (_closer.WaitForExit(d.Process, remaining)) return Item(d, GameModeOutcome.Closed, "Fechou pelo pedido normal.", d.Process.MemoryBytes);

                var state = _closer.Inspect(d.Process);
                if (!state.Exists) return Item(d, GameModeOutcome.Closed, "Fechou pelo pedido normal.", d.Process.MemoryBytes);
                if (!state.SameIdentity) return Item(d, GameModeOutcome.Skipped, "O número do processo agora pertence a outro programa; nada foi feito.");
                if (!d.AllowForce)
                    return Item(d, GameModeOutcome.AskedStillOpen, "Recebeu o pedido e continua aberto (pode estar perguntando se deseja salvar). Não foi forçado.");
                if (state.HasVisibleWindow && state.Responding)
                    return Item(d, GameModeOutcome.AskedStillOpen, "Continua com a janela aberta e respondendo (pode estar perguntando se deseja salvar). Não foi forçado.");
                if (ct.IsCancellationRequested) return Item(d, GameModeOutcome.Skipped, "Cancelado antes de encerrar.");
                return Force(d, state.HasVisibleWindow ? "Parou de responder e foi encerrado." : "Saiu da tela sem fechar e foi encerrado.");
            }, d);
            items.Add(result);
        }

        // ---------------- 3. Processos sem janela de listas conhecidas ----------------
        foreach (var d in plan.ToCloseWindowless)
        {
            if (d?.Process == null || !Claim(d.Process)) continue;
            if (ct.IsCancellationRequested) { items.Add(Item(d, GameModeOutcome.Skipped, "Cancelado antes da vez dele.")); continue; }
            items.Add(Isolated(() =>
            {
                var state = _closer.Inspect(d.Process);
                if (!state.Exists) return Item(d, GameModeOutcome.AlreadyClosed, "Já estava fechado.");
                if (!state.SameIdentity) return Item(d, GameModeOutcome.Skipped, "O número do processo agora pertence a outro programa; nada foi feito.");
                if (state.HasVisibleWindow) return Item(d, GameModeOutcome.Skipped, "Abriu uma janela depois do plano; não foi encerrado.");
                if (!d.AllowForce) return Item(d, GameModeOutcome.Skipped, "Fora das listas que podem ser encerradas.");
                if (_closer.RequestClose(d.Process, d.GracefulExitArgs) && _closer.WaitForExit(d.Process, _options.ForceTimeout))
                    return Item(d, GameModeOutcome.Closed, "Fechou pelo pedido normal.", d.Process.MemoryBytes);
                return Force(d, "Processo sem janela encerrado.");
            }, d));
        }

        // ---------------- 4. Etapas finais ----------------
        var steps = RunAfterSteps(ct);
        long freedTotal = items.Where(i => i.Outcome == GameModeOutcome.Closed).Sum(i => Math.Max(0, i.FreedBytes)) + steps.Sum(s => Math.Max(0, s.FreedBytes));
        return new GameModeResult(items, steps, freedTotal, Summarize(items, steps, null, freedTotal));
    }

    private GameModeItemResult Force(ProcessDecision d, string doneText)
    {
        if (!_closer.ForceClose(d.Process)) return Item(d, GameModeOutcome.Failed, "Não foi possível encerrar.");
        bool gone = _closer.WaitForExit(d.Process, _options.ForceTimeout) || !_closer.Inspect(d.Process).Exists;
        return gone
            ? Item(d, GameModeOutcome.Closed, doneText, d.Process.MemoryBytes) with { Forced = true }
            : Item(d, GameModeOutcome.Failed, "Pedido de encerrar enviado, mas o processo continua aberto.") with { Forced = true };
    }

    private IReadOnlyList<GameModeStepResult> RunAfterSteps(CancellationToken ct)
    {
        var results = new List<GameModeStepResult>();
        var byId = new Dictionary<string, GameModeAfterStep>(StringComparer.Ordinal);
        foreach (var s in _afterSteps) if (s != null && !string.IsNullOrWhiteSpace(s.Id)) byId.TryAdd(s.Id, s);

        var order = GameModeSteps.Standard.Select(s => (s.Id, s.Label)).ToList();
        foreach (var s in _afterSteps)
            if (s != null && !order.Any(o => o.Id == s.Id)) order.Add((s.Id, s.Label));

        foreach (var (id, label) in order)
        {
            if (!byId.TryGetValue(id, out var step) || step.Run == null)
            {
                results.Add(new GameModeStepResult(id, label, GameModeStepState.NotConfigured, "Etapa ainda não ligada.", 0));
                continue;
            }
            if (ct.IsCancellationRequested) { results.Add(new GameModeStepResult(id, step.Label, GameModeStepState.Failed, "Cancelado.", 0)); continue; }
            try
            {
                var outcome = step.Run();
                results.Add(outcome == null
                    ? new GameModeStepResult(id, step.Label, GameModeStepState.Failed, "Sem resposta.", 0)
                    : new GameModeStepResult(id, step.Label, outcome.Success ? GameModeStepState.Done : GameModeStepState.Failed, outcome.Detail ?? "", outcome.Success ? Math.Max(0, outcome.FreedBytes) : 0));
            }
            catch (Exception ex)
            {
                results.Add(new GameModeStepResult(id, step.Label, GameModeStepState.Failed, "Falhou: " + ex.Message, 0));
            }
        }
        return results;
    }

    private static T Isolated<T>(Func<T> work, ProcessDecision d) => Isolated(work, Target(d), d.Process.Pid, d.Action);

    private static T Isolated<T>(Func<T> work, string target, int? pid, GameModeAction action)
    {
        try { return work(); }
        catch (Exception ex)
        {
            object failed = new GameModeItemResult(target, pid, action, GameModeOutcome.Failed, "Falhou: " + ex.Message, 0);
            return (T)failed;
        }
    }

    private static string Target(ProcessDecision d)
    {
        string name = string.IsNullOrWhiteSpace(d.Process.Name) ? "processo" : d.Process.Name.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
    }

    private static GameModeItemResult Item(ProcessDecision d, GameModeOutcome outcome, string detail, long freed = 0) =>
        new(Target(d), d.Process.Pid, d.Action, outcome, detail, outcome == GameModeOutcome.Closed ? Math.Max(0, freed) : 0);

    private static GameModeItemResult VmItem(VmProduct product, GameModeOutcome outcome, string detail, long freed) =>
        new(GameModeCatalog.VmLabel(product), null, GameModeAction.VmShutdown, outcome, detail, freed) { Vm = product };

    // ---------------- Resumo ----------------

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        double mb = bytes / 1024d / 1024d;
        return mb >= 1024 ? (mb / 1024).ToString("0.0", PtBr) + " GB" : Math.Round(mb).ToString("0", PtBr) + " MB";
    }

    private static string Summarize(IReadOnlyList<GameModeItemResult> items, IReadOnlyList<GameModeStepResult> steps, string? lead, long freed = 0)
    {
        var parts = new List<string>();
        int closed = items.Count(i => i.Outcome == GameModeOutcome.Closed && i.Vm == null);
        int vms = items.Count(i => i.Outcome == GameModeOutcome.Closed && i.Vm != null);
        int open = items.Count(i => i.Outcome == GameModeOutcome.AskedStillOpen);
        int failed = items.Count(i => i.Outcome == GameModeOutcome.Failed);
        int skipped = items.Count(i => i.Outcome == GameModeOutcome.Skipped);
        int already = items.Count(i => i.Outcome == GameModeOutcome.AlreadyClosed);

        if (closed > 0) parts.Add(closed == 1 ? "1 programa fechado" : $"{closed} programas fechados");
        if (vms > 0) parts.Add(vms == 1 ? "1 máquina virtual desligada" : $"{vms} máquinas virtuais desligadas");
        if (open > 0) parts.Add(open == 1 ? "1 continua aberto (pode estar perguntando se deseja salvar)" : $"{open} continuam abertos (podem estar perguntando se deseja salvar)");
        if (failed > 0) parts.Add(failed == 1 ? "1 falhou" : $"{failed} falharam");
        if (skipped > 0) parts.Add(skipped == 1 ? "1 ignorado" : $"{skipped} ignorados");
        if (already > 0) parts.Add(already == 1 ? "1 já estava fechado" : $"{already} já estavam fechados");

        string text = lead ?? (parts.Count == 0 ? "Modo de Jogo: nada precisou ser fechado." : "Modo de Jogo: " + string.Join(", ", parts) + ".");
        if (freed > 0) text += $" Memória liberada (estimativa): {FormatBytes(freed)}.";
        foreach (var s in steps)
        {
            text += s.State switch
            {
                GameModeStepState.Done => $" {s.Label}: feito.",
                GameModeStepState.Failed => $" {s.Label}: não deu certo.",
                _ => $" {s.Label}: ainda não ligado.",
            };
        }
        return text.Trim();
    }
}
