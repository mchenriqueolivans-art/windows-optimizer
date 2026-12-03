using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ResetExplode;

/// <summary>
/// Faixa do Dashboard trazida do NEXT: monitor (Hz e resolução da tela onde a janela está), GPU (nome e VRAM),
/// temperatura da CPU (só quando o sensor responde), Wi-Fi (rede e sinal) e ping real. Atualiza a cada ~10 s
/// enquanto o Dashboard está na tela; sem leitura, mostra "Indisp." e o motivo.
/// </summary>
public partial class MainWindow
{
    private bool _extrasBusy;
    private int _extrasTick;

    /// <summary>Chamado a cada tique do relógio do Dashboard (2 s): roda na 1ª vez e depois a cada 5 tiques.</summary>
    private void TickDashExtras()
    {
        if (_extrasTick++ % 5 == 0) RefreshDashExtras();
    }

    private async void RefreshDashExtras()
    {
        if (_extrasBusy || DashMonValue is null) return;
        _extrasBusy = true;
        try
        {
            ShowMonitorInfo();
            ShowGpuStrip();
            ShowTemperature();

            var (wlan, cable) = await Task.Run(() => (DashNetwork.ReadWlan(), DashNetwork.EthernetUp()));
            if (wlan is not null)
            {
                DashNetValue.Text = wlan.Ssid;
                DashNetSub.Text = wlan.Signal is int s ? $"Conectado, {DashNetwork.SignalWord(s)}  •  {s}%" : "Conectado";
            }
            else if (cable)
            {
                DashNetValue.Text = "Cabo";
                DashNetSub.Text = "Conectado por Ethernet";
            }
            else
            {
                DashNetValue.Text = "Sem rede";
                DashNetSub.Text = "Wi-Fi e cabo desconectados";
            }

            var ms = await DashNetwork.PingAsync();
            DashPingValue.Text = ms is int v ? $"{v} ms" : "Indisp.";
            DashPingSub.Text = ms is int w ? DashNetwork.PingWord(w) : "Sem resposta da internet";
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Faixa do Dashboard: " + ex.Message); }
        finally { _extrasBusy = false; }
    }

    private void ShowMonitorInfo()
    {
        var mode = CurrentDisplayMode();
        if (mode is { } m && m.Hz > 1)
        {
            DashMonValue.Text = $"{m.Hz} Hz";
            DashMonSub.Text = $"{m.Width} x {m.Height}";
        }
        else
        {
            DashMonValue.Text = "Indisp.";
            DashMonSub.Text = "Monitor não informado";
        }
    }

    private void ShowGpuStrip()
    {
        if (_gpus.Count == 0)
        {
            DashGpuValue.Text = "Lendo…";
            DashGpuSub.Text = "";
            return;
        }
        var g = _gpus[0];
        DashGpuValue.Text = HardwareNames.ShortGpuName(g.Name);
        DashGpuSub.Text = g.VramBytes > 0 ? $"{Gb((long)g.VramBytes)} VRAM" :
            HardwareNames.IsIntegratedGpu(g.Name) ? "Integrada" : "VRAM não informada";
    }

    /// <summary>Temperatura da CPU pelo mesmo sensor da página Meu PC; sem leitura, diz o motivo (não inventa número).</summary>
    private void ShowTemperature()
    {
        float? temp = null;
        if (_monitor.IsOpen && SensorMonitor.IsElevated)
        {
            try { _monitor.Refresh(); temp = _monitor.CpuTemperature; } catch { temp = null; }
        }
        if (temp is float t && t > 0)
        {
            DashTempValue.Text = $"{t:0} °C";
            DashTempSub.Text = t >= 90 ? "CPU muito quente" : t >= 80 ? "CPU quente" : "CPU";
            DashTempValue.Foreground = t >= 90 ? Res("Danger") : t >= 80 ? Res("Warn") : Res("Fg");
        }
        else
        {
            DashTempValue.Text = "Indisp.";
            DashTempValue.Foreground = Res("Fg");
            DashTempSub.Text = !SensorMonitor.IsElevated ? "Sensor só com administrador" : "Sensor indisponível";
        }
    }

    // ---- Modo de vídeo do monitor onde a janela está ----

    private (int Width, int Height, int Hz)? CurrentDisplayMode()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var monitor = MonitorFromWindow(hwnd, 2);
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfoEx(monitor, ref info)) return null;
            var dm = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            if (!EnumDisplaySettings(info.Device, -1 /* ENUM_CURRENT_SETTINGS */, ref dm)) return null;
            return (dm.PelsWidth, dm.PelsHeight, dm.DisplayFrequency);
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public NativeRectEx Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRectEx { public int Left, Top, Right, Bottom; }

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

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoEx(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DevMode devMode);
}
