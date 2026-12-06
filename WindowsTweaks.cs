using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Ajuste do Windows para jogos: lê o estado atual, aplica e guarda o valor original (em AppSettings.TweakBackup)
/// na primeira vez que é alterado, para "Restaurar originais" desfazer tudo.
/// Só ajustes documentados e reversíveis; nada que reduza a segurança (Defender, VBS/HVCI, UAC, Windows Update).
/// </summary>
public sealed class Tweak : INotifyPropertyChanged
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Effect { get; init; } = "";
    public bool NeedsRestart { get; init; }
    internal Func<bool?> Read { get; init; } = () => null;
    private Action<bool, AppSettings> _write = (_, _) => { };
    private Action<AppSettings> _restore = _ => { };
    private Action<string> _restoreState = _ => { };

    // Write, Restore e RestoreState passam pelo diário do aplicativo (ChangeRecorder.Ambient) qualquer que seja
    // quem chama — tela, fluxo de otimização ou transação. O init guarda a escrita crua do ajuste.
    internal Action<bool, AppSettings> Write { get => (on, s) => Apply(on, s); init => _write = value; }
    internal Action<AppSettings> Restore { get => s => RestoreOriginal(s); init => _restore = value; }
    internal Func<AppSettings, bool> VerifyRestore { get; init; } = _ => false;
    internal Func<string> CaptureState { get; init; } = () => "{}";
    internal Action<string> RestoreState { get => captured => ReturnTo(captured); init => _restoreState = value; }
    /// <summary>Alvos exatos que este ajuste altera. Alimentam a leitura inicial e o diário de alterações.</summary>
    public IReadOnlyList<TweakTarget> Targets { get; init; } = Array.Empty<TweakTarget>();

    /// <summary>Alterações que este ajuste pode fazer, com o original já guardado por versões anteriores quando houver.</summary>
    public IReadOnlyList<PlannedChange> PlanChanges(AppSettings s) =>
        Targets.Select(target => new PlannedChange(Id, Title, target.Target, target.LegacyOriginal(s))).ToArray();

    private IReadOnlyList<PlannedChange> PlanChanges() =>
        Targets.Select(target => new PlannedChange(Id, Title, target.Target)).ToArray();

    /// <summary>
    /// Liga ou desliga o ajuste registrando a alteração no diário (o informado ou o do aplicativo).
    /// Sem diário configurado, só escreve.
    /// </summary>
    public void Apply(bool on, AppSettings s, ChangeRecorder? recorder = null)
    {
        recorder ??= ChangeRecorder.Ambient;
        if (recorder is null) _write(on, s);
        else recorder.Run(PlanChanges(s), () => _write(on, s));
    }

    /// <summary>Volta aos originais guardados; só atualiza registros que o diário já tem.</summary>
    public void RestoreOriginal(AppSettings s, ChangeRecorder? recorder = null)
    {
        recorder ??= ChangeRecorder.Ambient;
        if (recorder is null) _restore(s);
        else recorder.Run(PlanChanges(s), () => _restore(s), restoring: true);
    }

    /// <summary>Devolve um estado capturado antes (desfazer de uma transação que falhou).</summary>
    public void ReturnTo(string captured, ChangeRecorder? recorder = null)
    {
        recorder ??= ChangeRecorder.Ambient;
        if (recorder is null) _restoreState(captured);
        else recorder.Run(PlanChanges(), () => _restoreState(captured), restoring: true);
    }

    private bool _isOn;
    public bool IsOn { get => _isOn; set { _isOn = value; Changed(nameof(IsOn)); } }
    private string _status = "";
    public string Status { get => _status; set { _status = value; Changed(nameof(Status)); } }
    public string Badge => NeedsRestart ? "REQUER REINICIAR" : "";

    public void Refresh() => IsOn = Read() ?? false;

    private void Changed(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Um alvo de um ajuste e a chave do backup antigo (AppSettings.TweakBackup) que guarda o original dele.</summary>
public sealed record TweakTarget(ChangeTarget Target, string BackupKey, string LegacyDataKind)
{
    public ChangeValue? LegacyOriginal(AppSettings s) =>
        !s.TweakBackup.TryGetValue(BackupKey, out var saved) || saved is null ? null
        : saved == "<ausente>" ? ChangeValue.Missing
        : ChangeValue.Of(saved, LegacyDataKind);
}

public static class WindowsTweaks
{
    private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string ActivePowerSchemeLocation = "active-scheme";

    /// <summary>O plano de energia ativo (GUID). Usado pelo ajuste "power" e pela sessão de jogo.</summary>
    public static ChangeTarget ActivePowerSchemeTarget { get; } = new(ChangeKind.PowerScheme, ActivePowerSchemeLocation);

    /// <summary>Tudo que o app sabe alterar hoje. Um ajuste novo com <see cref="Tweak.Targets"/> entra aqui sozinho.</summary>
    public static IReadOnlyList<PlannedChange> KnownTargets(AppSettings s) =>
        All().SelectMany(tweak => tweak.PlanChanges(s)).ToArray();

    private static TweakTarget Target(string backupKey, RegistryKey hive, string path, string name, string dataKind = ChangeDataKinds.DWord) =>
        new(new ChangeTarget(ChangeKind.RegistryValue, hive.Name + @"\" + path, name), backupKey, dataKind);

    public static List<Tweak> All() => new()
    {
        // Ported from NEXT-Optimizer/src-tauri/src/performance.rs controlled actions.
        RegTweak("nex-transparency", "NEX · Desativar transparências",
            "Desativa os efeitos de transparência do Windows.",
            "Reduz o custo visual; o resultado depende do computador.",
            Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", on: 0, off: 1, absentMeansOn: false),
        new Tweak
        {
            Id = "nex-animations", Title = "NEX · Reduzir animações do Windows",
            Description = "Desativa animações de janela, barra de tarefas e seleção suave do Explorer.",
            Effect = "Deixa a interface mais direta e reduz trabalho visual em computadores modestos.",
            Read = () => ReadString(Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate") == "0" &&
                         (ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations") ?? 1) == 0 &&
                         (ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect") ?? 1) == 0,
            Write = (on, s) =>
            {
                if (on)
                {
                    SetString(s, "nex-animations.min", Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0");
                    SetDword(s, "nex-animations.taskbar", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0);
                    SetDword(s, "nex-animations.selection", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect", 0);
                }
                else
                {
                    RestoreString(s, "nex-animations.min", Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate");
                    RestoreDword(s, "nex-animations.taskbar", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations");
                    RestoreDword(s, "nex-animations.selection", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect");
                }
            },
            Restore = s =>
            {
                RestoreString(s, "nex-animations.min", Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate");
                RestoreDword(s, "nex-animations.taskbar", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations");
                RestoreDword(s, "nex-animations.selection", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect");
            },
            VerifyRestore = s => VerifyString(s, "nex-animations.min", Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate") &&
                                 VerifyDword(s, "nex-animations.taskbar", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations") &&
                                 VerifyDword(s, "nex-animations.selection", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect"),
            CaptureState = () => CaptureValues(
                (Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate"),
                (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations"),
                (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect")),
            RestoreState = RestoreValues,
            Targets = new[]
            {
                Target("nex-animations.min", Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", ChangeDataKinds.String),
                Target("nex-animations.taskbar", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations"),
                Target("nex-animations.selection", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect"),
            },
        },
        RegTweak("nex-shadows", "NEX · Reduzir sombras do Explorer",
            "Desativa as sombras de lista do Explorer.",
            "A aparência pode atualizar após sair e entrar na conta.",
            Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow", on: 0, off: 1, absentMeansOn: false),
        new Tweak
        {
            Id = "nex-startup-delay", Title = "NEX · Remover atraso de inicialização",
            Description = "Remove o atraso artificial aplicado pelo Windows aos programas após o logon.",
            Effect = "Os aplicativos de inicialização começam mais cedo; não reduz o tempo da BIOS nem do boot do Windows.",
            Read = () => ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec") == 0,
            Write = (on, s) =>
            {
                if (on) SetDword(s, "nex-startup-delay", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0);
                else RestoreDword(s, "nex-startup-delay", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
            },
            Restore = s => RestoreDword(s, "nex-startup-delay", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec"),
            VerifyRestore = s => VerifyDword(s, "nex-startup-delay", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec"),
            CaptureState = () => CaptureValues((Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec")),
            RestoreState = RestoreValues,
            Targets = new[] { Target("nex-startup-delay", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec") },
        },
        new Tweak
        {
            Id = "power", Title = "Plano de energia: Alto desempenho",
            Description = "Mantém a CPU pronta para subir o clock na hora, sem economia agressiva de energia.",
            Effect = "Menos engasgos e 1% low melhor em alguns jogos. Em notebooks gasta mais bateria.",
            Read = () => ActiveScheme()?.Equals(HighPerformance, StringComparison.OrdinalIgnoreCase),
            Write = (on, s) =>
            {
                if (!s.TweakBackup.ContainsKey("power")) s.TweakBackup["power"] = ActiveScheme();
                if (on)
                {
                    // Alguns PCs vêm sem o plano listado: duplicar o modelo padrão o recria com o mesmo GUID.
                    if (!PowerCfg("/list").Contains(HighPerformance, StringComparison.OrdinalIgnoreCase))
                        PowerCfg("-duplicatescheme", HighPerformance, HighPerformance);
                    PowerCfg(PowerCommands.SetActive(HighPerformance));
                }
                // O plano anterior vem do settings.json: só um GUID puro, como argumento separado (SEGURANCA M2).
                else if (s.TweakBackup["power"] is string prev && !prev.Equals(HighPerformance, StringComparison.OrdinalIgnoreCase))
                    PowerCfg(PowerCommands.SetActive(prev));
                else PowerCfg(PowerCommands.SetActive("381b4222-f694-41f0-9685-ff5bb260df2e")); // Equilibrado
            },
            Restore = s =>
            {
                if (s.TweakBackup.GetValueOrDefault("power") is not string prev) return;
                // Auditoria R16: backup de versão antiga fora do formato de GUID nunca vai para o powercfg; em vez de
                // falhar em todo "Desfazer", é descartado (o plano atual fica) e avisado uma vez.
                if (DiscardInvalidPowerBackup(s)) return;
                PowerCfg(PowerCommands.SetActive(prev));
            },
            VerifyRestore = s => VerifyPowerScheme(s),
            Targets = new[] { new TweakTarget(ActivePowerSchemeTarget, "power", ChangeDataKinds.PowerScheme) },
        },
        new Tweak
        {
            Id = "gamemode", Title = "Modo de Jogo",
            Description = "Ativa as duas chaves nativas usadas pelo Windows para reconhecer o Modo de Jogo.",
            Effect = "Prioriza a experiência de jogo e reduz interferências do Windows durante a partida.",
            Read = () => (ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") ?? 1) == 1 &&
                         (ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode") ?? 1) == 1,
            Write = (on, s) =>
            {
                SetDword(s, "gamemode.auto", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", on ? 1 : 0);
                SetDword(s, "gamemode.allow", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", on ? 1 : 0);
            },
            Restore = s =>
            {
                RestoreDword(s, "gamemode.auto", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
                RestoreDword(s, "gamemode.allow", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode");
            },
            VerifyRestore = s => VerifyDword(s, "gamemode.auto", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") &&
                                 VerifyDword(s, "gamemode.allow", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode"),
            CaptureState = () => CaptureValues(
                (Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled"),
                (Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode")),
            RestoreState = RestoreValues,
            Targets = new[]
            {
                Target("gamemode.auto", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled"),
                Target("gamemode.allow", Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode"),
            },
        },
        new Tweak
        {
            Id = "gamedvr", Title = "Desativar gravação em segundo plano (Game DVR)",
            Description = "Desliga a captura contínua do Xbox Game Bar, que grava os últimos minutos de jogo o tempo todo.",
            Effect = "Recupera alguns FPS e reduz uso de GPU/disco. Você perde o \"gravar o que aconteceu\" do Game Bar.",
            Read = () => (ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled") ?? 1) == 0 &&
                         (ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled") ?? 1) == 0,
            Write = (on, s) =>
            {
                SetDword(s, "gamedvr.a", Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", on ? 0 : 1);
                SetDword(s, "gamedvr.b", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", on ? 0 : 1);
            },
            Restore = s =>
            {
                RestoreDword(s, "gamedvr.a", Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled");
                RestoreDword(s, "gamedvr.b", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
            },
            VerifyRestore = s => VerifyDword(s, "gamedvr.a", Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled") &&
                                 VerifyDword(s, "gamedvr.b", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"),
            CaptureState = () => CaptureValues(
                (Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled"),
                (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled")),
            RestoreState = RestoreValues,
            Targets = new[]
            {
                Target("gamedvr.a", Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled"),
                Target("gamedvr.b", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"),
            },
        },
        RegTweak("hags", "Agendamento de GPU acelerado por hardware",
            "A própria placa de vídeo gerencia sua fila de trabalho, em vez da CPU.",
            "Necessário para o Frame Generation do DLSS 3/4. Pode reduzir latência. Requer GPU e driver compatíveis.",
            Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", on: 2, off: 1,
            absentMeansOn: false, needsRestart: true),
        new Tweak
        {
            Id = "windowed", Title = "Otimizações para jogos em janela",
            Description = "Faz jogos DirectX 10/11 em janela ou \"sem bordas\" usarem o modelo de apresentação moderno (flip).",
            Effect = "Menor latência e suporte a VRR/G-Sync em janela. Recurso do Windows 11.",
            Read = () => DxSettings().GetValueOrDefault("SwapEffectUpgradeEnable") == "1",
            Write = (on, s) =>
            {
                if (!s.TweakBackup.ContainsKey("windowed"))
                    s.TweakBackup["windowed"] = Registry.CurrentUser.OpenSubKey(DxPath)?.GetValue("DirectXUserGlobalSettings") as string ?? "<ausente>";
                var d = DxSettings();
                d["SwapEffectUpgradeEnable"] = on ? "1" : "0";
                using var k = Registry.CurrentUser.CreateSubKey(DxPath);
                k.SetValue("DirectXUserGlobalSettings", string.Concat(d.Select(kv => $"{kv.Key}={kv.Value};")));
            },
            Restore = s =>
            {
                if (s.TweakBackup.GetValueOrDefault("windowed") is not string prev) return;
                using var k = Registry.CurrentUser.CreateSubKey(DxPath);
                if (prev == "<ausente>") k.DeleteValue("DirectXUserGlobalSettings", false);
                else k.SetValue("DirectXUserGlobalSettings", prev);
            },
            VerifyRestore = s => VerifyWindowed(s),
            Targets = new[] { Target("windowed", Registry.CurrentUser, DxPath, "DirectXUserGlobalSettings", ChangeDataKinds.String) },
        },
        new Tweak
        {
            Id = "mouse", Title = "Desligar aceleração do mouse",
            Description = "Desmarca \"Aprimorar precisão do ponteiro\": o cursor anda sempre a mesma distância para o mesmo movimento.",
            Effect = "Não muda FPS, mas deixa a mira consistente em jogos de tiro.",
            Read = () => ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed") == "0",
            Write = (on, s) =>
            {
                foreach (var n in new[] { "MouseSpeed", "MouseThreshold1", "MouseThreshold2" })
                    if (!s.TweakBackup.ContainsKey($"mouse.{n}"))
                        s.TweakBackup[$"mouse.{n}"] = ReadString(Registry.CurrentUser, @"Control Panel\Mouse", n) ?? "<ausente>";
                var v = on ? new[] { "0", "0", "0" } : new[] { "1", "6", "10" }; // padrão do Windows
                ApplyMouse(v);
            },
            Restore = s =>
            {
                if (!s.TweakBackup.ContainsKey("mouse.MouseSpeed")) return;
                RestoreMouse(s);
            },
            VerifyRestore = s => VerifyMouse(s),
            Targets = new[] { "MouseSpeed", "MouseThreshold1", "MouseThreshold2" }
                .Select(name => Target($"mouse.{name}", Registry.CurrentUser, @"Control Panel\Mouse", name, ChangeDataKinds.String)).ToArray(),
        },
    };

    /// <summary>
    /// Restaura os backups antigos (settings.json). Devolve os avisos de uma vez só (ex.: backup inválido descartado);
    /// lança com as falhas quando algo não voltou (o backup fica para outra tentativa).
    /// </summary>
    public static IReadOnlyList<string> RestoreAll(IEnumerable<Tweak> tweaks, AppSettings s, ChangeRecorder? recorder = null)
    {
        recorder ??= ChangeRecorder.Ambient;
        var failures = new List<string>();
        foreach (var t in tweaks)
            try
            {
                t.RestoreOriginal(s, recorder);
                if (!t.VerifyRestore(s)) failures.Add(t.Title + ": o estado original não foi confirmado; backup mantido.");
            }
            catch (Exception ex) { failures.Add(t.Title + ": " + ex.Message); }
        // Keep recovery data if any restoration failed; retry remains possible.
        if (failures.Count == 0) s.TweakBackup.Clear();
        s.Save();
        var notes = s.PendingRestoreNotes.ToArray();
        s.PendingRestoreNotes.Clear();
        if (failures.Count > 0) throw new InvalidOperationException(string.Join("\n", failures.Concat(notes)));
        return notes;
    }

    /// <summary>R16: remove o backup do plano de energia que não é um GUID puro e guarda o aviso. Verdadeiro quando descartou.</summary>
    internal static bool DiscardInvalidPowerBackup(AppSettings s)
    {
        if (s.TweakBackup.GetValueOrDefault("power") is not string prev) return false;
        try { PowerCommands.ActiveScheme(prev); return false; }
        catch (InvalidOperationException)
        {
            s.TweakBackup.Remove("power");
            s.PendingRestoreNotes.Add("O plano de energia guardado por uma versão antiga estava fora do formato e foi descartado; o plano atual ficou.");
            return true;
        }
    }

    // ------------------------------------------------------------------ registro

    private static Tweak RegTweak(string id, string title, string desc, string effect, RegistryKey hive, string path, string name,
                                  int on, int off, bool absentMeansOn, bool needsRestart = false) => new()
    {
        Id = id, Title = title, Description = desc, Effect = effect, NeedsRestart = needsRestart,
        Read = () => (ReadDword(hive, path, name) is int v) ? v == on : absentMeansOn,
        Write = (enable, s) => SetDword(s, id, hive, path, name, enable ? on : off),
        Restore = s => RestoreDword(s, id, hive, path, name),
        VerifyRestore = s => VerifyDword(s, id, hive, path, name),
        CaptureState = () => CaptureValues((hive, path, name)),
        RestoreState = RestoreValues,
        Targets = new[] { Target(id, hive, path, name) },
    };

    private sealed record CapturedRegistryValue(string Hive, string Path, string Name, bool Exists, RegistryValueKind Kind, string? Value);

    private static string CaptureValues(params (RegistryKey Hive, string Path, string Name)[] values) =>
        JsonSerializer.Serialize(values.Select(value =>
        {
            using var key = value.Hive.OpenSubKey(value.Path);
            if (key is null || !key.GetValueNames().Contains(value.Name, StringComparer.OrdinalIgnoreCase))
                return new CapturedRegistryValue(value.Hive.Name, value.Path, value.Name, false, RegistryValueKind.String, null);
            var kind = key.GetValueKind(value.Name);
            var data = key.GetValue(value.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return new CapturedRegistryValue(value.Hive.Name, value.Path, value.Name, true, kind, data?.ToString());
        }).ToArray());

    private static void RestoreValues(string serialized)
    {
        var values = JsonSerializer.Deserialize<CapturedRegistryValue[]>(serialized)
            ?? throw new InvalidOperationException("Snapshot do Registro inválido.");
        foreach (var value in values)
        {
            var hive = value.Hive.Equals(Registry.LocalMachine.Name, StringComparison.OrdinalIgnoreCase)
                ? Registry.LocalMachine
                : value.Hive.Equals(Registry.CurrentUser.Name, StringComparison.OrdinalIgnoreCase)
                    ? Registry.CurrentUser
                    : throw new InvalidOperationException("Hive não reconhecido no snapshot do Registro.");
            using var key = hive.CreateSubKey(value.Path);
            if (!value.Exists) key.DeleteValue(value.Name, false);
            else if (value.Kind == RegistryValueKind.DWord && int.TryParse(value.Value, out int dword))
                key.SetValue(value.Name, dword, RegistryValueKind.DWord);
            else if (value.Kind == RegistryValueKind.QWord && long.TryParse(value.Value, out long qword))
                key.SetValue(value.Name, qword, RegistryValueKind.QWord);
            else if (value.Kind is RegistryValueKind.String or RegistryValueKind.ExpandString)
                key.SetValue(value.Name, value.Value ?? "", value.Kind);
            else throw new InvalidOperationException($"Tipo de Registro não suportado para restauração: {value.Kind}.");
        }
    }

    private static int? ReadDword(RegistryKey hive, string path, string name)
    {
        using var k = hive.OpenSubKey(path);
        return k?.GetValue(name) is int v ? v : null;
    }

    private static string? ReadString(RegistryKey hive, string path, string name)
    {
        using var k = hive.OpenSubKey(path);
        return k?.GetValue(name)?.ToString();
    }

    private static void SetDword(AppSettings s, string backupKey, RegistryKey hive, string path, string name, int value)
    {
        if (!s.TweakBackup.ContainsKey(backupKey))
            s.TweakBackup[backupKey] = ReadDword(hive, path, name)?.ToString() ?? "<ausente>";
        s.Save(); // Persist recovery evidence before changing Windows.
        using var k = hive.CreateSubKey(path);
        k.SetValue(name, value, RegistryValueKind.DWord);
    }

    private static void RestoreDword(AppSettings s, string backupKey, RegistryKey hive, string path, string name)
    {
        if (s.TweakBackup.GetValueOrDefault(backupKey) is not string prev) return;
        using var k = hive.CreateSubKey(path);
        if (prev == "<ausente>") k.DeleteValue(name, false);
        else k.SetValue(name, int.Parse(prev), RegistryValueKind.DWord);
    }

    private static bool VerifyDword(AppSettings s, string backupKey, RegistryKey hive, string path, string name) =>
        !s.TweakBackup.ContainsKey(backupKey) ||
        s.TweakBackup[backupKey] is string expected &&
        (ReadDword(hive, path, name)?.ToString() ?? "<ausente>").Equals(expected, StringComparison.Ordinal);

    private static void SetString(AppSettings s, string backupKey, RegistryKey hive, string path, string name, string value)
    {
        if (!s.TweakBackup.ContainsKey(backupKey))
            s.TweakBackup[backupKey] = ReadString(hive, path, name) ?? "<ausente>";
        s.Save();
        using var k = hive.CreateSubKey(path);
        k.SetValue(name, value, RegistryValueKind.String);
    }

    private static void RestoreString(AppSettings s, string backupKey, RegistryKey hive, string path, string name)
    {
        if (s.TweakBackup.GetValueOrDefault(backupKey) is not string previous) return;
        using var k = hive.CreateSubKey(path);
        if (previous == "<ausente>") k.DeleteValue(name, false);
        else k.SetValue(name, previous, RegistryValueKind.String);
    }

    private static bool VerifyString(AppSettings s, string backupKey, RegistryKey hive, string path, string name) =>
        !s.TweakBackup.ContainsKey(backupKey) ||
        s.TweakBackup[backupKey] is string expected &&
        (ReadString(hive, path, name) ?? "<ausente>").Equals(expected, StringComparison.Ordinal);

    private static bool VerifyPowerScheme(AppSettings s)
    {
        if (!s.TweakBackup.ContainsKey("power")) return true;
        return s.TweakBackup["power"] is string expected && expected != "<ausente>" &&
               ActiveScheme()?.Equals(expected, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool VerifyWindowed(AppSettings s)
    {
        if (!s.TweakBackup.ContainsKey("windowed")) return true;
        var expected = s.TweakBackup["windowed"];
        var actual = Registry.CurrentUser.OpenSubKey(DxPath)?.GetValue("DirectXUserGlobalSettings") as string;
        return expected == "<ausente>" ? actual is null : expected is not null && actual == expected;
    }

    private static bool VerifyMouse(AppSettings s)
    {
        var names = new[] { "MouseSpeed", "MouseThreshold1", "MouseThreshold2" };
        if (!names.Any(name => s.TweakBackup.ContainsKey($"mouse.{name}"))) return true;
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
        return names.All(name =>
        {
            if (!s.TweakBackup.TryGetValue($"mouse.{name}", out var expected)) return false;
            var actual = key?.GetValue(name)?.ToString();
            return expected is null or "<ausente>" ? actual is null : expected == actual;
        });
    }

    private static void RestoreMouse(AppSettings s)
    {
        var names = new[] { "MouseSpeed", "MouseThreshold1", "MouseThreshold2" };
        var restored = names.Select(name => s.TweakBackup.GetValueOrDefault($"mouse.{name}")).ToArray();
        using (var key = Registry.CurrentUser.CreateSubKey(@"Control Panel\Mouse"))
        {
            for (var index = 0; index < names.Length; index++)
            {
                if (restored[index] is null or "<ausente>") key.DeleteValue(names[index], false);
                else key.SetValue(names[index], restored[index]!);
            }
        }
        // Windows' normal defaults when a pointer value is absent.
        SystemParametersInfo(0x0004, 0, restored.Select((value, index) =>
            int.Parse(value is null or "<ausente>" ? new[] { "1", "6", "10" }[index] : value)).ToArray(), 0x01 | 0x02);
    }

    private const string DxPath = @"Software\Microsoft\DirectX\UserGpuPreferences";

    /// <summary>"Chave=Valor;Chave=Valor;" → dicionário (o valor pode ter outras opções do usuário, que preservamos).</summary>
    private static Dictionary<string, string> DxSettings()
    {
        var d = new Dictionary<string, string>();
        string raw = Registry.CurrentUser.OpenSubKey(DxPath)?.GetValue("DirectXUserGlobalSettings") as string ?? "";
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2) d[kv[0].Trim()] = kv[1].Trim();
        }
        return d;
    }

    private static void ApplyMouse(string[] v)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Mouse"))
        {
            k.SetValue("MouseSpeed", v[0]);
            k.SetValue("MouseThreshold1", v[1]);
            k.SetValue("MouseThreshold2", v[2]);
        }
        // Aplica na hora, sem precisar sair da conta.
        var p = v.Select(int.Parse).ToArray();
        SystemParametersInfo(0x0004 /* SPI_SETMOUSE */, 0, p, 0x01 | 0x02);
    }

    // ------------------------------------------------------------------ plano de energia

    private static string? ActiveScheme()
    {
        var m = System.Text.RegularExpressions.Regex.Match(PowerCfg("/getactivescheme"), @"[0-9a-fA-F\-]{36}");
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    private static string PowerCfg(params string[] args)
    {
        var psi = new ProcessStartInfo(SystemTools.PathOf("powercfg.exe"))
        {
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in args) psi.ArgumentList.Add(argument);
        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit(5000);
        return output;
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, int[] data, uint winIni);
}
