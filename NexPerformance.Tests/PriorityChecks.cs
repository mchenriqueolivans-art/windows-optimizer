using HIDRA;
using P = System.Diagnostics.ProcessPriorityClass;

internal static class PriorityChecks
{
    public static void Run(Action<bool, string> check, IReadOnlyList<string> package)
    {
        const long gib = 1024L * 1024 * 1024;
        var profile = TweakTestData.Desktop("NVIDIA");
        var priority = TweakCatalog.All(profile).SelectMany(s => s.Items).Single(i => i.Id == "prioridade-cs2.exe");
        foreach (var (ram, threads, preserve) in new[] {
            (4*gib, 8, true), (32*gib, 2, true), (8*gib, 4, true), (8*gib+1, 4, false),
            (8*gib, 6, false), (16*gib, 8, false), (0L, 12, true), (16*gib, 0, true) })
        {
            check(GamePriority.Preserve(ram,threads) == preserve, $"Game Mode hardware guard: {ram}, {threads}");
            var example = profile with { RamBytes = ram, LogicalProcessors = threads };
            check((priority.Precondition(example) != null) == preserve, "Persistent game priority follows hardware guard");
        }
        foreach (bool preserve in new[] { true, false })
        {
            foreach (var level in new[] { P.Normal, P.BelowNormal, P.Idle })
                check(GamePriority.Target(level, preserve) == (preserve ? (P?)null : P.AboveNormal), "Normal/lower priority respects available hardware");
            check(GamePriority.Target(P.RealTime,preserve) == P.High, "Real time always drops to High");
            check(GamePriority.Target(P.High,preserve) == null && GamePriority.Target(P.AboveNormal,preserve) == null,
                "Preserve High and Above normal");
        }
        var start = DateTime.UtcNow;
        var game = new ProcessSnapshot(200,Path.GetFileName(package[0]),package[0],12,true,2,0)
            { Owner = ProcessOwner.CurrentUser, StartTimeUtc = start };
        var session = new GamePrioritySession(package, true, 2);
        var calls = 0;
        GamePriorityOutcome Simulate(ProcessSnapshot p, bool preserve)
        {
            calls++;
            check(p.Pid == game.Pid && preserve, "Only the chosen game and no boost on low-end hardware");
            return calls == 1 ? GamePriorityOutcome.Kept : GamePriorityOutcome.Lowered;
        }
        check(!session.Observe([game with { Owner = ProcessOwner.OtherUser }, game with { SessionId = 3 },
            game with { StartTimeUtc = null }, game with { ExePath = @"C:\Other\" + game.Name }], Simulate)
            && calls == 0, "Skip other owners, sessions, unknown identity or same filename outside game");
        check(session.Observe([game],Simulate) && session.Summary.Contains("mantida"), "Default kept on limited PC");
        check(session.Observe([game],Simulate) && session.Summary.Contains("Tempo real"), "Game self-promotion after startup still corrected");
        check(!session.Observe([game],Simulate) && calls == 2, "No repeated write to corrected process");
        check(session.Observe([game with {StartTimeUtc = start.AddSeconds(2)}],Simulate), "Reused PID is a separate instance");
        var full = new GamePrioritySession(package,false,2);
        check(full.Observe([game],(_,keep) => keep ? GamePriorityOutcome.Kept : GamePriorityOutcome.Raised) &&
            full.Summary.Contains("Acima do normal"), "Usual game gets the boost");
        check(!full.Observe([game],(_,keep) => keep ? GamePriorityOutcome.Kept : GamePriorityOutcome.Raised),
            "No repeated boost after initial application");
        check(full.Observe([game with { Pid = 210, ExePath = package[1] }],(_,_) => GamePriorityOutcome.Denied)
            && full.Summary.Contains("Não foi possível"), "Partial denial is not hidden by another success");

        foreach (var (from, to) in new (P, P?)[] { (P.RealTime, P.High), (P.High, P.AboveNormal), (P.AboveNormal, P.Normal),
            (P.Normal, P.BelowNormal), (P.BelowNormal, P.Idle), (P.Idle, null) })
        {
            check(GamePriority.BackgroundTarget(from, false) == to, $"Open app drops exactly one level: {from}");
            check(GamePriority.BackgroundTarget(from, true) == (from == P.Idle ? (P?)null : P.Idle), $"Spotify goes to the minimum: {from}");
        }
        ProcessSnapshot App(int pid, string name, string path) => new(pid, name, path, 12, true, 2, 0)
            { Owner = ProcessOwner.CurrentUser, StartTimeUtc = start };
        var discord = App(301, "Discord.exe", @"C:\Users\a\AppData\Local\Discord\app-1\Discord.exe");
        var spotify = App(302, "Spotify.exe", @"C:\Users\a\AppData\Roaming\Spotify\Spotify.exe");
        var lowered = new List<(int, bool)>();
        var background = new BackgroundPrioritySession(package, null, 2);
        var open = new[] { game, discord, spotify,
            App(303, "obs64.exe", @"C:\Program Files\obs-studio\bin\64bit\obs64.exe"),
            App(304, "steam.exe", @"C:\Program Files (x86)\Steam\steam.exe"),
            App(305, "explorer.exe", @"C:\Windows\explorer.exe"),
            App(306, "EasyAntiCheat.exe", @"C:\Program Files (x86)\EasyAntiCheat\EasyAntiCheat.exe"),
            App(307, "Desconhecido.exe", @"C:\Apps\Desconhecido.exe"),
            discord with { Pid = 308, Owner = ProcessOwner.OtherUser }, discord with { Pid = 309, SessionId = 3 } };
        background.Observe(open, (p, music) => lowered.Add((p.Pid, music)));
        check(lowered.SequenceEqual(new[] { (301, false), (302, true) }),
            "Only common open apps are lowered: never the game, OBS, launcher, Windows, anti-cheat or unknown programs");
        background.Observe(open, (p, music) => lowered.Add((p.Pid, music)));
        check(lowered.Count == 2, "Each open app is lowered only once");
        var chrome = App(310, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe");
        check(background.Eligible(chrome) && !new BackgroundPrioritySession([chrome.ExePath!], null, 2).Eligible(chrome),
            "The browser is not lowered when the game runs in it");
    }
}
