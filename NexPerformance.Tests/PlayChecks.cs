using ResetExplode;
using static RestoreTestData;

internal static class PlayChecks
{
    public static void Run(Action<bool,string> check, string root)
    {
        var durations = new DriverDurations();
        var images = new Dictionary<ulong,(int Size,string Name)> { [100] = (20,"first.sys") };
        foreach (var invalid in new[]{double.NaN,double.PositiveInfinity,-1}) durations.Add(invalid,100,images);
        check(durations.Summary("DPC").Contains("sem amostra"), "Ignore invalid ETW durations");
        durations.Add(0.99,100,images);
        check(!durations.Summary("DPC").Contains("Chamadas"),"No false count below 1 ms");
        durations.Add(3.19,119,images);
        images[100] = (20,"next.sys");
        durations.Add(1,100,images);
        durations.Add(1.1,110,images);
        durations.Add(1.2,120,images);
        var peaks = durations.Summary("DPC");
        check(peaks.Contains("first.sys") && peaks.Contains("next.sys (2×)") && peaks.Contains("Chamadas ≥ 1 ms · 4"),
            "Peak survives image reuse, upper bound excluded, threshold inclusive");
        var unknown = new DriverDurations();
        unknown.Add(2.5,120,images);
        check(unknown.Summary("ISR").Contains("driver não identificado"),"Never guess missing ISR driver");

        var start = new DriverCounters(10,10,10,10);
        var report = start.Summary(new(10000010,20010,15010,512));
        check(report.Contains($"{0.2:F2}%") && report.Contains($"{0.15:F2}%") && report.Contains("502/s"), "Counter rates use elapsed time");
        check(start.Summary(start) == "" && start.Summary(new(20,0,11,11)) == "", "Ignore invalid counter intervals");
        var sample = new PlaySample();
        sample.AddZone("_Total", 0);
        check(sample.Thermal.Contains("indisponível"), "No thermal coverage");
        sample.AddZone("CPU", 100);
        check(sample.Thermal.StartsWith("Sem"), "Full thermal limit");
        sample.AddZone("CPU", 75);
        check(sample.Thermal.Contains("CPU"), "Reduced thermal limit");
        var date = T0.UtcDateTime;
        sample.Add(new() { [(1,date)] = new("A",TimeSpan.Zero,0), [(2,date)] = new("B",TimeSpan.Zero,0) },
            new() { [(1,date)] = new("A",TimeSpan.FromSeconds(1),1048576),
                    [(2,date.AddSeconds(1))] = new("B",TimeSpan.FromSeconds(2),0) });
        check(sample.Summary(2,2).Contains($"A {25:F1}%") && !sample.Summary(2,2).Contains($"B {50:F1}%"), "CPU excludes recycled PID");

        var transparency = new ChangeTarget(ChangeKind.RegistryValue,
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency");
        var machine = new FakeSystemState();
        machine[transparency] = Dword(1);
        var entry = Applied("1.5.transparencia",transparency.ForUser(UserSid),Dword(1),Dword(0));
        check(OptimizationReview.Inspect(machine,[],UserSid).Count == 0, "Preserve preferences without history");
        var repairs = OptimizationReview.Inspect(machine,[entry],UserSid);
        check(repairs.Single().Drift && repairs.Single().Target == transparency, "Recognize reverted transparency for this account");
        machine[transparency] = ChangeValue.Missing;
        var log = new ChangeJournal(Path.Combine(root,"stale-repair"));
        try { OptimizationReview.Apply(repairs,machine,new ChangeRecorder(log,machine,()=>T0,UserSid)); }
        catch (InvalidOperationException) { }
        check(machine.Writes.Count == 0, "No writes after preference changes during confirmation");

        CheckBatchRecovery(check, root);

        static ChangeTarget Plan(string key)
        {
            var (group,setting) = CatalogTargets.PowerSettings[key];
            return new(ChangeKind.PowerSetting,CatalogTargets.PowerSettingLocation(CatalogTargets.HighPerformanceScheme,group,setting),"AC");
        }
        var allow = RestoreAllowList.ForApp(Path.Combine(root,"option-q"));
        int index = 0;
        foreach (var target in new ChangeTarget[] { new(ChangeKind.DeviceOption,"compression"),
            new(ChangeKind.DeviceOption,"fast-start"), new(ChangeKind.DeviceOption,Guid.NewGuid().ToString(),"*EEE"),
            new(ChangeKind.DeviceOption,Guid.NewGuid().ToString(),"*SelectiveSuspend"), Plan("usb-seletiva"), Plan("wifi") })
        foreach (string initial in target == Plan("wifi") ? new[]{"0","1","2","3"} : new[]{"0","1"})
        {
            var state = new FakeSystemState();
            var original = state[target] = ChangeValue.Of(initial);
            var journal = new ChangeJournal(Path.Combine(root,"option-"+index++));
            var recorder = new ChangeRecorder(journal,state,()=>T0,UserSid);
            void Toggle(bool supported = true) => DeviceOptionChange.Toggle(target,state[target],"opcao",recorder,state,journal.Load().Entries,()=>supported);
            bool Refused(bool supported)
            {
                try { Toggle(supported); return false; }
                catch (InvalidOperationException) { return true; }
            }
            check(Refused(false) && state.Writes.Count == 0,"Unavailable device blocked");
            Toggle();
            check(state[target].Data == (initial == "0" ? "1" : "0") && allow.Reject(target,original) == null,"Toggle and whitelist "+target);
            Toggle();
            check(state[target] == original && journal.Load().Entries.Count == 0,"Toggle back "+target);
            Toggle();
            var result = new RestoreEngine(journal,state,()=>T0,allow).Run("teste");
            check(result.Succeeded && state[target] == original,"Restore "+target);
            state.IgnoreWritesFor.Add(target.Key);
            check(Refused(true),"Unconfirmed device write rejected");
        }
    }

    private static void CheckBatchRecovery(Action<bool,string> check, string root)
    {
        var mode = new ChangeTarget(ChangeKind.RegistryValue,@"HKEY_CURRENT_USER\Software\Microsoft\GameBar","AllowAutoGameMode");
        var capture = new ChangeTarget(ChangeKind.RegistryValue,@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR","AppCaptureEnabled");
        var background = capture with { Name = "HistoricalCaptureEnabled" };
        foreach (string scenario in new[] { "denied", "external", "undo-denied", "ignored", "late-change" })
        {
            var machine = new FakeSystemState();
            machine[mode with { Name = "AutoGameModeEnabled" }] = Dword(1);
            machine[mode] = Dword(0);
            machine[new ChangeTarget(ChangeKind.RegistryValue,@"HKEY_CURRENT_USER\System\GameConfigStore","GameDVR_Enabled")] = Dword(0);
            machine[capture] = Dword(1);
            machine[background] = Dword(1);
            var journal = new ChangeJournal(Path.Combine(root,"review-"+scenario));
            journal.Append(Applied("2.1.gravacao",capture.ForUser(UserSid),ChangeValue.Missing,Dword(0)));
            var original = journal.Load().Entries;
            var items = OptimizationReview.Inspect(machine,original,UserSid);
            check(items.Select(i => i.Target).SequenceEqual(new[] { mode, capture, background }), "Mixed conflict and drift batch");
            machine.BeforeWrite = target =>
            {
                if (target != background) return;
                if (scenario == "undo-denied") machine.FailWritesFor.Add(capture.Key);
                if (scenario is "external" or "late-change") machine[mode] = ChangeValue.Missing;
                if (scenario == "ignored") machine.IgnoreWritesFor.Add(background.Key);
                else if (scenario != "late-change") machine.FailWritesFor.Add(background.Key);
            };
            Exception? failure = null;
            try { OptimizationReview.Apply(items,machine,new ChangeRecorder(journal,machine,()=>T0,UserSid)); }
            catch (Exception ex) { failure = ex; }
            check(failure != null && machine[background] == Dword(1), "Reject incomplete batch "+scenario);
            check(machine[mode] == (scenario is "external" or "late-change" ? ChangeValue.Missing : Dword(0)),
                "Undo only own writes, preserve external changes "+scenario);
            var after = journal.Load().Entries;
            if (scenario == "undo-denied")
            {
                check(failure?.Message.Contains("Reversão incompleta") == true && machine[capture] == Dword(0) &&
                    after.Single().Before == ChangeValue.Missing && after.Single().Applied == Dword(0),
                    "Failed reversal remains available for global restore");
            }
            else
            {
                check(machine[capture] == Dword(1) && after.SequenceEqual(original),
                    "Restore pre-batch state and exact previous history "+scenario);
                if (scenario == "denied")
                    check(machine.Writes.SequenceEqual(new[] { mode.Key, capture.Key, capture.Key, mode.Key }), "Rollback in reverse write order");
            }
        }
    }
}
