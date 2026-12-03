using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ResetExplode;

/// <summary>
/// Ícone na área de notificação do Windows (a "setinha" dos apps em segundo plano). Enquanto o Hermes Optimizer roda,
/// ele fica aqui: clicar no ícone (ou "Abrir" no menu) traz a janela de volta; "Sair" encerra de verdade. As decisões
/// de comportamento são puras em <see cref="TrayBehavior"/>; aqui só a parte Win32 (uma janela só-mensagem + Shell_NotifyIcon).
/// Falhar ao criar o ícone não derruba o app: quem chama envolve em try/catch.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int TrayId = 1;
    private const int WM_APP = 0x8000;
    private const int TrayCallback = WM_APP + 1;

    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;

    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const int NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_INFO = 0x10;

    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly Action _onOpen;
    private readonly Action _onExit;
    private readonly HwndSource _source;
    private readonly IntPtr _hwnd;
    private readonly IntPtr _hIcon;
    private readonly bool _ownsIcon;
    private bool _disposed;

    public TrayIcon(Action onOpen, Action onExit)
    {
        _onOpen = onOpen;
        _onExit = onExit;

        // Janela só-mensagem (sem aparecer na tela nem na barra de tarefas) só para receber os cliques do ícone.
        _source = new HwndSource(new HwndSourceParameters("BlackHoleTray")
        {
            Width = 0,
            Height = 0,
            ParentWindow = HWND_MESSAGE,
        });
        _source.AddHook(WndProc);
        _hwnd = _source.Handle;

        _hIcon = LoadAppIcon(out _ownsIcon);

        var data = BaseData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = TrayCallback;
        data.hIcon = _hIcon;
        data.szTip = Loc.T(TrayBehavior.Tooltip);
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

    /// <summary>Balão "continua rodando aqui" — avisa onde o app foi parar na primeira vez que recolhe.</summary>
    public void ShowHint() => ShowBalloon(TrayBehavior.HintTitle, TrayBehavior.HintBody);

    /// <summary>Balão do Windows saindo do ícone (ex.: "Manutenção feita"). Textos longos são cortados no limite do Windows.</summary>
    public void ShowBalloon(string title, string body)
    {
        if (_disposed) return;
        title = Loc.T(title);
        body = Loc.T(body);
        var data = BaseData();
        data.uFlags = NIF_INFO;
        data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        data.szInfo = body.Length > 255 ? body[..255] : body;
        data.dwInfoFlags = 0; // NIIF_NONE
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != TrayCallback) return IntPtr.Zero;
        int evt = (int)(lParam.ToInt64() & 0xFFFF);
        switch (evt)
        {
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
                handled = true;
                _onOpen();
                break;
            case WM_RBUTTONUP:
            case WM_CONTEXTMENU:
                handled = true;
                ShowMenu();
                break;
        }
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        var menu = new ContextMenu();
        var open = new MenuItem { Header = TrayBehavior.OpenLabel, FontWeight = System.Windows.FontWeights.SemiBold };
        open.Click += (_, _) => _onOpen();
        var exit = new MenuItem { Header = TrayBehavior.ExitLabel };
        exit.Click += (_, _) => _onExit();
        menu.Items.Add(open);
        menu.Items.Add(new Separator());
        menu.Items.Add(exit);
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        // Sem isto, o menu não fecha ao clicar fora (janela só-mensagem não tem foco).
        SetForegroundWindow(_hwnd);
        menu.IsOpen = true;
    }

    private NOTIFYICONDATAW BaseData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = TrayId,
    };

    private static IntPtr LoadAppIcon(out bool owns)
    {
        // O ícone embutido no próprio exe (ApplicationIcon = Assets\app.ico).
        var path = Environment.ProcessPath;
        if (path != null)
        {
            var small = new IntPtr[1];
            if (ExtractIconEx(path, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero)
            {
                owns = true; // extraído: nosso, precisa DestroyIcon no fim.
                return small[0];
            }
        }
        owns = false; // ícone do sistema (compartilhado): não destruir.
        return LoadIcon(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            var data = BaseData();
            Shell_NotifyIcon(NIM_DELETE, ref data);
        }
        catch (Exception) { /* a área de notificação já pode ter saído: nada a fazer */ }
        _source.RemoveHook(WndProc);
        _source.Dispose();
        if (_ownsIcon && _hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, int nIcons);

    [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
}
