using System.Text.Json;
using ResetExplode;

/// <summary>Telemetria opcional (dono, 14 Dez 2026): desligada por padrão, privacidade, limites e só o que é novo.</summary>
static class TelemetryChecks
{
    public static void Run(Action<bool, string> check)
    {
        var settings = new AppSettings();
        check(!settings.Telemetry && settings.TelemetryLastSentUtc is null, "Telemetry is OFF by default and has never sent");

        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        check(!Telemetry.Due(false, null, now, force: true), "Telemetry off never sends, not even forced");
        check(Telemetry.Due(true, null, now), "Telemetry on sends the first time");
        check(!Telemetry.Due(true, now.AddHours(-1), now), "Telemetry waits 6 hours between sends");
        check(Telemetry.Due(true, now.AddHours(-7), now), "Telemetry sends again after 6 hours");
        check(Telemetry.Due(true, now.AddHours(-1), now, force: true), "Turning telemetry on sends at once");
        check(Telemetry.Due(true, now.AddDays(3), now), "A last-sent date in the future (clock changed) does not block forever");

        // Privacidade.
        var scrubbed = Telemetry.Scrub(@"Falha em C:\Users\Furmiga Gamer\AppData\x.txt, conta S-1-5-21-111-222-333-1001, PC FURMIGA-PC, usuário furmiga gamer",
            "Furmiga Gamer", "FURMIGA-PC");
        check(!scrubbed.Contains("Furmiga", StringComparison.OrdinalIgnoreCase) && !scrubbed.Contains("111-222-333-1001")
              && scrubbed.Contains(@"C:\Users\<usuario>\AppData") && scrubbed.Contains("<pc>") && scrubbed.Contains("S-1-5-21-<conta>"),
            "Telemetry removes user name, profile folder, computer name and account SID");
        check(Telemetry.Scrub("abc a abc", "a", "") == "abc a abc", "Very short user names do not wipe random letters");

        var summary = new TelemetrySummary("Windows 11 24H2", "26100.2", "AMD Ryzen 5 5600GT", new[] { "AMD Radeon(TM) Graphics", "a", "b", "c", "d" }, 16, "pt");
        var target = new ChangeTarget(ChangeKind.RegistryValue, @"HKEY_USERS\S-1-5-21-111-222-333-1001\Software\X", "Valor");
        ChangeEntry Change(int seq, DateTime when) => new("nex-" + seq, "Mudança " + seq, target,
            ChangeValue.Of("segredo-antes"), ChangeValue.Of("segredo-depois"), new DateTimeOffset(when), ChangeStatus.Applied, seq);
        var changes = Enumerable.Range(1, 260).Select(i => Change(i, now.AddMinutes(-300 + i))).ToList();
        var errors = Enumerable.Range(1, 15).Select(i => new TelemetryErrorFile($"erro-{i}.txt", now.AddMinutes(-60 + i),
            "erro " + i + " em C:\\Users\\Furmiga\\x " + new string('x', 9000))).ToList();

        var first = Telemetry.Build(summary, errors, changes, null, "Furmiga", "FURMIGA-PC", "1.1.17")!;
        var json = JsonSerializer.Serialize(first);
        var errs = (List<string>)first["erros"]!;
        var muds = (List<object?>)first["mudancas"]!;
        check(errs.Count == Telemetry.MaxErrors && errs.All(e => e.Length <= Telemetry.MaxErrorChars), "Telemetry sends at most 10 errors, each cut to 8000 characters");
        check(errs[0].StartsWith("erro 15"), "Telemetry sends the newest errors first");
        check(muds.Count == Telemetry.MaxChanges, "Telemetry sends at most 200 changes");
        check(!json.Contains("segredo-antes") && !json.Contains("segredo-depois"), "Telemetry never sends the before/after values of a change");
        check(!json.Contains("Furmiga") && !json.Contains("111-222-333-1001") && !json.Contains("FURMIGA-PC"), "Telemetry payload carries no user name, SID or PC name");
        check(((List<string>)((Dictionary<string, object?>)first["resumo"]!)["gpu"]!).Count == 4, "Telemetry sends at most 4 graphics cards");

        // Depois do primeiro envio: só o que é novo; nada novo = não manda.
        check(Telemetry.Build(summary, errors, changes, now, "Furmiga", "FURMIGA-PC", "1.1.17") is null, "Nothing new since the last send means no send");
        var later = Telemetry.Build(summary, errors, changes, now.AddMinutes(-50), "Furmiga", "FURMIGA-PC", "1.1.17")!;
        check(((List<string>)later["erros"]!).Count == 5 && ((List<object?>)later["mudancas"]!).Count == 10,
            "Only errors and changes newer than the last send go out");

        // Tamanho: nunca passa do limite do site; corta as mudanças mais antigas primeiro; acento sem \uXXXX.
        var heavyErrors = Enumerable.Range(1, 10).Select(i => new TelemetryErrorFile($"e{i}", now.AddMinutes(i),
            string.Concat(Enumerable.Repeat("ação→<x>+ç ", 900)))).ToList();
        var heavyChanges = Enumerable.Range(1, 260).Select(i => new ChangeEntry("nex-" + i, string.Concat(Enumerable.Repeat("Ação→ ", 60)),
            new ChangeTarget(ChangeKind.RegistryValue, string.Concat(Enumerable.Repeat(@"HKLM\Ç\", 40)), "v"), ChangeValue.Missing, null,
            new DateTimeOffset(now.AddMinutes(-i)), ChangeStatus.Applied, 1000 - i)).ToList();
        var heavy = Telemetry.Build(summary, heavyErrors, heavyChanges, null, "", "", "1.1.17")!;
        var text = Telemetry.Serialize(heavy);
        var bytes = System.Text.Encoding.UTF8.GetByteCount(text);
        using var doc = JsonDocument.Parse(text);
        var keptChanges = doc.RootElement.GetProperty("mudancas").GetArrayLength();
        check(bytes <= Telemetry.MaxBytes && bytes > Telemetry.MaxBytes / 2, $"Telemetry body always fits the site limit ({bytes} bytes)");
        check(keptChanges < 200 && doc.RootElement.GetProperty("mudancas")[0].GetProperty("acao").GetString() == "nex-1",
            "When too big, the oldest changes are dropped first and the newest stay");
        check(text.Contains("ação→") && !text.Contains("\\u00E7"), "Telemetry JSON keeps accents as UTF-8 (smaller than \\u escapes)");

        // Fiação: o envio passa pelo login deste PC e o botão pergunta antes de ligar.
        var auth = Fix2Checks.Source("HermesAuth.cs");
        check(auth.Contains("/api/hermes/telemetria") && auth.Contains("[\"pc\"] = Pc().Payload()"), "Telemetry upload uses this PC's login and hardware ids");
        var ui = Fix2Checks.Source("MainWindow.Telemetry.cs");
        check(ui.Contains("GlassDialog.Ask(") && ui.Contains("SafeUserFiles.OpenFolder(") && ui.Contains("App.StartInOptimizationTestMode"),
            "Telemetry toggle asks first, reads error files without following links and never sends in test mode");
        check(!ui.Contains("File.ReadAllText(") && !ui.Contains("Directory.GetFiles("), "Telemetry never reads user files by plain path while elevated");
        check(ui.Contains("if (on) { _settings.Telemetry = false;") && !ui.Contains("_settings.Telemetry = !on"),
            "Turning telemetry OFF holds even when saving fails (only turning ON is reverted)");
        check(ui.Contains("if (since > started) since = null;"), "A clock that was ahead and got fixed does not freeze telemetry");
        check(ui.Contains("ligado à sua conta do Discord") && Fix2Checks.Source("MainWindow.xaml").Contains("ligados à sua conta do Discord"),
            "The consent text says reports are linked to the Discord account");
        check(auth.Contains("Telemetry.Serialize(body)"), "Telemetry upload uses the size-capped serializer");
    }
}
