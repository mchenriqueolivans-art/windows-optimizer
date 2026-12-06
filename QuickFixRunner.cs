using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Aplica e desfaz as correções de um clique (<see cref="QuickFixes"/>). Tudo nas configurações DESTA conta ou do
/// monitor, sem administrador. Cada correção lê o valor de antes, aplica, lê de novo e diz o resultado real.
/// </summary>
public static class QuickFixRunner
{
    public static QuickFixResult Apply(string id)
    {
        try
        {
            return id switch
            {
                QuickFixes.MonitorHz => FixMonitor(),
                QuickFixes.MouseAcceleration => FixMouse(),
                QuickFixes.FilterKeys => FixFilterKeys(),
                QuickFixes.AccessibilityHotkeys => FixHotkeys(),
                QuickFixes.GameCapture => FixGameCapture(),
                QuickFixes.PowerSaver => FixPowerPlan(),
                _ => new QuickFixResult(false, "Este achado não tem correção automática."),
            };
        }
        catch (Exception ex) { return new QuickFixResult(false, "Não deu para corrigir: " + ex.Message); }
    }

    /// <summary>Volta o valor guardado. Devolve o texto do que aconteceu.</summary>
    public static QuickFixResult Undo(QuickFixBackup backup)
    {
        try
        {
            switch (backup.Id)
            {
                case QuickFixes.MonitorHz:
                    return int.TryParse(backup.Original, out var hz) && SetRefresh(hz)
                        ? new QuickFixResult(true, $"Monitor de volta a {hz} Hz.")
                        : new QuickFixResult(false, "O monitor não aceitou voltar à taxa de antes.");
                case QuickFixes.MouseAcceleration:
                {
                    var parts = backup.Original.Split(',').Select(p => int.TryParse(p, out var v) ? v : 0).ToArray();
                    if (parts.Length != 3) return new QuickFixResult(false, "Valor do mouse guardado inválido.");
                    return SystemParametersInfo(SpiSetMouse, 0, parts, SpifSave)
                        ? new QuickFixResult(true, "Aceleração do mouse de volta como estava.")
                        : new QuickFixResult(false, "O Windows recusou a configuração do mouse.");
                }
                case QuickFixes.FilterKeys:
                    return int.TryParse(backup.Original, out var filter) && SetFilterFlags(filter)
                        ? new QuickFixResult(true, "Teclas de Filtragem de volta como estavam.")
                        : new QuickFixResult(false, "O Windows recusou as Teclas de Filtragem.");
                case QuickFixes.AccessibilityHotkeys:
                {
                    var parts = backup.Original.Split(';');
                    bool ok = parts.Length == 2 && int.TryParse(parts[0], out var sticky) && int.TryParse(parts[1], out var filterFlags)
                              && SetStickyFlags(sticky) && SetFilterFlags(filterFlags);
                    return ok ? new QuickFixResult(true, "Atalhos de acessibilidade de volta como estavam.")
                              : new QuickFixResult(false, "O Windows recusou os atalhos de acessibilidade.");
                }
                case QuickFixes.GameCapture:
                    using (var key = Registry.CurrentUser.CreateSubKey(GameDvrKey))
                        key.SetValue("HistoricalCaptureEnabled", int.TryParse(backup.Original, out var on) ? on : 1, RegistryValueKind.DWord);
                    return new QuickFixResult(true, "Gravação em segundo plano de volta como estava.");
                case QuickFixes.PowerSaver:
                    return Guid.TryParse(backup.Original, out var scheme) && SetScheme(scheme)
                        ? new QuickFixResult(true, "Plano de energia de volta como estava.")
                        : new QuickFixResult(false, "O Windows recusou o plano de energia de antes.");
                default:
                    return new QuickFixResult(false, "Correção desconhecida.");
            }
        }
        catch (Exception ex) { return new QuickFixResult(false, "Não deu para desfazer: " + ex.Message); }
    }

    private static QuickFixBackup Backup(string id, string original) => new() { Id = id, Original = original, At = DateTime.Now };

    // ---------------- Monitor ----------------

    private static QuickFixResult FixMonitor()
    {
        if (PcDiagnosticsCollector.ReadMonitor() is not { } before || before.MaxHz <= before.CurrentHz)
            return new QuickFixResult(true, "O monitor já está na taxa máxima.");
        if (!SetRefresh(before.MaxHz))
            return new QuickFixResult(false, $"O monitor não aceitou {before.MaxHz} Hz. Confira o cabo (DisplayPort ou HDMI 2.0+) e o driver de vídeo.");
        var after = PcDiagnosticsCollector.ReadMonitor();
        int now = after?.CurrentHz ?? 0;
        return now >= before.MaxHz - 1
            ? new QuickFixResult(true, $"Monitor agora em {now} Hz (antes {before.CurrentHz} Hz).", Backup(QuickFixes.MonitorHz, before.CurrentHz.ToString()))
            : new QuickFixResult(false, $"O Windows aceitou, mas o monitor continua em {now} Hz.", Backup(QuickFixes.MonitorHz, before.CurrentHz.ToString()));
    }

    private static bool SetRefresh(int hz)
    {
        var mode = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(null, -1, ref mode)) return false;
        mode.DisplayFrequency = hz;
        mode.Fields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency;
        if (ChangeDisplaySettingsEx(null, ref mode, IntPtr.Zero, CdsTest, IntPtr.Zero) != 0) return false;
        return ChangeDisplaySettingsEx(null, ref mode, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero) == 0;
    }

    // ---------------- Mouse ----------------

    private static QuickFixResult FixMouse()
    {
        var before = new int[3];
        if (!SystemParametersInfo(SpiGetMouse, 0, before, 0)) return new QuickFixResult(false, "O Windows não deixou ler o mouse.");
        if (before[2] == 0) return new QuickFixResult(true, "A aceleração do mouse já estava desligada.");
        if (!SystemParametersInfo(SpiSetMouse, 0, new[] { 0, 0, 0 }, SpifSave))
            return new QuickFixResult(false, "O Windows recusou a configuração do mouse.");
        var after = new int[3];
        SystemParametersInfo(SpiGetMouse, 0, after, 0);
        return new QuickFixResult(after[2] == 0, after[2] == 0 ? "Aceleração do mouse desligada: a mira fica 1:1." : "O Windows não desligou a aceleração.",
            Backup(QuickFixes.MouseAcceleration, string.Join(",", before)));
    }

    // ---------------- Teclado ----------------

    private static QuickFixResult FixFilterKeys()
    {
        int before = GetFilterFlags();
        if ((before & QuickFixes.FilterKeysOn) == 0) return new QuickFixResult(true, "As Teclas de Filtragem já estavam desligadas.");
        bool ok = SetFilterFlags(QuickFixes.WithoutFilterKeys(before)) && (GetFilterFlags() & QuickFixes.FilterKeysOn) == 0;
        return new QuickFixResult(ok, ok ? "Teclas de Filtragem desligadas: o teclado aceita toques rápidos de novo." : "O Windows não desligou as Teclas de Filtragem.",
            Backup(QuickFixes.FilterKeys, before.ToString()));
    }

    private static QuickFixResult FixHotkeys()
    {
        int sticky = GetStickyFlags(), filter = GetFilterFlags();
        if ((sticky & QuickFixes.HotkeyActive) == 0 && (filter & QuickFixes.HotkeyActive) == 0)
            return new QuickFixResult(true, "Os atalhos de acessibilidade já estavam desligados.");
        bool ok = SetStickyFlags(QuickFixes.WithoutHotkey(sticky)) && SetFilterFlags(QuickFixes.WithoutHotkey(filter)) &&
                  (GetStickyFlags() & QuickFixes.HotkeyActive) == 0 && (GetFilterFlags() & QuickFixes.HotkeyActive) == 0;
        return new QuickFixResult(ok, ok ? "Atalhos desligados: Shift 5 vezes não abre mais janela no meio do jogo." : "O Windows não desligou os atalhos.",
            Backup(QuickFixes.AccessibilityHotkeys, $"{sticky};{filter}"));
    }

    private static int GetFilterFlags()
    {
        var keys = new FilterKeysInfo { Size = (uint)Marshal.SizeOf<FilterKeysInfo>() };
        return SystemParametersInfo(SpiGetFilterKeys, keys.Size, ref keys, 0) ? (int)keys.Flags : 0;
    }

    private static bool SetFilterFlags(int flags)
    {
        var keys = new FilterKeysInfo { Size = (uint)Marshal.SizeOf<FilterKeysInfo>() };
        if (!SystemParametersInfo(SpiGetFilterKeys, keys.Size, ref keys, 0)) return false;
        keys.Flags = (uint)flags;
        return SystemParametersInfo(SpiSetFilterKeys, keys.Size, ref keys, SpifSave);
    }

    private static int GetStickyFlags()
    {
        var keys = new StickyKeysInfo { Size = (uint)Marshal.SizeOf<StickyKeysInfo>() };
        return SystemParametersInfo(SpiGetStickyKeys, keys.Size, ref keys, 0) ? (int)keys.Flags : 0;
    }

    private static bool SetStickyFlags(int flags)
    {
        var keys = new StickyKeysInfo { Size = (uint)Marshal.SizeOf<StickyKeysInfo>(), Flags = (uint)flags };
        return SystemParametersInfo(SpiSetStickyKeys, keys.Size, ref keys, SpifSave);
    }

    // ---------------- Barra de Jogo ----------------

    internal const string GameDvrKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

    private static QuickFixResult FixGameCapture()
    {
        using var key = Registry.CurrentUser.CreateSubKey(GameDvrKey);
        var before = key.GetValue("HistoricalCaptureEnabled") is int v ? v : 0;
        if (before == 0) return new QuickFixResult(true, "A gravação em segundo plano já estava desligada.");
        key.SetValue("HistoricalCaptureEnabled", 0, RegistryValueKind.DWord);
        bool ok = key.GetValue("HistoricalCaptureEnabled") is 0;
        return new QuickFixResult(ok, ok ? "Gravação em segundo plano desligada: a placa de vídeo para de gravar o jogo o tempo todo." : "O Windows não gravou a mudança.",
            Backup(QuickFixes.GameCapture, before.ToString()));
    }

    // ---------------- Plano de energia ----------------

    private static QuickFixResult FixPowerPlan()
    {
        var before = ActiveScheme();
        if (before is null) return new QuickFixResult(false, "O Windows não deixou ler o plano de energia.");
        if (!QuickFixes.IsPowerSaver(before.Value.ToString())) return new QuickFixResult(true, "O plano de energia já não é o Economia de energia.");
        if (!SetScheme(Guid.Parse(QuickFixes.BalancedScheme))) return new QuickFixResult(false, "O Windows recusou o plano Equilibrado.");
        bool ok = ActiveScheme()?.ToString() == QuickFixes.BalancedScheme;
        return new QuickFixResult(ok, ok ? "Plano de energia agora: Equilibrado (antes: Economia de energia)." : "O Windows não trocou o plano.",
            Backup(QuickFixes.PowerSaver, before.Value.ToString()));
    }

    /// <summary>Plano de energia ativo (também usado pelo diagnóstico); nulo quando não deu para ler.</summary>
    internal static Guid? ActiveScheme()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    private static bool SetScheme(Guid scheme) => PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0;

    // ---------------- Win32 ----------------

    private const uint SpiGetMouse = 0x0003, SpiSetMouse = 0x0004;
    private const uint SpiGetFilterKeys = 0x0032, SpiSetFilterKeys = 0x0033;
    private const uint SpiGetStickyKeys = 0x003A, SpiSetStickyKeys = 0x003B;
    private const uint SpifSave = 0x01 | 0x02; // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE
    private const int DmPelsWidth = 0x80000, DmPelsHeight = 0x100000, DmDisplayFrequency = 0x400000;
    private const uint CdsUpdateRegistry = 0x1, CdsTest = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct FilterKeysInfo { public uint Size, Flags, WaitMSec, DelayMSec, RepeatMSec, BounceMSec; }

    [StructLayout(LayoutKind.Sequential)]
    private struct StickyKeysInfo { public uint Size, Flags; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public int ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, int[] value, uint winIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref FilterKeysInfo value, uint winIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref StickyKeysInfo value, uint winIni);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr param);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr rootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr rootPowerKey, ref Guid schemeGuid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
