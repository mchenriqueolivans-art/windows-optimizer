using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace ResetExplode;

public partial class App : Application
{
    internal static bool StartInOptimizationTestMode { get; private set; }

    // Uma única instância desta base derivada, independente do RESET original.
    private static Mutex? _single;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

    private static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // --install / --uninstall [--quiet]: o instalador roda e sai, sem janela principal.
        // "--test-mode" junto é opção desconhecida (Invalid): o modo de teste nunca chega a instalar nada.
        var setup = SetupCommands.Parse(e.Args);
        if (setup.Action != SetupAction.None)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(SetupRuntime.Run(setup, new RestoreAllAdapter()));
            return;
        }

        // --restore-all e --subscription-check: sem janela, decidem e saem com um código (tarefa de logon).
        var headless = HeadlessCommands.Parse(e.Args);
        if (headless != HeadlessCommand.None)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(RestoreRuntime.RunHeadless(headless, IsElevated()));
            return;
        }

        StartInOptimizationTestMode = OptimizationTestSession.IsRequested(e.Args);
        bool first;
        // A cópia de conferência (manifesto de teste, sem administrador) usa um nome próprio:
        // assim ela abre mesmo com o app normal, elevado, já em execução.
        var mutexName = OptimizationTestSession.GetInstanceMutexName(StartInOptimizationTestMode) + (IsElevated() ? "" : ".SemAdmin");
        try { _single = new Mutex(true, mutexName, out first); }
        catch (UnauthorizedAccessException) { first = false; } // criado por outra instância com outro nível de permissão

        if (!first)
        {
            IntPtr h = FindWindow(null, "BLACK HOLE");
            if (h != IntPtr.Zero)
            {
                if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
                SetForegroundWindow(h);
            }
            Shutdown();
            return;
        }
        base.OnStartup(e);
        if (!StartInOptimizationTestMode && OfferInstall()) return;
        // Diário de alterações ligado a todos os motores antes de a janela poder alterar algo.
        RestoreRuntime.InitializeForApp(IsElevated(), StartInOptimizationTestMode);
        new MainWindow().Show();
    }

    /// <summary>
    /// BlackHole.exe aberto fora de Arquivos de Programas (baixado): pergunta se instala. Instalado com sucesso,
    /// abre a cópia instalada e esta sai (devolve verdadeiro). "Só abrir" ou falha: segue com esta cópia.
    /// </summary>
    private bool OfferInstall()
    {
        SetupLayout layout;
        try
        {
            layout = SetupRuntime.DefaultLayout();
            if (!SetupCommands.ShouldOfferInstall(Environment.ProcessPath, layout)) return false;
        }
        catch (ArgumentException) { return false; }

        var previous = ShutdownMode;
        ShutdownMode = ShutdownMode.OnExplicitShutdown; // as janelas de vidro fecham sem encerrar o app
        try
        {
            if (!GlassDialog.Ask(null, "Instalar o BLACK HOLE?",
                    "Fica em Arquivos de Programas, com atalhos na área de trabalho e no menu Iniciar.", "INSTALAR", "SÓ ABRIR"))
                return false;
            if (SetupRuntime.Run(new SetupCommand(SetupAction.Install, Quiet: false), new RestoreAllAdapter()) != SetupExitCodes.Ok)
                return false;
            // A instalada usa a mesma trava de instância única: solta antes de abri-la.
            try { _single?.ReleaseMutex(); } catch (ApplicationException) { }
            _single?.Dispose();
            _single = null;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(layout.InstalledExecutable)
                    { UseShellExecute = false, WorkingDirectory = layout.InstallDirectory });
            }
            catch (Exception) { return false; } // não abriu a instalada: continua nesta
            Shutdown();
            return true;
        }
        finally
        {
            ShutdownMode = previous;
        }
    }
}
