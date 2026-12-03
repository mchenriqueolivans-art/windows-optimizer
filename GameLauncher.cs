using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Aplica o perfil de um jogo e o inicia. Tudo é reversível: o plano de energia volta ao anterior, os programas auxiliares fecham e
/// as preferências por jogo (GPU, tela cheia) ficam no registro do usuário só para aquele .exe.
/// </summary>
public static class GameLauncher
{
    private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

    public static IGamePreferenceStore CreatePreferenceStore() => new RegistryGamePreferenceStore();

    private sealed class RegistryGamePreferenceStore : IGamePreferenceStore
    {
        public GamePreferenceRegistryValue Read(string keyPath, string executablePath)
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            if (key is null || !key.GetValueNames().Contains(executablePath, StringComparer.OrdinalIgnoreCase))
                return GamePreferenceRegistryValue.Missing;

            var kind = key.GetValueKind(executablePath);
            if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString) || key.GetValue(executablePath) is not string value)
                throw new InvalidOperationException($"A preferência {keyPath}\\{executablePath} não é texto; ela não será alterada sem um backup compatível.");
            return new GamePreferenceRegistryValue(true, value, (int)kind);
        }

        public void Write(string keyPath, string executablePath, GamePreferenceRegistryValue value)
        {
            if (!value.Exists)
            {
                using var existing = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
                existing?.DeleteValue(executablePath, throwOnMissingValue: false);
                return;
            }

            if (value.Value is null || value.Kind is not ((int)RegistryValueKind.String) and not ((int)RegistryValueKind.ExpandString))
                throw new InvalidOperationException("O backup da preferência do jogo está inválido.");
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            key.SetValue(executablePath, value.Value, (RegistryValueKind)value.Kind);
        }
    }

    // ---------------- Argumentos de gráficos ----------------

    /// <summary>Monta a linha de argumentos do perfil (modo de janela, resolução, taxa e extras) no estilo da engine escolhida.</summary>
    public static string BuildArgs(GameProfile p)
    {
        var a = new List<string>();
        int w = 0, h = 0;
        var m = Regex.Match(p.Res ?? "", @"^(\d+)x(\d+)$");
        if (m.Success) { w = int.Parse(m.Groups[1].Value); h = int.Parse(m.Groups[2].Value); }

        switch (p.Style)
        {
            case "unity":
                if (p.WinMode == "full") a.Add("-screen-fullscreen 1");
                else if (p.WinMode == "window") a.Add("-screen-fullscreen 0");
                else if (p.WinMode == "borderless") a.Add("-popupwindow");
                if (w > 0) a.Add($"-screen-width {w} -screen-height {h}");
                break;
            case "unreal":
                if (p.WinMode == "full") a.Add("-fullscreen");
                else if (p.WinMode is "window" or "borderless") a.Add("-windowed");
                if (w > 0) a.Add($"-ResX={w} -ResY={h}");
                break;
            default: // source / CS2
                if (p.WinMode == "full") a.Add("-fullscreen");
                else if (p.WinMode == "window") a.Add("-windowed");
                else if (p.WinMode == "borderless") a.Add("-windowed -noborder");
                if (w > 0) a.Add($"-w {w} -h {h}");
                if (p.Hz > 0) a.Add($"-freq {p.Hz}");
                break;
        }
        if (!string.IsNullOrWhiteSpace(p.Extra)) a.Add(p.Extra.Trim());
        return string.Join(" ", a);
    }

    // ---------------- Executável do jogo ----------------

    private static readonly string[] IgnoredExe =
        { "unins", "crash", "redist", "vc_", "vcredist", "dxsetup", "dotnet", "easyanticheat", "beservice", "cef", "setup", "uninstall", "launcher_helper", "notification" };

    /// <summary>Procura o .exe principal na pasta do jogo (nome parecido com o do jogo; senão, o maior arquivo). Pode errar: o usuário pode escolher outro.</summary>
    public static string? FindMainExe(string dir, string gameName)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            var exes = new DirectoryInfo(dir).EnumerateFiles("*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })
                .Where(f => !IgnoredExe.Any(i => f.Name.Contains(i, StringComparison.OrdinalIgnoreCase))).ToList();
            if (exes.Count == 0) return null;
            string norm = Regex.Replace(gameName.ToLowerInvariant(), "[^a-z0-9]", "");
            var match = exes.Where(f => { string n = Regex.Replace(Path.GetFileNameWithoutExtension(f.Name).ToLowerInvariant(), "[^a-z0-9]", ""); return n.Length >= 3 && (norm.Contains(n) || n.Contains(norm)); })
                            .OrderByDescending(f => f.Length).FirstOrDefault();
            return (match ?? exes.OrderByDescending(f => f.Length).First()).FullName;
        }
        catch { return null; }
    }

    // ---------------- Preferências por jogo no Windows ----------------

    /// <summary>"Configurações gráficas" do Windows: alto desempenho (GPU dedicada) para este .exe. Remove a preferência quando desligado.</summary>
    public static void SetGpuPreference(string exe, bool high)
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences");
        // Mescla: não apaga as outras opções do jogo (ex.: "otimizações para jogos em janela" ligadas na etapa 2).
        if (high) k.SetValue(exe, TweakCatalog.MergeDirectXSettings(k.GetValue(exe) as string, "GpuPreference", "2"), RegistryValueKind.String);
        else if (k.GetValue(exe) is string v && v.Contains("GpuPreference=2", StringComparison.OrdinalIgnoreCase))
        {
            var rest = string.Concat(v.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Where(part => !part.Trim().StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase)).Select(part => part.Trim() + ";"));
            if (rest.Length == 0) k.DeleteValue(exe, false);
            else k.SetValue(exe, rest, RegistryValueKind.String);
        }
    }

    /// <summary>Desativa as "otimizações de tela cheia" do Windows para este .exe (aba Compatibilidade).</summary>
    public static void SetDisableFso(string exe, bool disable)
    {
        const string flag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers");
        var tokens = ((k.GetValue(exe) as string) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t != "~").ToList();
        if (disable && !tokens.Contains(flag)) tokens.Add(flag);
        if (!disable) tokens.Remove(flag);
        if (tokens.Count == 0) k.DeleteValue(exe, false);
        else k.SetValue(exe, "~ " + string.Join(" ", tokens), RegistryValueKind.String);
    }

    // ---------------- Plano de energia ----------------

    private static string PowerCfg(string args)
    {
        // Caminho absoluto do System32, nunca pelo PATH (auditoria SEGURANCA M8).
        var psi = new ProcessStartInfo(SystemTools.PathOf("powercfg.exe"), args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd();
        p.WaitForExit(5000);
        return o;
    }

    /// <summary>
    /// A troca temporária de plano da sessão de jogo passa pelo diário: se o app fechar com o jogo aberto,
    /// a restauração devolve o plano anterior.
    /// </summary>
    private static void JournaledPlan(string? previousPlan, bool restoring, Action action)
    {
        var recorder = ChangeRecorder.Ambient;
        if (recorder is null)
        {
            action();
            return;
        }
        var known = previousPlan is null ? null : ChangeValue.Of(previousPlan.ToLowerInvariant(), ChangeDataKinds.PowerScheme);
        recorder.Run(new[] { new PlannedChange("game-session-power", "Plano de energia da sessão de jogo", WindowsTweaks.ActivePowerSchemeTarget, known) },
            action, restoring: restoring);
    }

    private static string? ActiveScheme()
    {
        var m = Regex.Match(PowerCfg("/getactivescheme"), @"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
        return m.Success ? m.Value : null;
    }

    // ---------------- Iniciar ----------------

    /// <summary>
    /// Primeiro processo em execução que é o <paramref name="exe"/> do jogo ou fica dentro da pasta <paramref name="dir"/>.
    /// A regra de caminho é a de <see cref="GameProcessFinder.Matches"/>; para uma fotografia sem objetos <see cref="Process"/>,
    /// use <see cref="GameProcessFinder.Find"/>. Quem recebe o processo é responsável por descartá-lo.
    /// </summary>
    public static Process? FindGameProcess(string dir, string? exe)
    {
        Process? found = null;
        foreach (var pr in Process.GetProcesses())
        {
            bool keep = false;
            try
            {
                string? path = pr.MainModule?.FileName;
                if (found == null && GameProcessFinder.Matches(path, dir, exe, requireSpecificDir: false))
                { found = pr; keep = true; }
            }
            catch { }
            if (!keep) pr.Dispose();
        }
        return found;
    }

    /// <summary>
    /// Aplica o perfil, inicia o jogo e acompanha o processo até ele fechar. Ao terminar (ou cancelar) desfaz o que for temporário.
    /// <paramref name="learnedExe"/> é chamado quando o .exe real do jogo é descoberto.
    /// </summary>
    public static async Task RunAsync(LibGame g, GameProfile p, Action<string> status, Action<string> learnedExe,
        GamePreferenceRestoreService preferenceRestore, CancellationToken ct)
    {
        string? oldPlan = null;
        string? preferenceExe = null;
        var helpers = new List<(Process Proc, bool Close)>();
        try
        {
            status("Aplicando o perfil…");
            if (p.HighPerfPlan)
            {
                oldPlan = ActiveScheme();
                if (!string.Equals(oldPlan, HighPerformance, StringComparison.OrdinalIgnoreCase))
                {
                    if (!PowerCfg("/list").Contains(HighPerformance, StringComparison.OrdinalIgnoreCase))
                        PowerCfg($"-duplicatescheme {HighPerformance} {HighPerformance}");
                    JournaledPlan(oldPlan, restoring: false, () => PowerCfg($"/setactive {HighPerformance}"));
                }
                else oldPlan = null; // já estava em Alto desempenho: nada a restaurar
            }

            string? exe = p.ExePath ?? g.ExePath ?? FindMainExe(g.InstallDir, g.Name);
            if (exe != null && File.Exists(exe))
            {
                preferenceRestore.ApplyTemporarily(exe, () =>
                {
                    try { SetGpuPreference(exe, p.GpuHigh); } catch { }
                    try { SetDisableFso(exe, p.DisableFso); } catch { }
                });
                preferenceExe = exe;
            }

            foreach (var h in p.Helpers.Where(h => File.Exists(h.Path)))
            {
                status($"Abrindo {Path.GetFileName(h.Path)}…");
                try
                {
                    var proc = Process.Start(new ProcessStartInfo(h.Path, h.Args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(h.Path) ?? "" });
                    if (proc != null) helpers.Add((proc, h.CloseWithGame));
                }
                catch { }
            }
            if (helpers.Count > 0) await Task.Delay(1500, ct);

            status($"Iniciando {g.Name}…");
            string args = (g.Args + " " + BuildArgs(p)).Trim();
            if (g.IsSteam) Process.Start(new ProcessStartInfo($"steam://rungameid/{g.Id}") { UseShellExecute = true });
            else if (g.LaunchUri != null) Process.Start(new ProcessStartInfo(g.LaunchUri) { UseShellExecute = true });
            else if (exe != null)
            {
                if (args.Length == 0) Process.Start("explorer.exe", $"\"{exe}\""); // abre sem privilégio de administrador
                else Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" });
            }
            else throw new InvalidOperationException("Não achei o executável deste jogo. Escolha o .exe na seção Desempenho.");

            // Espera o processo do jogo aparecer (até 3 min) e acompanha até fechar
            Process? game = null;
            for (int i = 0; i < 120 && game == null; i++)
            {
                await Task.Delay(1500, ct);
                game = FindGameProcess(g.InstallDir, p.ExePath ?? g.ExePath);
            }
            if (game == null) { status("Não detectei o processo do jogo (ele pode ter demorado a abrir). Os ajustes continuam aplicados."); return; }

            while (game != null)
            {
                try
                {
                    string? real = game.MainModule?.FileName;
                    if (real != null) { learnedExe(real); }
                    game.PriorityClass = p.Priority switch { "high" => ProcessPriorityClass.High, "above" => ProcessPriorityClass.AboveNormal, _ => ProcessPriorityClass.Normal };
                }
                catch { }
                status($"{g.Name} em execução" + (p.Priority != "normal" ? $" · prioridade {(p.Priority == "high" ? "alta" : "acima do normal")}" : "") + ".");
                try { await game.WaitForExitAsync(ct); } catch (OperationCanceledException) { throw; } catch { }
                game.Dispose();
                game = null;
                // alguns jogos fecham um launcher e abrem o jogo de verdade: espera mais um pouco
                for (int i = 0; i < 6 && game == null; i++)
                {
                    await Task.Delay(1000, ct);
                    game = FindGameProcess(g.InstallDir, p.ExePath ?? g.ExePath);
                }
            }
            status($"{g.Name} encerrado. Ajustes temporários desfeitos.");
        }
        catch (OperationCanceledException) { status("Acompanhamento cancelado."); }
        catch (Exception ex) { status("Falhou: " + ex.Message); }
        finally
        {
            if (preferenceExe != null)
            {
                var failures = preferenceRestore.RestoreAll();
                if (failures.Count > 0) status("Não foi possível restaurar todas as preferências temporárias do jogo. O app tentará novamente ao abrir: " + string.Join("; ", failures));
            }
            if (oldPlan != null) { try { JournaledPlan(oldPlan, restoring: true, () => PowerCfg($"/setactive {oldPlan}")); } catch { } }
            foreach (var (proc, close) in helpers)
            {
                if (!close) continue;
                try { if (!proc.HasExited) { proc.CloseMainWindow(); if (!proc.WaitForExit(1500)) proc.Kill(); } } catch { }
            }
        }
    }
}
