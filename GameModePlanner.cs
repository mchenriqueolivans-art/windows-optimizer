using System.Globalization;

namespace ResetExplode;

/// <summary>Códigos das regras, para a interface e os testes explicarem cada decisão.</summary>
public sealed class GameMinuteWatch
{
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(1);
    private (int, DateTime?)? _game;
    private int _stable;
    private int _samples;
    public bool Sampling => _game != null && _stable < 3 && _samples < 30;

    public void Track(ProcessSnapshot? game, Func<double?> sample)
    {
        if (game is null) { _game = null; return; }
        if (_game == (game.Pid, game.StartTimeUtc)) return;
        _game = (game.Pid, game.StartTimeUtc);
        _stable = _samples = 0;
        sample();
    }

    public void Sample(double? load)
    {
        if (!Sampling) return;
        _samples++;
        _stable = load is >= 0 and < 40 ? _stable + 1 : 0;
    }

    public TimeSpan NextDelay(TimeSpan elapsed) => TimeSpan.FromMilliseconds(
        Math.Clamp((Duration - elapsed).TotalMilliseconds, 0, Sampling ? 1000 : 5000));
}

public static class GameModeRules
{
    public const string Unreadable = "ilegivel";
    public const string NoGame = "sem-jogo";
    public const string System = "sistema";
    public const string App = "proprio-app";
    public const string Vm = "maquina-virtual";
    public const string VmIdle = "maquina-virtual-parada";
    public const string HypervisorOfGame = "hipervisor-do-jogo";
    public const string OtherSession = "outra-sessao";
    public const string NotOwned = "outro-dono";
    public const string NoPath = "caminho-ilegivel";
    public const string Identity = "identidade-incoerente";
    public const string Impostor = "impostor";
    public const string Windows = "windows";
    public const string ProtectedPrefix = "protegido:";
    public const string Game = "jogo";
    public const string GameTree = "arvore-do-jogo";
    public const string GameLauncher = "launcher-do-jogo";
    public const string UnknownStore = "loja-desconhecida";
    public const string GameJava = "java-do-jogo";
    public const string Browser = "navegador-principal";
    public const string BrowserUnknown = "navegador-desconhecido";
    public const string DiscordCall = "discord-em-chamada";
    public const string DiscordUnknown = "discord-indefinido";
    public const string CommunicatorCall = "comunicador-em-chamada";
    public const string CommunicatorUnknown = "comunicador-indefinido";
    public const string DevListening = "servidor-local";
    public const string DevConsole = "terminal-aberto";
    public const string UpdaterBusy = "atualizador-sem-forcar";
    public const string ObsBusy = "obs-ocupado";
    public const string ObsUnknown = "obs-indefinido";
    public const string ObsHelper = "obs-auxiliar";
    public const string KeptTree = "filho-de-programa-mantido";
    public const string OtherLauncher = "outro-launcher";
    public const string OtherGame = "outro-jogo";
    public const string ClosablePrefix = "lista:";
    public const string Window = "janela";
    public const string NotListed = "fora-das-listas";
}

/// <summary>
/// Decide, para cada processo, se fica aberto, se recebe o pedido de fechar, se é encerrado ou se pertence a uma
/// máquina virtual que será desligada de forma limpa. Função pura: mesma entrada, mesmo plano.
///
/// Modelo de segurança: lista de permissão. Só fecha (a) aplicativo do usuário com janela e (b) processo de lista
/// fechável conhecida. Todo o resto fica aberto. Na dúvida, fica aberto.
///
/// Regra do impostor: um nome de processo do Windows (ex.: svchost.exe) rodando fora da pasta do Windows não é
/// protegido pelo nome, mas também nunca é encerrado à força. Com janela, recebe só o pedido normal de fechar; sem
/// janela, fica aberto. Nos dois casos a decisão sai marcada como suspeita, para a pessoa conferir com o antivírus.
/// Este app não é antivírus, e encerrar por suspeita seria o primeiro passo para encerrar a coisa errada.
/// </summary>
public static class GameModePlanner
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static GameModePlan Plan(GameModeInput? input)
    {
        if (input == null || input.Processes == null || input.Processes.Count == 0)
            return GameModePlan.Empty("Nenhum programa para avaliar.");

        var processes = input.Processes.Where(p => p != null).OrderBy(p => p.Pid).ThenBy(p => p.Name, StringComparer.Ordinal).ToList();

        string? blocked =
            input.Game == null ? "Escolha um jogo para o Modo de Jogo." :
            string.IsNullOrWhiteSpace(input.Game.ExePath) && string.IsNullOrWhiteSpace(input.Game.InstallDir) ? "Não foi possível identificar o executável do jogo escolhido. Nada será fechado." :
            input.SelfPid <= 4 ? "Não foi possível identificar o próprio aplicativo. Nada será fechado." :
            input.CurrentSessionId < 0 ? "Não foi possível identificar a sessão do usuário. Nada será fechado." :
            string.IsNullOrWhiteSpace(input.WindowsDirectory) ? "Não foi possível identificar a pasta do Windows. Nada será fechado." :
            processes.GroupBy(p => p.Pid).Any(g => g.Count() > 1) ? "A lista de programas veio inconsistente. Nada será fechado." :
            null;
        if (blocked != null)
            return new GameModePlan(processes.Select(p => new ProcessDecision(p, GameModeAction.Keep, GameModeRules.NoGame, blocked)).ToList(),
                Array.Empty<VmPlanItem>(), false, blocked);

        var ctx = new Context(input, processes);
        var decisions = processes.Select(ctx.Decide).ToList();
        var vms = ctx.VmPlan();
        return new GameModePlan(decisions, vms, ctx.LowMemory, Summarize(input.Game!, decisions, vms, ctx.LowMemory));
    }

    public static GameModePlan Reopened(GameModePlan original, GameModeResult closed, GameModePlan current, ISet<(int, DateTime?)> visible)
    {
        var done = closed.Items.Where(i => i.Outcome == GameModeOutcome.Closed).Select(i => i.Pid).ToHashSet();
        var paths = original.Decisions.Where(d => done.Contains(d.Process.Pid) && d.Process.StartTimeUtc != null &&
            !string.IsNullOrEmpty(d.Process.ExePath)).Select(d => d.Process.ExePath!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var eligible = current.ToCloseWindowless.Where(d => d.AllowForce && d.Process.StartTimeUtc != null &&
            !visible.Contains((d.Process.Pid, d.Process.StartTimeUtc)) && d.Process.ListensOnTcp == false && !d.Process.HasVisibleWindow && paths.Contains(d.Process.ExePath!) &&
            d.Rule.StartsWith(GameModeRules.ClosablePrefix, StringComparison.Ordinal) &&
            !original.Decisions.Any(old => old.Process.Pid == d.Process.Pid && old.Process.StartTimeUtc == d.Process.StartTimeUtc) &&
            !current.Decisions.Any(other => other.Process.HasVisibleWindow &&
                GameModeCatalog.SamePath(other.Process.ExePath, d.Process.ExePath))).ToArray();
        // Um auxiliar sobrevivente não terá mais a árvore completa. Exigir a identidade capturada
        // antes do fechamento e um segundo plano que não identifique nenhum uso protegido.
        var survivors = new List<ProcessDecision>();
        foreach (var d in original.ToCloseWindowless.Where(x => x.Rule == GameModeRules.ClosablePrefix + "auxiliar" && x.AllowForce))
        {
            var old = d.Process;
            if (old.StartTimeUtc == null || done.Contains(old.Pid) || visible.Contains((old.Pid, old.StartTimeUtc)) ||
                GameModeCatalog.Normalize(old.Name) != "node") continue;
            var parent = original.Decisions.FirstOrDefault(x => x.Process.Pid == old.ParentPid);
            if (parent?.Rule == GameModeRules.ClosablePrefix + "auxiliar")
                parent = original.Decisions.FirstOrDefault(x => x.Process.Pid == parent.Process.ParentPid);
            if (parent == null || !done.Contains(parent.Process.Pid) ||
                parent.Rule != GameModeRules.ClosablePrefix + "assistente") continue;
            var now = current.Decisions.FirstOrDefault(x => x.Process.Pid == old.Pid);
            if (now == null || now.Rule != GameModeRules.NotListed || now.Process.StartTimeUtc != old.StartTimeUtc ||
                now.Process.SessionId != old.SessionId || now.Process.Owner != ProcessOwner.CurrentUser ||
                now.Process.HasVisibleWindow || now.Process.ListensOnTcp != false ||
                !GameModeCatalog.SamePath(now.Process.ExePath, old.ExePath) ||
                current.Decisions.Any(x => x.Process.ParentPid == old.Pid || x.Process.Pid == old.ParentPid ||
                    GameModeCatalog.SamePath(x.Process.ExePath, parent.Process.ExePath))) continue;
            survivors.Add(d with { Process = now.Process });
        }
        return new GameModePlan(eligible.Concat(survivors).ToArray(), Array.Empty<VmPlanItem>(), current.LowMemory, "Aplicativos reabertos");
    }

    private static string Summarize(GameIdentity game, List<ProcessDecision> decisions, IReadOnlyList<VmPlanItem> vms, bool lowMemory)
    {
        int ask = decisions.Count(d => d.Action == GameModeAction.AskToClose);
        int close = decisions.Count(d => d.Action == GameModeAction.CloseWindowless);
        int kept = decisions.Count(d => d.Action == GameModeAction.Keep);
        int suspicious = decisions.Count(d => d.Suspicious);
        var parts = new List<string>();
        if (ask > 0) parts.Add(ask == 1 ? "pedir o fechamento de 1 programa" : $"pedir o fechamento de {ask} programas");
        if (close > 0) parts.Add(close == 1 ? "encerrar 1 processo sem janela" : $"encerrar {close} processos sem janela");
        if (vms.Count > 0) parts.Add("desligar de forma limpa: " + string.Join(", ", vms.Select(v => GameModeCatalog.VmLabel(v.Product))));
        string name = string.IsNullOrWhiteSpace(game.Name) ? "o jogo escolhido" : game.Name.Trim();
        string text = parts.Count == 0
            ? $"Modo de Jogo para {name}: nada precisa ser fechado."
            : $"Modo de Jogo para {name}: {string.Join("; ", parts)}.";
        text += kept == 1 ? " 1 processo fica aberto." : $" {kept.ToString(PtBr)} processos ficam abertos.";
        if (lowMemory) text += " Memória livre baixa: programas de segundo plano também entram.";
        if (suspicious > 0) text += suspicious == 1
            ? " Atenção: 1 processo usa nome do Windows fora da pasta do sistema; ele nunca é forçado. Confira com o antivírus."
            : $" Atenção: {suspicious} processos usam nome do Windows fora da pasta do sistema; eles nunca são forçados. Confira com o antivírus.";
        return text;
    }

    private sealed class Context
    {
        private readonly GameModeInput _in;
        private readonly Dictionary<int, ProcessSnapshot> _byPid;
        private readonly Dictionary<int, List<int>> _children = new();
        private readonly IReadOnlyList<LauncherFamily> _families;
        private readonly bool _keepsJava, _keepsHypervisor, _browserKnown;
        private readonly HashSet<int> _self, _game = new(), _gameTree, _keptRoots = new(), _keptTree;
        private readonly HashSet<VmProduct> _vmEvidence = new();
        private readonly string _gameLabel;
        public bool LowMemory { get; }

        public Context(GameModeInput input, List<ProcessSnapshot> processes)
        {
            _in = input;
            _byPid = processes.ToDictionary(p => p.Pid);
            foreach (var p in processes)
            {
                if (ParentOf(p) is { } parent)
                {
                    if (!_children.TryGetValue(parent.Pid, out var list)) _children[parent.Pid] = list = new List<int>();
                    list.Add(p.Pid);
                }
            }

            _families = GameModeCatalog.FamiliesFor(input.Game);
            _keepsJava = _families.Any(f => f.KeepsJava);
            _keepsHypervisor = _families.Any(f => f.KeepsHypervisor);
            _browserKnown = !string.IsNullOrWhiteSpace(input.DefaultBrowserExe);
            _gameLabel = string.IsNullOrWhiteSpace(input.Game!.Name) ? "jogo escolhido" : input.Game.Name.Trim();
            LowMemory = GameModeCatalog.IsLowMemory(input.TotalMemoryBytes, input.FreeMemoryBytes);

            _self = new HashSet<int> { input.SelfPid };
            _self.UnionWith(Ancestors(input.SelfPid));
            _self.UnionWith(Descendants(new[] { input.SelfPid }));

            foreach (var p in processes)
            {
                string name = GameModeCatalog.Normalize(p.Name);
                if (IsGame(p)) { _game.Add(p.Pid); _keptRoots.Add(p.Pid); continue; }
                if (string.IsNullOrWhiteSpace(p.ExePath)) continue;
                var family = GameModeCatalog.FamilyOfProcess(name, p.ExePath);
                if (family != null && (_families.Count == 0 || _families.Contains(family))) _keptRoots.Add(p.Pid);
                else if (IsDefaultBrowser(p, name)) _keptRoots.Add(p.Pid);
                else if (GameModeCatalog.Discord.Matches(name, p.ExePath) && input.DiscordInCall != DetectionState.No) _keptRoots.Add(p.Pid);
                else if (GameModeCatalog.Communicators.Matches(name, p.ExePath) && input.CommunicatorsInCall != DetectionState.No) _keptRoots.Add(p.Pid);
                else if (GameModeCatalog.Obs.Matches(name, p.ExePath) && input.ObsBusy != DetectionState.No) _keptRoots.Add(p.Pid);
            }

            _gameTree = Descendants(_game);
            foreach (int pid in _game) _gameTree.UnionWith(Ancestors(pid));
            _gameTree.ExceptWith(_game);
            _keptTree = Descendants(_keptRoots);

            foreach (var p in processes)
            {
                var rule = GameModeCatalog.VmRuleOf(GameModeCatalog.Normalize(p.Name), p.ExePath);
                if (rule is { IsEvidenceOfRunning: true }) _vmEvidence.Add(rule.Product);
            }
            // vmmem/vmwp não dizem qual produto está ligado: o controlador confere os dois.
            if (_vmEvidence.Contains(VmProduct.HyperV))
                foreach (var product in GameModeCatalog.GenericVmEvidenceProducts) _vmEvidence.Add(product);
        }

        public IReadOnlyList<VmPlanItem> VmPlan()
        {
            if (_keepsHypervisor) return Array.Empty<VmPlanItem>();
            return GameModeCatalog.VmShutdownOrder.Where(_vmEvidence.Contains)
                .Select(p => new VmPlanItem(p, $"{GameModeCatalog.VmLabel(p)} parece estar em execução; será desligado de forma limpa, nunca encerrado à força."))
                .ToList();
        }

        // ---------------- Parentesco ----------------

        private ProcessSnapshot? ParentOf(ProcessSnapshot p)
        {
            if (p.ParentPid <= 4 || p.ParentPid == p.Pid || !_byPid.TryGetValue(p.ParentPid, out var parent)) return null;
            // PID reaproveitado: um "pai" que nasceu depois do filho não é pai.
            if (p.StartTimeUtc is { } childStart && parent.StartTimeUtc is { } parentStart && parentStart > childStart) return null;
            return parent;
        }

        private HashSet<int> Ancestors(int pid)
        {
            var seen = new HashSet<int>();
            var current = _byPid.GetValueOrDefault(pid);
            while (current != null && ParentOf(current) is { } parent && seen.Add(parent.Pid)) current = parent;
            return seen;
        }

        private HashSet<int> Descendants(IEnumerable<int> roots)
        {
            var seen = new HashSet<int>();
            var queue = new Queue<int>(roots);
            while (queue.Count > 0)
                if (_children.TryGetValue(queue.Dequeue(), out var kids))
                    foreach (int kid in kids)
                        if (seen.Add(kid)) queue.Enqueue(kid);
            return seen;
        }

        /// <summary>Pelo caminho exato, pela pasta do jogo ou — para errar só para o lado seguro — pelo mesmo nome de executável.</summary>
        private bool IsGame(ProcessSnapshot p)
        {
            if (GameModeCatalog.SamePath(p.ExePath, _in.Game!.ExePath) || GameModeCatalog.IsUnder(p.ExePath, _in.Game.InstallDir)) return true;
            string gameExe = GameModeCatalog.FileNameOf(_in.Game.ExePath);
            return gameExe.Length > 0 && GameModeCatalog.Normalize(p.Name) == gameExe;
        }

        /// <summary>
        /// Um terminal que a pessoa acompanha: algum ancestral com janela visível (Windows Terminal, VS Code, cmd...),
        /// fora o Explorer do Windows, ou um console visível (conhost/OpenConsole) aberto pelo próprio processo.
        /// </summary>
        private bool InOpenConsole(ProcessSnapshot p)
        {
            foreach (int pid in Ancestors(p.Pid))
            {
                var ancestor = _byPid[pid];
                bool shell = GameModeCatalog.Normalize(ancestor.Name) == "explorer" && GameModeCatalog.IsUnder(ancestor.ExePath, _in.WindowsDirectory);
                if (ancestor.HasVisibleWindow && !shell) return true;
            }
            return Descendants(new[] { p.Pid }).Select(pid => _byPid[pid])
                .Any(child => child.HasVisibleWindow && GameModeCatalog.ConsoleHosts.Matches(GameModeCatalog.Normalize(child.Name), child.ExePath));
        }

        private bool IsDefaultBrowser(ProcessSnapshot p, string name) =>
            _browserKnown ? GameModeCatalog.SamePath(p.ExePath, _in.DefaultBrowserExe) : IsAnyBrowser(name, p.ExePath);

        private static bool IsAnyBrowser(string name, string? path) =>
            GameModeCatalog.Closable.First(g => g.Id == "navegador").Names.Matches(name, path);

        // ---------------- Decisão ----------------

        private static ProcessDecision Keep(ProcessSnapshot p, string rule, string reason) => new(p, GameModeAction.Keep, rule, reason);

        private static bool Assistant(ProcessSnapshot p)
        {
            var name = GameModeCatalog.Normalize(p.Name);
            if (name is not ("chatgpt" or "claude") || GameModeCatalog.FileNameOf(p.ExePath) != name) return false;
            var package = name == "chatgpt" ? "OpenAI.ChatGPT-Desktop_" : "Claude_";
            var store = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps", package);
            var local = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
            return p.ExePath?.StartsWith(store, StringComparison.OrdinalIgnoreCase) == true ||
                   GameModeCatalog.IsUnder(p.ExePath, local);
        }

        // Um cmd genérico, um Node global ou um servidor não comprovam vínculo com o assistente.
        private bool QuietHelper(ProcessSnapshot p, ProcessSnapshot app)
        {
            bool Quiet(ProcessSnapshot x) => x.StartTimeUtc != null && !x.HasVisibleWindow &&
                x.Owner == ProcessOwner.CurrentUser && x.SessionId == _in.CurrentSessionId &&
                x.ListensOnTcp == false && !_game.Contains(x.Pid) && !_gameTree.Contains(x.Pid) &&
                !_self.Contains(x.Pid) && !_keptTree.Contains(x.Pid);
            bool Node(ProcessSnapshot x) => Quiet(x) && GameModeCatalog.Normalize(x.Name) == "node" &&
                GameModeCatalog.FileNameOf(x.ExePath) == "node" && !_children.ContainsKey(x.Pid) &&
                GameModeCatalog.IsUnder(x.ExePath, System.IO.Path.GetDirectoryName(app.ExePath));
            bool Shell(ProcessSnapshot x) => Quiet(x) && GameModeCatalog.Normalize(x.Name) == "cmd" &&
                GameModeCatalog.SamePath(x.ExePath, System.IO.Path.Combine(_in.WindowsDirectory, "System32", "cmd.exe")) &&
                _children.TryGetValue(x.Pid, out var ids) && ids.Count > 0 && ids.All(id => Node(_byPid[id]));
            if (!Assistant(app) || !Quiet(app) || InOpenConsole(p)) return false;
            var parent = ParentOf(p);
            return parent == app && (Shell(p) || Node(p)) ||
                   parent != null && ParentOf(parent) == app && Shell(parent) && Node(p);
        }

        public ProcessDecision Decide(ProcessSnapshot p)
        {
            string name = GameModeCatalog.Normalize(p.Name);
            string? path = string.IsNullOrWhiteSpace(p.ExePath) ? null : GameModeCatalog.CleanPath(p.ExePath);

            if (p.Pid <= 4 || name.Length == 0) return Keep(p, GameModeRules.Unreadable, "Processo do sistema ou sem nome legível.");
            if (_in.ServiceHosts.ContainsKey(p.Pid))
                return Keep(p, GameModeRules.System, "Processo que executa serviços ativos.");
            if (_self.Contains(p.Pid)) return Keep(p, GameModeRules.App, "É o próprio aplicativo, quem o abriu ou algo aberto por ele.");

            // Máquina virtual: nunca é fechada direto, nem quando o caminho é ilegível (vmmem não tem caminho).
            if (GameModeCatalog.VmRuleOf(name, path) is { } vm)
            {
                string label = GameModeCatalog.VmLabel(vm.Product);
                if (_keepsHypervisor) return Keep(p, GameModeRules.HypervisorOfGame, $"O jogo escolhido é um emulador e usa o hipervisor; {label} não é desligado.");
                if (!_vmEvidence.Contains(vm.Product)) return Keep(p, GameModeRules.VmIdle, $"Serviço do {label}, sem máquina ligada.");
                return new ProcessDecision(p, GameModeAction.VmShutdown, GameModeRules.Vm, $"Pertence ao {label}: o desligamento é limpo, pelo próprio produto.") { Vm = vm.Product };
            }

            if (p.SessionId != _in.CurrentSessionId) return Keep(p, GameModeRules.OtherSession, "Pertence a outra sessão ou a um serviço do Windows.");
            if (p.Owner != ProcessOwner.CurrentUser) return Keep(p, GameModeRules.NotOwned, p.Owner == ProcessOwner.Unknown
                ? "Não foi possível confirmar de quem é o processo." : "Pertence ao sistema ou a outro usuário.");
            if (path == null) return Keep(p, GameModeRules.NoPath, "Não foi possível ler o caminho do executável.");

            if (name is "node" or "cmd" && ParentOf(p) is { } direct &&
                (QuietHelper(p, direct) || ParentOf(direct) is { } root && QuietHelper(p, root)))
                return new ProcessDecision(p, GameModeAction.CloseWindowless, GameModeRules.ClosablePrefix + "auxiliar",
                    "Auxiliar em segundo plano do assistente identificado.") { AllowForce = true };

            bool underWindows = GameModeCatalog.IsUnder(path, _in.WindowsDirectory);
            if (GameModeCatalog.WindowsCore.Matches(name, path) || GameModeCatalog.WindowsCore.Matches(GameModeCatalog.FileNameOf(path), path))
            {
                if (underWindows) return Keep(p, GameModeRules.System, "Processo do Windows.");
                // Impostor: o nome sozinho não protege, mas também nunca autoriza forçar.
                return p.HasVisibleWindow
                    ? new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.Impostor,
                        "Usa o nome de um processo do Windows, mas roda fora da pasta do sistema. Recebe só o pedido normal de fechar; confira com o antivírus.") { Suspicious = true }
                    : Keep(p, GameModeRules.Impostor, "Usa o nome de um processo do Windows, mas roda fora da pasta do sistema. Sem janela, não é encerrado; confira com o antivírus.") with { Suspicious = true };
            }
            if (underWindows) return Keep(p, GameModeRules.Windows, "Componente instalado na pasta do Windows.");

            string fileName = GameModeCatalog.FileNameOf(path);
            if (name.Contains("host", StringComparison.OrdinalIgnoreCase) || fileName.Contains("host", StringComparison.OrdinalIgnoreCase))
                return Keep(p, GameModeRules.System, "Host preservado para evitar interromper componentes em uso.");
            var guard = GameModeCatalog.ProtectedGroupOf(name, path) ?? GameModeCatalog.ProtectedGroupOf(fileName, path);
            if (guard != null) return Keep(p, GameModeRules.ProtectedPrefix + guard.Id, $"Protegido: {guard.Label}.");

            if (_game.Contains(p.Pid)) return Keep(p, GameModeRules.Game, $"É o {_gameLabel} (jogo escolhido).");
            if (_gameTree.Contains(p.Pid)) return Keep(p, GameModeRules.GameTree, $"Abriu o {_gameLabel} ou foi aberto por ele.");

            if (fileName != name) return Keep(p, GameModeRules.Identity, "O nome do processo não confere com o arquivo executável.");

            var family = GameModeCatalog.FamilyOfProcess(name, path);
            if (family != null)
            {
                if (_families.Count == 0) return Keep(p, GameModeRules.UnknownStore, "Não foi possível saber a loja do jogo escolhido; os launchers ficam abertos.");
                if (_families.Contains(family)) return Keep(p, GameModeRules.GameLauncher, $"{family.Label}: precisa ficar aberto com o {_gameLabel}.");
            }
            if (_keepsJava && GameModeCatalog.Java.Matches(name, path)) return Keep(p, GameModeRules.GameJava, $"Java: o {_gameLabel} roda nele.");

            if (IsAnyBrowser(name, path))
            {
                if (!_browserKnown) return Keep(p, GameModeRules.BrowserUnknown, "Não foi possível descobrir o navegador principal; os navegadores ficam abertos.");
                if (GameModeCatalog.SamePath(path, _in.DefaultBrowserExe)) return Keep(p, GameModeRules.Browser, "É o navegador principal.");
            }
            else if (_browserKnown && GameModeCatalog.SamePath(path, _in.DefaultBrowserExe)) return Keep(p, GameModeRules.Browser, "É o navegador principal.");

            if (GameModeCatalog.Discord.Matches(name, path) && _in.DiscordInCall != DetectionState.No)
                return _in.DiscordInCall == DetectionState.Yes
                    ? Keep(p, GameModeRules.DiscordCall, "Discord em chamada de voz.")
                    : Keep(p, GameModeRules.DiscordUnknown, "Não foi possível saber se o Discord está em chamada; fica aberto.");

            if (GameModeCatalog.Communicators.Matches(name, path) && _in.CommunicatorsInCall != DetectionState.No)
                return _in.CommunicatorsInCall == DetectionState.Yes
                    ? Keep(p, GameModeRules.CommunicatorCall, "Há uma chamada de voz aberta num comunicador; fica aberto.")
                    : Keep(p, GameModeRules.CommunicatorUnknown, "Não foi possível saber se há chamada de voz; fica aberto.");

            if (GameModeCatalog.Obs.Matches(name, path))
            {
                if (_in.ObsBusy == DetectionState.Yes) return Keep(p, GameModeRules.ObsBusy, "OBS ao vivo ou gravando.");
                if (_in.ObsBusy == DetectionState.Unknown) return Keep(p, GameModeRules.ObsUnknown, "Não foi possível saber se o OBS está ao vivo ou gravando; fica aberto.");
                if (!p.HasVisibleWindow || !GameModeCatalog.ObsMain.Matches(name, path)) return Keep(p, GameModeRules.ObsHelper, "OBS sem janela ou auxiliar dele: fica aberto.");
                return new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.Window, "OBS parado: recebe o pedido normal de fechar.");
            }

            if (_keptTree.Contains(p.Pid)) return Keep(p, GameModeRules.KeptTree, "Foi aberto por um programa que fica aberto.");

            if (family != null)
            {
                string why = $"{family.Label}: launcher de outra loja.";
                if (family.KeepsHypervisor)
                {
                    // Emulador é máquina virtual: só o pedido normal na janela dele; nunca é encerrado à força.
                    return p.HasVisibleWindow
                        ? new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.OtherLauncher, $"{family.Label}: recebe o pedido normal de fechar e nunca é forçado.")
                        : Keep(p, GameModeRules.NotListed, $"{family.Label} sem janela: é uma máquina virtual, só fecha pelo próprio emulador.");
                }
                if (family.WindowCloseOnly == name)
                    return new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.OtherLauncher, $"{why} Recebe só o pedido normal na janela e nunca é forçado.");
                if (family.GracefulExit is { } exit && exit.Process == name)
                    return new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.OtherLauncher, why) { AllowForce = true, GracefulExitArgs = exit.Args };
                return p.HasVisibleWindow
                    ? new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.OtherLauncher, why) { AllowForce = true }
                    : new ProcessDecision(p, GameModeAction.CloseWindowless, GameModeRules.OtherLauncher, why) { AllowForce = true };
            }

            if (GameModeCatalog.NeverForcedUpdaters.Matches(name, path))
                return p.HasVisibleWindow
                    ? new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.UpdaterBusy, "Atualizador: recebe só o pedido normal de fechar; nunca é encerrado no meio de uma atualização.")
                    : Keep(p, GameModeRules.UpdaterBusy, "Atualizador sem janela: pode estar atualizando; fica aberto.");

            if (KnownGames.Find(name) is { Ambiguous: false } known)
                return p.HasVisibleWindow
                    ? new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.OtherGame, $"Outro jogo aberto: {known.Title}.") { AllowForce = true }
                    : new ProcessDecision(p, GameModeAction.CloseWindowless, GameModeRules.OtherGame, $"Outro jogo em segundo plano: {known.Title}.") { AllowForce = true };

            var other = _in.Library?.FirstOrDefault(g => g != null && GameModeCatalog.IsSpecificGameDirectory(g.InstallDir) && GameModeCatalog.IsUnder(path, g.InstallDir));
            if (other != null)
            {
                if (p.HasVisibleWindow) return new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.OtherGame, $"Outro jogo aberto: {other.Name}.") { AllowForce = true };
                if (LowMemory) return new ProcessDecision(p, GameModeAction.CloseWindowless, GameModeRules.OtherGame, $"Processo de outro jogo ({other.Name}), com pouca memória livre.") { AllowForce = true };
                return Keep(p, GameModeRules.NotListed, $"Processo sem janela na pasta de outro jogo ({other.Name}); só é encerrado com pouca memória livre.");
            }

            if (name is "chatgpt" or "claude")
            {
                bool recognized = Assistant(p);
                if (recognized && !p.HasVisibleWindow && p.StartTimeUtc != null && p.ListensOnTcp == false &&
                    !InOpenConsole(p) && !Descendants(new[] { p.Pid }).Any(id => id != p.Pid &&
                        (_byPid[id].HasVisibleWindow || _byPid[id].ListensOnTcp != false ||
                         (!GameModeCatalog.SamePath(_byPid[id].ExePath, path) && !QuietHelper(_byPid[id], p)))))
                    return new ProcessDecision(p, GameModeAction.CloseWindowless, GameModeRules.ClosablePrefix + "assistente",
                        "Assistente em segundo plano identificado na pasta do aplicativo.") { AllowForce = true };
                if (!p.HasVisibleWindow) return Keep(p, GameModeRules.NotListed, "Origem ou atividade do assistente não confirmada.");
            }

            var group = GameModeCatalog.ClosableGroupOf(name, path, LowMemory);
            if (group != null)
            {
                string rule = GameModeRules.ClosablePrefix + group.Id;
                if (p.HasVisibleWindow)
                {
                    bool force = group.Id != "vm-frontend" && (group.Id != "dev" || p.ListensOnTcp == false && !InOpenConsole(p));
                    return new ProcessDecision(p, GameModeAction.AskToClose, rule, force
                        ? $"{group.Label}: pode ser encerrado após o pedido de fechar."
                        : $"{group.Label}: recebe só o pedido normal de fechar.") { AllowForce = force };
                }
                if (group.Id == "vm-frontend") return Keep(p, GameModeRules.NotListed, $"{group.Label} sem janela: fica aberta.");
                if (group.Id == "dev")
                {
                    // Regra do dono: ferramenta de programação sem janela fecha — mas nunca um servidor local em escuta
                    // (bot, API, kernel do Jupyter) nem algo rodando num terminal que a pessoa tem aberto (auditoria I9).
                    if (p.ListensOnTcp != false)
                        return Keep(p, GameModeRules.DevListening, p.ListensOnTcp == true
                            ? "Tem uma porta de rede em escuta (servidor local); fica aberto."
                            : "Não foi possível saber se é um servidor local; fica aberto.");
                    if (InOpenConsole(p)) return Keep(p, GameModeRules.DevConsole, "Roda num terminal aberto; fica aberto.");
                    if (name is "node" or "nodejs")
                        return Keep(p, GameModeRules.NotListed, "Tarefa do Node sem origem de aplicativo confirmada.");
                }
                return new ProcessDecision(p, GameModeAction.CloseWindowless, rule, $"{group.Label} sem janela.") { AllowForce = true };
            }

            if (p.HasVisibleWindow)
                return new ProcessDecision(p, GameModeAction.AskToClose, GameModeRules.Window,
                    "Programa com janela aberta. Se não fechar no prazo, será encerrado mesmo com trabalho não salvo.") { AllowForce = true };

            return Keep(p, GameModeRules.NotListed, "Sem janela e fora das listas conhecidas: fica aberto.");
        }
    }
}

/// <summary>Junta as leituras do Windows numa entrada para o planejador. Qualquer falha vira "desconhecido" ou lista vazia.</summary>
public static class GameModeInputCollector
{
    public static GameModeInput Collect(GameIdentity? game, IProcessSource processes, IDefaultBrowser browser, IVoiceCallDetector voice, IStreamingDetector streaming,
        int selfPid, int currentSessionId, long totalMemoryBytes, long freeMemoryBytes, string windowsDirectory, IReadOnlyList<GameIdentity>? library = null)
    {
        IReadOnlyList<ProcessSnapshot> list;
        try { list = processes.Snapshot() ?? Array.Empty<ProcessSnapshot>(); } catch { list = Array.Empty<ProcessSnapshot>(); }

        string? browserExe = null;
        try { browserExe = browser.ExecutablePath(); } catch { }

        var discord = DetectionState.Unknown;
        try { discord = voice.DiscordInCall(list); } catch { }

        var communicators = DetectionState.Unknown;
        try { communicators = voice.CommunicatorsInCall(list); } catch { }

        var obs = DetectionState.Unknown;
        try { obs = streaming.ObsLiveOrRecording(list); } catch { }

        return new GameModeInput
        {
            Processes = list, Game = game, Library = library ?? Array.Empty<GameIdentity>(), DefaultBrowserExe = browserExe,
            DiscordInCall = discord, CommunicatorsInCall = communicators, ObsBusy = obs, TotalMemoryBytes = totalMemoryBytes, FreeMemoryBytes = freeMemoryBytes,
            SelfPid = selfPid, CurrentSessionId = currentSessionId, WindowsDirectory = windowsDirectory,
        };
    }
}

/// <summary>Regras puras dos detectores: a parte que decide fica aqui e é testada; a parte que lê o Windows só entrega as evidências.</summary>
public static class GameModeDetectionRules
{
    /// <summary>
    /// Discord em chamada. Captura ativa (microfone aberto pelo Discord) = sim. Sem captura mas com áudio saindo = desconhecido
    /// (pode ser chamada com o microfone mudo). Qualquer leitura que falhou = desconhecido. Só responde "não" com as duas leituras limpas.
    /// </summary>
    public static DetectionState DiscordInCall(bool discordRunning, bool? captureSessionActive, bool? renderSessionActive) =>
        VoiceCall(discordRunning, captureSessionActive, renderSessionActive);

    /// <summary>A mesma regra para qualquer comunicador (Teams, Zoom, Skype, WhatsApp, Telegram, Signal, Slack).</summary>
    public static DetectionState VoiceCall(bool running, bool? captureSessionActive, bool? renderSessionActive)
    {
        if (!running) return DetectionState.No;
        if (captureSessionActive == true) return DetectionState.Yes;
        if (captureSessionActive == null || renderSessionActive == null) return DetectionState.Unknown;
        return renderSessionActive == true ? DetectionState.Unknown : DetectionState.No;
    }

    /// <summary>
    /// OBS ao vivo ou gravando. Sim: auxiliar de gravação aberto, conexão RTMP (porta 1935) do OBS ou arquivo de gravação em uso.
    /// Desconhecido: alguma leitura falhou, ou o OBS tem conexão TLS aberta (pode ser RTMPS ou só a API do serviço).
    /// </summary>
    public static DetectionState ObsLiveOrRecording(bool obsRunning, bool? recordingHelperRunning, bool? rtmpConnection, bool? tlsConnection, bool? recordingFileInUse)
    {
        if (!obsRunning) return DetectionState.No;
        if (recordingHelperRunning == true || rtmpConnection == true || recordingFileInUse == true) return DetectionState.Yes;
        if (recordingHelperRunning == null || rtmpConnection == null || tlsConnection == null || recordingFileInUse == null) return DetectionState.Unknown;
        return tlsConnection == true ? DetectionState.Unknown : DetectionState.No;
    }

    /// <summary>Extrai o executável de uma linha de comando do registro (ex.: "C:\...\chrome.exe" --single-argument %1).</summary>
    public static string? ExecutableFromCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        string c = command.Trim();
        string candidate;
        if (c.StartsWith('"'))
        {
            int end = c.IndexOf('"', 1);
            if (end < 0) return null;
            candidate = c[1..end];
        }
        else
        {
            int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe < 0) return null;
            candidate = c[..(exe + 4)];
        }
        candidate = candidate.Trim();
        bool rooted = candidate.Length > 3 && candidate[1] == ':' && candidate[2] == '\\';
        return rooted && candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }
}

/// <summary>
/// Leitura pura da saída das ferramentas de máquina virtual. Nada lido aqui vira linha de comando como texto:
/// os ids do VirtualBox são relidos como <see cref="Guid"/> e os caminhos do VMware precisam ser absolutos, terminar em
/// ".vmx" e não conter aspas nem quebras de linha (quem chama ainda confere se o arquivo existe).
/// </summary>
public static class GameModeVmText
{
    /// <summary>Retorno do <c>Msvm_ComputerSystem.RequestStateChange</c>: 0 = feito, 4096 = tarefa iniciada; o resto é recusa.</summary>
    public static bool HyperVAccepted(uint returnValue) => returnValue is 0 or 4096;

    /// <summary>Linhas de "VBoxManage list runningvms": "Nome" {uuid}.</summary>
    public static IReadOnlyList<Guid> VirtualBoxRunningIds(string? output)
    {
        var ids = new List<Guid>();
        if (string.IsNullOrWhiteSpace(output)) return ids;
        foreach (var raw in output.Split('\n'))
        {
            string line = raw.Trim();
            int open = line.LastIndexOf('{'), close = line.LastIndexOf('}');
            if (open < 0 || close != line.Length - 1 || close - open != 37) continue;
            if (Guid.TryParseExact(line[(open + 1)..close], "D", out var id) && !ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }

    /// <summary>Saída de "vmrun list": primeira linha "Total running VMs: N", depois um caminho .vmx por linha.</summary>
    public static IReadOnlyList<string> VmwareRunningVmx(string? output)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(output)) return list;
        foreach (var raw in output.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length < 8 || line.IndexOfAny(new[] { '"', '\r', '\n', '\0', '|', '<', '>' }) >= 0) continue;
            bool rooted = char.IsLetter(line[0]) && line[1] == ':' && line[2] == '\\';
            if (!rooted || !line.EndsWith(".vmx", StringComparison.OrdinalIgnoreCase) || line.Contains("..", StringComparison.Ordinal)) continue;
            if (!list.Contains(line, StringComparer.OrdinalIgnoreCase)) list.Add(line);
        }
        return list;
    }
}
