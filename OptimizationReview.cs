namespace ResetExplode;

internal sealed record ReviewedSetting(string Title, ChangeTarget Target, ChangeValue Before, ChangeValue Desired, bool Drift, string JournalKey);

internal static class OptimizationReview
{
    // Mesmos valores finais do catálogo 2.1. Nada é executado a partir de um caminho vindo do diário.
    private const string Windows = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\";
    private const string Delivery = Windows + "ContentDeliveryManager";
    private const string Advanced = Windows + @"Explorer\Advanced";
    private const string Bar = @"HKEY_CURRENT_USER\Software\Microsoft\GameBar";
    private const string Capture = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string Store = @"HKEY_CURRENT_USER\System\GameConfigStore";
    private const string Policy = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\GameDVR";
    private static ChangeTarget User(string path, string name) => new(ChangeKind.RegistryValue, path, name);
    private static readonly ChangeTarget Auto = User(Bar,"AutoGameModeEnabled"), Allow = User(Bar,"AllowAutoGameMode"),
        Dvr = User(Store,"GameDVR_Enabled"), App = User(Capture,"AppCaptureEnabled"), Background = User(Capture,"HistoricalCaptureEnabled"),
        Block = new(ChangeKind.PolicyValue,Policy,"AllowGameDVR");

    public static List<ReviewedSetting> Inspect(ISystemStateAccessor reader, IEnumerable<ChangeEntry> entries, string? sid)
    {
        var rules = new (ChangeTarget Target, string Data, string Label)[]
        {
            (Auto,"1","Modo de Jogo"), (Allow,"1","Modo de Jogo"),
            (Dvr,"0","Gravação de jogos"), (App,"0","Gravação de jogos"), (Background,"0","Gravação em segundo plano"),
            (User(Bar,"ShowStartupPanel"),"0","Painel da Barra de Jogo"),
            (User(Bar,"UseNexusForGameBarEnabled"),"0","Atalho da Barra de Jogo"),
            (User(Windows + @"Themes\Personalize","EnableTransparency"),"0","Transparência"),
            (User(Advanced,"TaskbarAnimations"),"0","Animações da barra de tarefas"),
            (User(Advanced,"ListviewAlphaSelect"),"0","Efeito de seleção"),
            (User(Advanced,"ListviewShadow"),"0","Sombras dos ícones"),
            (User(Delivery,"SubscribedContent-338388Enabled"),"0","Sugestões do Windows"),
            (User(Delivery,"SubscribedContent-338389Enabled"),"0","Sugestões do Windows"),
            (User(Delivery,"SubscribedContent-353694Enabled"),"0","Sugestões do Windows"),
            (User(Delivery,"SystemPaneSuggestionsEnabled"),"0","Sugestões do Windows"),
            (User(Delivery,"SilentInstalledAppsEnabled"),"0","Instalação automática de apps sugeridos"),
            (User(Windows + "AdvertisingInfo","Enabled"),"0","ID de publicidade"),
            (new(ChangeKind.PolicyValue, CatalogTargets.EdgePolicy,"StartupBoostEnabled"),"0","Pré-inicialização do Edge")
        };
        var values = rules.Select(r => r.Target).Append(Block).ToDictionary(t => t,reader.Read);
        var changes = new List<ReviewedSetting>();
        bool Is(ChangeTarget t, string data) => values[t] == ChangeValue.Of(data, ChangeDataKinds.DWord);
        foreach (var (target,data,label) in rules)
        {
            var actual = values[target];
            var desired = ChangeValue.Of(data, ChangeDataKinds.DWord);
            if (actual == desired || actual.Exists && !Is(target,"0") && !Is(target,"1")) continue;
            // Nunca substituir uma política imposta por outro administrador.
            if (target.Kind == ChangeKind.PolicyValue && actual.Exists) continue;
            var key = target.ForUser(sid).Key;
            var old = entries.LastOrDefault(e => e.Target.Key == key);
            bool drift = old is { Status: ChangeStatus.Applied } && old.Applied == desired &&
                (old.ActionId.StartsWith("2.1.", StringComparison.Ordinal) || old.ActionId is "1.6.edge" or "revisao" or
                    "1.5.transparencia" or "1.5.animacoes" or "1.5.sombras" or "1.6.sugestoes");
            bool conflict = (target == Allow && Is(Auto,"1") && Is(Allow,"0")) ||
                (target == App || target == Background || target == Dvr) && Is(target,"1") &&
                (Is(Block,"0") || Is(Dvr,"0") || target == Background && Is(App,"0"));
            if (conflict || drift) changes.Add(new(label, target, actual, desired, drift, key));
        }
        return changes;
    }

    public static void Apply(List<ReviewedSetting> items, ISystemStateAccessor accessor, ChangeRecorder recorder)
    {
        if (recorder.Journal is not { } journal || items.Count == 0) throw new InvalidOperationException("Histórico indisponível.");
        if (items.Any(i => accessor.Read(i.Target) != i.Before))
            throw new InvalidOperationException("O estado mudou. Confira novamente.");

        var previous = journal.Load().Entries;
        var attempted = new Stack<ReviewedSetting>();
        bool started = false;
        try
        {
            recorder.Run(items.Select(i => new PlannedChange("revisao",i.Title,i.Target,i.Before)).ToArray(), () =>
            {
                started = true;
                foreach (var item in items)
                {
                    if (accessor.Read(item.Target) != item.Before) throw new InvalidOperationException("O estado mudou. Verifique novamente.");
                    attempted.Push(item); // A gravação pode falhar depois de alterar o valor.
                    accessor.Write(item.Target,item.Desired);
                    if (accessor.Read(item.Target) != item.Desired) throw new InvalidOperationException("O Windows não confirmou o ajuste.");
                }
                if (items.Any(i => accessor.Read(i.Target) != i.Desired))
                    throw new InvalidOperationException("Um ajuste mudou durante a aplicação.");
            }, accessor);
        }
        catch (Exception error) when (started)
        {
            // O estado antes do lote pode diferir do original guardado pelo Desfazer.
            var revert = items.ToDictionary(i => i.JournalKey);
            var failed = new List<string>();
            foreach (var item in attempted)
            {
                try
                {
                    if (accessor.Read(item.Target) != item.Desired) continue; // Não sobrescrever mudanças externas.
                    accessor.Write(item.Target, item.Before);
                    if (accessor.Read(item.Target) != item.Before) throw new InvalidOperationException();
                }
                catch
                {
                    failed.Add(item.Title);
                    revert.Remove(item.JournalKey); // Deixar o registro para uma nova tentativa pelo Desfazer.
                }
            }

            // ChangeRecorder confirma inclusive após falha. Não atribuir ao HIDRA um valor externo
            // nem perder a referência do ajuste original quando a reaplicação foi desfeita.
            try
            {
                journal.Update(current =>
                {
                    foreach (var e in current)
                        if (revert.TryGetValue(e.Target.Key, out var item) && (e.ActionId != "revisao" || e.Title != item.Title))
                            revert.Remove(e.Target.Key);
                    return current.Where(e => !revert.ContainsKey(e.Target.Key))
                        .Concat(previous.Where(e => revert.ContainsKey(e.Target.Key))).OrderBy(e => e.Sequence);
                });
            }
            catch (Exception historyError)
            {
                throw new InvalidOperationException("Confira os ajustes. Não foi possível atualizar o histórico da reversão.",
                    new AggregateException(error, historyError));
            }
            if (failed.Count != 0)
                throw new InvalidOperationException("Reversão incompleta. Confira no Desfazer os ajustes de " +
                    string.Join(", ", failed.Distinct()) + ".", error);
            throw;
        }
    }
}
