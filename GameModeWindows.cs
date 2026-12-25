using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace ResetExplode;

// Modo de Jogo — implementações reais das interfaces de GameModeModels.cs.
//
// AINDA NÃO VERIFICADO NUM WINDOWS DE VERDADE (só em simulação, que lê e planeja sem fechar nada). O botão MODO DE
// JOGO (MainWindow.GameMode.cs) usa estas classes fora do modo de teste.
// Regras deste arquivo:
//  - Programas auxiliares só são iniciados por caminho absoluto dentro de %SystemRoot%\System32 ou de uma pasta de
//    instalação conferida (registro + arquivo existente + Arquivos de Programas).
//  - Nenhuma linha de comando é montada com texto lido de outro processo. Os únicos valores de fora que viram argumento
//    são GUIDs de máquina do VirtualBox (relidos como Guid) e caminhos .vmx do VMware (conferidos no disco), sempre por
//    ArgumentList, nunca concatenados.
//  - Qualquer falha de leitura vira "desconhecido" ou lista vazia, e o planejador então mantém o programa aberto.

internal static class Win32
{
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint TOKEN_QUERY = 0x0008;
    public const uint TH32CS_SNAPPROCESS = 0x00000002;
    public const uint WM_CLOSE = 0x0010;
    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TOOLWINDOW = 0x00000080L;
    public const uint GW_OWNER = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, char[] buffer, ref uint size);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetProcessTimes(IntPtr h, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll")] public static extern bool ProcessIdToSessionId(int pid, out int session);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    public static string? ImagePath(IntPtr handle)
    {
        var buffer = new char[32768];
        uint size = (uint)buffer.Length;
        return QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    /// <summary>Janelas de topo visíveis, sem dono e que não são de ferramenta, agrupadas por processo.</summary>
    public static Dictionary<int, List<IntPtr>> VisibleTopLevelWindows()
    {
        var map = new Dictionary<int, List<IntPtr>>();
        EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
                if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
                GetWindowThreadProcessId(hwnd, out int pid);
                if (pid <= 0) return true;
                if (!map.TryGetValue(pid, out var list)) map[pid] = list = new List<IntPtr>();
                list.Add(hwnd);
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return map;
    }
}

/// <summary>Fotografia dos processos via Toolhelp (pai), imagem completa, sessão, dono, hora de início e janelas visíveis.</summary>
public sealed class WindowsProcessSource : IProcessSource
{
    public IReadOnlyList<ProcessSnapshot> Snapshot()
    {
        try
        {
            var parents = ReadParents();
            var windows = Win32.VisibleTopLevelWindows();
            var listening = TcpTable.ListeningPids(); // nulo = tabela ilegível: ninguém é tratado como "sem servidor"
            var me = WindowsIdentity.GetCurrent().User;
            var list = new List<ProcessSnapshot>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        int pid = p.Id;
                        string name = SafeName(p);
                        string? path = null;
                        DateTime? start = null;
                        var owner = ProcessOwner.Unknown;
                        IntPtr h = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                        if (h != IntPtr.Zero)
                        {
                            try
                            {
                                path = Win32.ImagePath(h);
                                if (Win32.GetProcessTimes(h, out long created, out _, out _, out _) && created > 0) start = DateTime.FromFileTimeUtc(created);
                                owner = OwnerOf(h, me);
                            }
                            finally { Win32.CloseHandle(h); }
                        }
                        int session = Win32.ProcessIdToSessionId(pid, out int s) ? s : -2;
                        long memory = 0;
                        try { memory = p.WorkingSet64; } catch { }
                        list.Add(new ProcessSnapshot(pid, name, path, parents.GetValueOrDefault(pid), windows.ContainsKey(pid), session, memory)
                        { Owner = owner, StartTimeUtc = start, ListensOnTcp = listening?.Contains(pid) });
                    }
                    catch { }
                }
            }
            return list;
        }
        catch { return Array.Empty<ProcessSnapshot>(); }
    }

    private static string SafeName(Process p)
    {
        try { return p.ProcessName + ".exe"; } catch { return ""; }
    }

    private static ProcessOwner OwnerOf(IntPtr process, SecurityIdentifier? me)
    {
        if (!Win32.OpenProcessToken(process, Win32.TOKEN_QUERY, out IntPtr token)) return ProcessOwner.Unknown;
        try
        {
            using var id = new WindowsIdentity(token);
            var user = id.User;
            if (user == null) return ProcessOwner.Unknown;
            if (me != null && user.Equals(me)) return ProcessOwner.CurrentUser;
            if (user.IsWellKnown(WellKnownSidType.LocalSystemSid) || user.IsWellKnown(WellKnownSidType.LocalServiceSid) || user.IsWellKnown(WellKnownSidType.NetworkServiceSid))
                return ProcessOwner.System;
            return ProcessOwner.OtherUser;
        }
        catch { return ProcessOwner.Unknown; }
        finally { Win32.CloseHandle(token); }
    }

    private static Dictionary<int, int> ReadParents()
    {
        var map = new Dictionary<int, int>();
        IntPtr snap = Win32.CreateToolhelp32Snapshot(Win32.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var e = new Win32.PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<Win32.PROCESSENTRY32W>() };
            if (!Win32.Process32FirstW(snap, ref e)) return map;
            do { map[(int)e.th32ProcessID] = (int)e.th32ParentProcessID; } while (Win32.Process32NextW(snap, ref e));
        }
        finally { Win32.CloseHandle(snap); }
        return map;
    }
}

/// <summary>Fecha processos: WM_CLOSE nas janelas (como clicar no X), espera e, só quando o executor pede, encerra.</summary>
public sealed class WindowsProcessCloser : IProcessCloser
{
    public ProcessLiveState Inspect(ProcessSnapshot planned)
    {
        try
        {
            using var p = Process.GetProcessById(planned.Pid);
            if (p.HasExited) return ProcessLiveState.Gone;
            bool same = SameIdentity(p, planned);
            bool window = Win32.VisibleTopLevelWindows().ContainsKey(planned.Pid);
            // O plano autoriza fechar após o prazo independentemente da resposta. Consultar
            // Process.Responding poderia acrescentar vários segundos por janela travada.
            return new ProcessLiveState(true, same, window);
        }
        catch (ArgumentException) { return ProcessLiveState.Gone; }
        catch (InvalidOperationException) { return ProcessLiveState.Gone; }
    }

    /// <summary>
    /// Só WM_CLOSE nas janelas visíveis. <paramref name="gracefulExitArgs"/> é ignorado: este processo é elevado e
    /// nunca inicia o executável de outro programa (o antigo "steam.exe -shutdown" saía com o token de administrador).
    /// </summary>
    public bool RequestClose(ProcessSnapshot planned, string? gracefulExitArgs)
    {
        try
        {
            if (!Win32.VisibleTopLevelWindows().TryGetValue(planned.Pid, out var windows) || windows.Count == 0) return false;
            using var p = Process.GetProcessById(planned.Pid);
            if (!SameIdentity(p, planned)) return false;
            bool any = false;
            foreach (var hwnd in windows)
                if (Win32.GetWindowThreadProcessId(hwnd, out int owner) != 0 && owner == planned.Pid)
                    any |= Win32.PostMessageW(hwnd, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            return any;
        }
        catch { return false; }
    }

    public bool WaitForExit(ProcessSnapshot planned, TimeSpan timeout)
    {
        try
        {
            using var p = Process.GetProcessById(planned.Pid);
            if (!SameIdentity(p, planned)) return true; // o processo planejado já não existe
            int ms = (int)Math.Clamp(timeout.TotalMilliseconds, 0, int.MaxValue);
            return p.WaitForExit(ms);
        }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return true; }
        catch (Win32Exception) { return false; }
    }

    public bool ForceClose(ProcessSnapshot planned)
    {
        try
        {
            using var p = Process.GetProcessById(planned.Pid);
            if (planned.StartTimeUtc == null || planned.Owner != ProcessOwner.CurrentUser ||
                !SameIdentity(p, planned)) return false; // nunca encerra um PID reaproveitado
            p.Kill(entireProcessTree: false);
            return true;
        }
        catch { return false; }
    }

    private static bool SameIdentity(Process p, ProcessSnapshot planned)
    {
        try
        {
            if (p.SessionId != planned.SessionId || planned.StartTimeUtc is { } start && p.StartTime.ToUniversalTime() != start) return false;
            IntPtr h = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
            if (h == IntPtr.Zero) return false;
            try { return GameModeCatalog.SamePath(Win32.ImagePath(h), planned.ExePath); }
            finally { Win32.CloseHandle(h); }
        }
        catch { return false; }
    }
}

/// <summary>Navegador padrão: ProgId de https em UserChoice → comando "open" do ProgId → executável existente.</summary>
public sealed class WindowsDefaultBrowser : IDefaultBrowser
{
    public string? ExecutablePath()
    {
        try
        {
            using var choice = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            string? progId = choice?.GetValue("ProgId") as string;
            if (string.IsNullOrWhiteSpace(progId) || progId.IndexOfAny(new[] { '\\', '/' }) >= 0) return null;
            using var cmd = Registry.ClassesRoot.OpenSubKey(progId + @"\shell\open\command");
            string? exe = GameModeDetectionRules.ExecutableFromCommand(cmd?.GetValue(null) as string);
            return exe != null && File.Exists(exe) ? Path.GetFullPath(exe) : null;
        }
        catch { return null; }
    }
}

/// <summary>
/// Discord em chamada pelo Core Audio: sessão de captura (microfone) ativa de um processo do Discord = em chamada.
/// Qualquer falha de COM = desconhecido (o Discord fica aberto).
/// </summary>
public sealed class WindowsVoiceCallDetector : IVoiceCallDetector
{
    public DetectionState DiscordInCall(IReadOnlyList<ProcessSnapshot> processes)
    {
        var discordPids = processes.Where(p => GameModeCatalog.Discord.Matches(GameModeCatalog.Normalize(p.Name), p.ExePath)).Select(p => p.Pid).ToHashSet();
        if (discordPids.Count == 0) return DetectionState.No;
        bool? capture = CoreAudio.AnyActiveSession(CoreAudio.EDataFlow.eCapture, discordPids);
        bool? render = CoreAudio.AnyActiveSession(CoreAudio.EDataFlow.eRender, discordPids);
        return GameModeDetectionRules.DiscordInCall(true, capture, render);
    }

    /// <summary>
    /// Teams, Zoom, Skype, WhatsApp, Telegram, Signal e Slack: a mesma leitura, contando também os processos filhos
    /// (o Teams novo e o WhatsApp tocam áudio por um WebView2 filho).
    /// </summary>
    public DetectionState CommunicatorsInCall(IReadOnlyList<ProcessSnapshot> processes)
    {
        var roots = processes.Where(p => GameModeCatalog.Communicators.Matches(GameModeCatalog.Normalize(p.Name), p.ExePath)).Select(p => p.Pid).ToHashSet();
        if (roots.Count == 0) return DetectionState.No;
        var pids = new HashSet<int>(roots);
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var p in processes)
                if (!pids.Contains(p.Pid) && pids.Contains(p.ParentPid)) grew |= pids.Add(p.Pid);
        }
        bool? capture = CoreAudio.AnyActiveSession(CoreAudio.EDataFlow.eCapture, pids);
        bool? render = CoreAudio.AnyActiveSession(CoreAudio.EDataFlow.eRender, pids);
        return GameModeDetectionRules.VoiceCall(true, capture, render);
    }
}

internal static class CoreAudio
{
    public enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    private const int DEVICE_STATE_ACTIVE = 1;
    private const int CLSCTX_ALL = 23;
    private const int AudioSessionStateActive = 1;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow flow, int stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid param);
        [PreserveSig] int SetGroupingParam(IntPtr param, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out int pid);
    }

    /// <summary>true/false com leitura limpa; null se qualquer parte falhou.</summary>
    public static bool? AnyActiveSession(EDataFlow flow, HashSet<int> pids)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out var devices) != 0) return null;
            if (devices.GetCount(out int count) != 0) return null;
            var iid = typeof(IAudioSessionManager2).GUID;
            for (int i = 0; i < count; i++)
            {
                if (devices.Item(i, out var device) != 0) return null;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object o) != 0) return null;
                var manager = (IAudioSessionManager2)o;
                if (manager.GetSessionEnumerator(out var sessions) != 0) return null;
                if (sessions.GetCount(out int n) != 0) return null;
                for (int j = 0; j < n; j++)
                {
                    if (sessions.GetSession(j, out var session) != 0) return null;
                    if (session.GetState(out int state) != 0) return null;
                    if (state != AudioSessionStateActive) continue;
                    session.GetProcessId(out int pid); // sessões multiprocesso devolvem erro e pid 0: não contam
                    if (pids.Contains(pid)) return true;
                }
            }
            return false;
        }
        catch { return null; }
    }
}

/// <summary>
/// OBS ao vivo ou gravando: auxiliar de gravação (obs-ffmpeg-mux) aberto, ou conexão TCP do OBS para a porta 1935 (RTMP).
/// Conexão do OBS para a porta 443 pode ser RTMPS: responde "desconhecido" (o OBS fica aberto).
/// </summary>
public sealed class WindowsStreamingDetector : IStreamingDetector
{
    public DetectionState ObsLiveOrRecording(IReadOnlyList<ProcessSnapshot> processes)
    {
        var obs = processes.Where(p => GameModeCatalog.ObsMain.Matches(GameModeCatalog.Normalize(p.Name), p.ExePath)).Select(p => p.Pid).ToHashSet();
        if (obs.Count == 0) return DetectionState.No;
        bool helper = processes.Any(p => GameModeCatalog.ObsRecordingHelper.Matches(GameModeCatalog.Normalize(p.Name), p.ExePath));
        var ports = TcpTable.RemotePortsOwnedBy(obs);
        bool? rtmp = ports == null ? null : ports.Contains(1935);
        bool? tls = ports == null ? null : ports.Contains(443);
        // A gravação comum do OBS roda no obs-ffmpeg-mux; o arquivo em uso não é conferido separadamente.
        return GameModeDetectionRules.ObsLiveOrRecording(true, helper, rtmp, tls, recordingFileInUse: false);
    }
}

internal static class TcpTable
{
    private const int AF_INET = 2, AF_INET6 = 23;
    private const int TCP_TABLE_OWNER_PID_CONNECTIONS = 4;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    /// <summary>Portas remotas das conexões TCP dos processos dados; null se a tabela não pôde ser lida.</summary>
    public static HashSet<int>? RemotePortsOwnedBy(HashSet<int> pids)
    {
        var ports = new HashSet<int>();
        // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, owningPid (6 x 4 bytes)
        if (!Read(AF_INET, 24, 16, 20, pids, ports)) return null;
        // MIB_TCP6ROW_OWNER_PID: localAddr[16], localScope, localPort, remoteAddr[16], remoteScope, remotePort, state, owningPid
        if (!Read(AF_INET6, 56, 44, 52, pids, ports)) return null;
        return ports;
    }

    private const int TCP_TABLE_OWNER_PID_LISTENER = 3;

    /// <summary>PIDs com porta TCP em escuta (IPv4 e IPv6); null se a tabela não pôde ser lida.</summary>
    public static HashSet<int>? ListeningPids()
    {
        var pids = new HashSet<int>();
        foreach (var (af, rowSize, pidOffset) in new[] { (AF_INET, 24, 20), (AF_INET6, 56, 52) })
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, TCP_TABLE_OWNER_PID_LISTENER, 0);
            if (size <= 0) return null;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buffer, ref size, false, af, TCP_TABLE_OWNER_PID_LISTENER, 0) != 0) return null;
                int count = Marshal.ReadInt32(buffer);
                for (int i = 0; i < count; i++) pids.Add(Marshal.ReadInt32(buffer + 4 + i * rowSize, pidOffset));
            }
            catch { return null; }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return pids;
    }

    private static bool Read(int af, int rowSize, int remotePortOffset, int pidOffset, HashSet<int> pids, HashSet<int> ports)
    {
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, TCP_TABLE_OWNER_PID_CONNECTIONS, 0);
        if (size <= 0) return false;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, af, TCP_TABLE_OWNER_PID_CONNECTIONS, 0) != 0) return false;
            int count = Marshal.ReadInt32(buffer);
            for (int i = 0; i < count; i++)
            {
                IntPtr row = buffer + 4 + i * rowSize;
                int pid = Marshal.ReadInt32(row, pidOffset);
                if (!pids.Contains(pid)) continue;
                int raw = Marshal.ReadInt32(row, remotePortOffset);
                ports.Add(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF)); // porta em ordem de rede nos 2 bytes baixos
            }
            return true;
        }
        catch { return false; }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}

/// <summary>
/// Desliga produtos de virtualização de forma limpa. Nunca encerra o processo da máquina virtual.
/// WSL: wsl.exe --shutdown (System32). Hyper-V: salva o estado das VMs ligadas pelo WMI (Msvm_ComputerSystem do Hyper-V).
/// VirtualBox: VBoxManage controlvm &lt;uuid&gt; savestate. VMware: vmrun suspend &lt;.vmx&gt;. Docker Desktop: docker desktop stop.
/// </summary>
public sealed class WindowsVmController : IVmController
{
    private static string System32 => Environment.GetFolderPath(Environment.SpecialFolder.System);

    public VmProbe Probe(VmProduct product)
    {
        try
        {
            switch (product)
            {
                case VmProduct.Wsl:
                    if (!File.Exists(Path.Combine(System32, "wsl.exe"))) return VmProbe.NotInstalled;
                    return AnyRunning("vmmemwsl", "wslhost", "wslrelay") ? VmProbe.Running : AnyRunning("vmmem") ? VmProbe.Unknown : VmProbe.Idle;
                case VmProduct.HyperV:
                    if (!File.Exists(Path.Combine(System32, "vmms.exe"))) return VmProbe.NotInstalled;
                    return AnyRunning("vmwp") ? VmProbe.Running : VmProbe.Idle;
                case VmProduct.VirtualBox:
                    if (VBoxManage() == null) return VmProbe.NotInstalled;
                    return AnyRunning("VirtualBoxVM", "VBoxHeadless") ? VmProbe.Running : VmProbe.Idle;
                case VmProduct.VMware:
                    if (VmRun() == null) return VmProbe.NotInstalled;
                    return AnyRunning("vmware-vmx") ? VmProbe.Running : VmProbe.Idle;
                case VmProduct.DockerDesktop:
                    if (DockerCli() == null) return VmProbe.NotInstalled;
                    return AnyRunning("Docker Desktop", "com.docker.backend") ? VmProbe.Running : VmProbe.Idle;
            }
        }
        catch { }
        return VmProbe.Unknown;
    }

    public VmShutdownResult ShutDownCleanly(VmProduct product, TimeSpan timeout)
    {
        try
        {
            switch (product)
            {
                case VmProduct.Wsl:
                {
                    var r = Run(Path.Combine(System32, "wsl.exe"), timeout, "--shutdown");
                    return new VmShutdownResult(r.ExitCode == 0, 0, r.ExitCode == 0 ? "" : "wsl --shutdown não confirmou.");
                }
                case VmProduct.HyperV:
                {
                    // Pelo WMI do Hyper-V, dentro deste processo: nada de PowerShell elevado carregando módulos da pasta
                    // do usuário (SEGURANCA I2). 6 = Offline = salvar o estado.
                    int ok = 0, total = 0;
                    foreach (var vm in RunningHyperVMachines())
                        using (vm)
                        {
                            total++;
                            using var parameters = vm.GetMethodParameters("RequestStateChange");
                            parameters["RequestedState"] = (ushort)6;
                            using var result = vm.InvokeMethod("RequestStateChange", parameters, null);
                            if (GameModeVmText.HyperVAccepted(Convert.ToUInt32(result?["ReturnValue"] ?? 1u))) ok++;
                        }
                    return new VmShutdownResult(ok == total, ok, ok == total ? "Pedido de salvar o estado aceito." : $"{total - ok} máquina(s) do Hyper-V recusaram salvar o estado.");
                }
                case VmProduct.VirtualBox:
                {
                    string? exe = VBoxManage();
                    if (exe == null) return new VmShutdownResult(false, 0, "VBoxManage não encontrado.");
                    var list = Run(exe, timeout, "list", "runningvms");
                    int ok = 0, total = 0;
                    foreach (var id in GameModeVmText.VirtualBoxRunningIds(list.Output))
                    {
                        total++;
                        if (Run(exe, timeout, "controlvm", id.ToString("D"), "savestate").ExitCode == 0) ok++;
                    }
                    return new VmShutdownResult(list.ExitCode == 0 && ok == total, ok, ok == total ? "Estado salvo." : $"{total - ok} máquina(s) não salvaram o estado.");
                }
                case VmProduct.VMware:
                {
                    string? exe = VmRun();
                    if (exe == null) return new VmShutdownResult(false, 0, "vmrun não encontrado.");
                    var list = Run(exe, timeout, "list");
                    int ok = 0, total = 0;
                    foreach (var vmx in GameModeVmText.VmwareRunningVmx(list.Output).Where(File.Exists))
                    {
                        total++;
                        if (Run(exe, timeout, "suspend", vmx).ExitCode == 0) ok++;
                    }
                    return new VmShutdownResult(list.ExitCode == 0 && ok == total, ok, ok == total ? "Máquinas suspensas." : $"{total - ok} máquina(s) não suspenderam.");
                }
                case VmProduct.DockerDesktop:
                {
                    string? exe = DockerCli();
                    if (exe == null) return new VmShutdownResult(false, 0, "Docker Desktop não encontrado.");
                    var r = Run(exe, timeout, "desktop", "stop");
                    return new VmShutdownResult(r.ExitCode == 0, 0, r.ExitCode == 0 ? "" : "Esta versão do Docker Desktop não aceitou o pedido de parar.");
                }
            }
        }
        catch (Exception ex) { return new VmShutdownResult(false, 0, ex.Message); }
        return new VmShutdownResult(false, 0, "Produto desconhecido.");
    }

    /// <summary>
    /// Máquinas do Hyper-V ligadas (EnabledState 2), lidas em <c>root\virtualization\v2</c>. O próprio host também é um
    /// Msvm_ComputerSystem; as máquinas virtuais são as que têm um GUID como Name (a legenda é traduzida).
    /// </summary>
    private static List<System.Management.ManagementObject> RunningHyperVMachines()
    {
        var scope = new System.Management.ManagementScope(@"\\.\root\virtualization\v2");
        scope.Connect();
        using var searcher = new System.Management.ManagementObjectSearcher(scope,
            new System.Management.ObjectQuery("SELECT * FROM Msvm_ComputerSystem WHERE EnabledState = 2"));
        var machines = new List<System.Management.ManagementObject>();
        foreach (System.Management.ManagementObject system in searcher.Get())
        {
            if (Guid.TryParse(system["Name"] as string, out _)) machines.Add(system);
            else system.Dispose();
        }
        return machines;
    }

    private static bool AnyRunning(params string[] names)
    {
        foreach (var n in names)
        {
            var found = Process.GetProcessesByName(n);
            bool any = found.Length > 0;
            foreach (var p in found) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    private static string? Verified(string? dir, string file)
    {
        if (string.IsNullOrWhiteSpace(dir)) return null;
        try
        {
            string full = Path.GetFullPath(Path.Combine(dir.Trim().Trim('"'), file));
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            bool trusted = GameModeCatalog.IsUnder(full, pf) || (pf86.Length > 0 && GameModeCatalog.IsUnder(full, pf86));
            return trusted && File.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    private static string? RegistryString(RegistryKey hive, string key, string value)
    {
        try { using var k = hive.OpenSubKey(key); return k?.GetValue(value) as string; } catch { return null; }
    }

    private static string? VBoxManage() =>
        Verified(RegistryString(Registry.LocalMachine, @"SOFTWARE\Oracle\VirtualBox", "InstallDir"), "VBoxManage.exe")
        ?? Verified(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Oracle", "VirtualBox"), "VBoxManage.exe");

    private static string? VmRun() =>
        Verified(RegistryString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\VMware, Inc.\VMware Workstation", "InstallPath"), "vmrun.exe")
        ?? Verified(RegistryString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\VMware, Inc.\VMware Player", "InstallPath"), "vmrun.exe");

    private static string? DockerCli() =>
        Verified(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Docker", "Docker", "resources", "bin"), "docker.exe");

    private sealed record RunResult(int ExitCode, string Output);

    private static RunResult Run(string exe, TimeSpan timeout, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p == null) return new RunResult(-1, "");
        var output = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit((int)Math.Clamp(timeout.TotalMilliseconds, 1000, int.MaxValue))) return new RunResult(-1, "");
        return new RunResult(p.ExitCode, output.Wait(2000) ? output.Result : "");
    }
}
