using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace HIDRA;

public partial class App : Application
{
    internal static bool StartInOptimizationTestMode { get; private set; }

    /// <summary>Login pelo site ligado (religado em 11 Dez 2026, depois de corrigir a pasta de pacote). false = desliga.</summary>
    internal const bool LoginEnabled = true;

    internal static bool LoginRequired => !StartInOptimizationTestMode || DemoBuild.IsOn;

    // Uma única instância desta base derivada, independente do RESET original.
    private static Mutex? _single;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

    internal static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Rede de segurança: todo erro não tratado vai para o registro em <see cref="CrashLog.DefaultFolder"/>. Com janela,
    /// também aparece um aviso de vidro e o app continua; nada é engolido em silêncio.
    /// </summary>
    private void InstallCrashHandlers(bool interactive)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error) CrashLog.Write(CrashLog.DefaultFolder, error, "Processo", DateTimeOffset.UtcNow);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            var path = CrashLog.Write(CrashLog.DefaultFolder, e.Exception, "Tarefa em segundo plano", DateTimeOffset.UtcNow);
            if (interactive) Dispatcher.BeginInvoke(new Action(() => ShowCrashNotice(path)));
        };
        if (!interactive) return;
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            ShowCrashNotice(CrashLog.Write(CrashLog.DefaultFolder, e.Exception, "Tela", DateTimeOffset.UtcNow));
        };
    }

    private static int _crashNoticeOpen;

    /// <summary>Erro inesperado já capturado por quem chamou (ex.: um evento assíncrono): registra e avisa.</summary>
    internal static void ReportUnexpected(Exception error, string source) =>
        ShowCrashNotice(CrashLog.Write(CrashLog.DefaultFolder, error, source, DateTimeOffset.UtcNow));

    private static void ShowCrashNotice(string? logPath)
    {
        // Uma rajada de erros mostra um aviso só (todos ficam no registro).
        if (Interlocked.Exchange(ref _crashNoticeOpen, 1) == 1) return;
        try
        {
            var owner = Current?.MainWindow is { IsLoaded: true } main ? main : null;
            GlassDialog.Tell(owner, "Erro inesperado", logPath is null
                ? "O HIDRA Optimizer encontrou um erro e não conseguiu registrá-lo."
                : "O erro foi registrado em " + logPath + ".");
        }
        catch (Exception) { /* sem tela para avisar: o registro já foi gravado */ }
        finally { Interlocked.Exchange(ref _crashNoticeOpen, 0); }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Auditoria R5: o núcleo publicado (BlackHole.Core.exe, asInvoker) só faz trabalho de administrador quando foi
        // aberto pelo lançador nativo (BlackHole.exe), que limpa CORECLR_*/DOTNET_*/COMPlus_*; aberto direto, passa a vez.
        // Antes de qualquer janela: em telas comuns o app não usa a placa de vídeo (RenderPolicy).
        if (RenderPolicy.UseSoftware(GetSystemMetrics(0), GetSystemMetrics(1)))
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        if (!PassesLauncherGate(e.Args)) return;
        // Auditoria R4: antes de tudo, trava (FileShare.Read) e tira o hash do exe, das DLLs e do lançador; o
        // restaurador e a instalação só copiam o que confere com estes hashes.
        RestorerReferences.CaptureForCurrentProcess(new[] { SetupPaths.ExecutableName });
        InstallCrashHandlers(interactive: SetupCommands.Parse(e.Args).Action == SetupAction.None &&
                                          HeadlessCommands.Parse(e.Args) == HeadlessCommand.None);
        // Idioma da interface (Configurações > Aplicativo): o tradutor liga antes de qualquer janela abrir.
        // Tema (HIDRA) também: as janelas já abrem com a paleta certa.
        try { var saved = AppSettings.Load(); Loc.SetLanguage(saved.Language); ThemeManager.Apply(saved.Theme); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Loc.SetLanguage("pt"); }
        Loc.Hook();
        // --install / --uninstall [--quiet]: o instalador roda e sai, sem janela principal.
        // "--test-mode" junto é opção desconhecida (Invalid): o modo de teste nunca chega a instalar nada.
        var setup = SetupCommands.Parse(e.Args);
        // Versão de teste: nunca instala, desinstala nem roda tarefas sem janela.
        if (DemoBuild.IsOn && (setup.Action != SetupAction.None || HeadlessCommands.Parse(e.Args) != HeadlessCommand.None)) { ShutdownMode = ShutdownMode.OnExplicitShutdown; Shutdown(SetupExitCodes.Cancelled); return; }
        if (setup.Action != SetupAction.None)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // O app publicado já abre como administrador; numa cópia sem administrador, instalar e desinstalar pedem elevação aqui (UAC) e devolvem o código da cópia elevada.
            if (!IsElevated() && setup.Action is SetupAction.Install or SetupAction.Uninstall)
            {
                Shutdown(Elevation.TryRunElevated(e.Args, out var elevatedCode) ? elevatedCode : SetupExitCodes.Cancelled);
                return;
            }
            var setupCode = SetupRuntime.Run(setup, new RestoreAllAdapter());
            // Desinstalado: a abertura com o Windows (Manutenção Programada) sai junto, para não sobrar atalho quebrado.
            if (setup.Action == SetupAction.Uninstall && setupCode == SetupExitCodes.Ok) AutoStart.Set(false);
            Shutdown(setupCode);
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

        StartInOptimizationTestMode = DemoBuild.IsOn || OptimizationTestSession.IsRequested(e.Args);
        // Regra do dono (11 Dez 2026): o app normal sempre abre como administrador. Sem ADM, pede o UAC e esta cópia fecha.
        if (!StartInOptimizationTestMode && !IsElevated())
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Elevation.TryRelaunchElevated(e.Args);
            Shutdown(0);
            return;
        }
        bool first;
        // A cópia de conferência (manifesto de teste, sem administrador) usa um nome próprio:
        // assim ela abre mesmo com o app normal, elevado, já em execução.
        var mutexName = OptimizationTestSession.GetInstanceMutexName(StartInOptimizationTestMode) + (IsElevated() ? "" : ".SemAdmin");
        try { _single = new Mutex(true, mutexName, out first); }
        catch (UnauthorizedAccessException) { first = false; } // criado por outra instância com outro nível de permissão

        if (!first)
        {
            IntPtr h = FindWindow(null, "HIDRA Optimizer");
            if (h != IntPtr.Zero)
            {
                if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
                SetForegroundWindow(h);
            }
            Shutdown();
            return;
        }
        base.OnStartup(e);
        // Regra do dono (14 Dez 2026): só abre pelo launcher BLACK HOLE (como a Riot). Sem o passe do launcher, abre o
        // launcher na aba do HIDRA e fecha. Fora: abertura com o Windows (--tray) e a volta da atualização.
        if (!StartInOptimizationTestMode && !LauncherPass.Exempt(e.Args) && !LauncherPass.Consume())
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!LauncherPass.OpenLauncher())
            {
                GlassDialog.Tell(null, "Abra pelo launcher BLACK HOLE",
                    "O HIDRA Optimizer abre só pelo launcher BLACK HOLE. Baixe o launcher em blackholecup.com.br/launcher, entre com o seu Discord e clique em ABRIR.");
                try { LinkOpener.Open(LauncherPass.LauncherPage); } catch { }
            }
            Shutdown(0);
            return;
        }
        if (!StartInOptimizationTestMode && OfferInstall()) return;
        // Diário de alterações ligado a todos os motores antes de a janela poder alterar algo.
        RestoreRuntime.InitializeForApp(IsElevated(), StartInOptimizationTestMode);
        // Trava de ativação: sem recibo pago (conta + ESTE PC) nem liberação de teste, o app não altera nada.
        // A cópia sem administrador só LÊ o PC (o recibo fica na pasta protegida, que ela nem consegue abrir); toda ação
        // reabre elevada (RequireAdmin) e é ali que a trava roda. O modo de teste da otimização (preview) passa direto.
        // Login do Hermes (3 Dez 2026): com a chave real, todo app (com ou sem administrador) precisa da conta do site
        // com licença ativa e ligada a ESTE PC. Sem chave real (build de teste) vale a trava antiga.
        if (LoginRequired)
        {
            var passes = RestoreRuntime.VerificationEnabled ? (!LoginEnabled || PassesHermesLogin()) : !IsElevated() || PassesActivationGate();
            if (!passes) { Shutdown(); return; }
        }
        // --tray: aberto pelo logon do Windows (Manutenção Programada) — fica só na bandeja até a pessoa abrir.
        var window = new MainWindow();
        if (!StartInOptimizationTestMode && AutoStart.IsTrayStart(e.Args) && window.StartsInTray) return;
        window.Show();
    }

    /// <summary>
    /// A tela principal só é montada DEPOIS do login (dono, 5 Dez 2026: "só montar o app depois de logado e com o
    /// Hermes comprado"). Com login salvo: a telinha confere a licença no site antes; só sem internet o recibo guardado
    /// (assinado pelo site, desta conta e deste PC, no prazo) abre o app. Sem login: Entrar com Discord.
    /// </summary>
    internal static bool PassesHermesLogin(string? notice = null)
    {
        var session = HermesAuth.Load();
        var previous = Current.ShutdownMode;
        Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            var start = notice is null && session is { Token.Length: > 0 } ? LoginStart.Renew : LoginStart.SignIn;
            var window = new LoginWindow(start, notice);
            window.ShowDialog();
            if (window.LoggedIn) { LicenseCheckedOnline = window.CheckedOnline; LoginUpdate = window.Update; }
            return window.LoggedIn;
        }
        finally { Current.ShutdownMode = previous; }
    }

    /// <summary>O login da abertura conferiu a licença no site (a janela principal não repete a conferência logo em seguida).</summary>
    internal static bool LicenseCheckedOnline { get; private set; }

    /// <summary>Oferta de atualização recebida no login da abertura (a janela principal oferece logo ao abrir).</summary>
    internal static HermesUpdateJson? LoginUpdate { get; private set; }

    /// <summary>Verdadeiro quando o app pode abrir. Travado: mostra a tela de ativação; só segue se a pessoa ativar (real ou teste).</summary>
    private static bool PassesActivationGate()
    {
        if (LicenseGate.HasAccess(RestoreRuntime.CurrentActivation())) return true;
        // Sem a janela principal ainda, fechar o diálogo fecharia o app (OnLastWindowClose): seguramos até decidir.
        var previous = Current.ShutdownMode;
        Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            var window = new ActivationWindow(RestoreRuntime.MachineFingerprint(),
                LicenseGate.AllowsTestActivation(RestoreRuntime.VerificationEnabled));
            window.ShowDialog();
            if (window.ActivatedInTest)
            {
                try { RestoreRuntime.ActivateTest(); }
                catch (Exception) { /* não conseguiu gravar a liberação: a tela volta no próximo boot */ }
            }
            return LicenseGate.HasAccess(RestoreRuntime.CurrentActivation());
        }
        finally { Current.ShutdownMode = previous; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    /// <summary>Verdadeiro quando segue; falso quando já encerrou (recusou ou abriu o lançador). Ver <see cref="LauncherContract"/>.</summary>
    private bool PassesLauncherGate(string[] args)
    {
        var path = Environment.ProcessPath;
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var launcher = path is null ? null : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, SetupPaths.ExecutableName);
        var decision = LauncherContract.Decide(path, IsElevated(), identity.IsSystem,
            Environment.GetEnvironmentVariable(LauncherContract.MarkerVariable) == "1",
            LauncherContract.DangerousIn(Environment.GetEnvironmentVariables()), launcher is not null && System.IO.File.Exists(launcher));
        if (decision == LaunchDecision.Continue) return true;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (decision == LaunchDecision.RelaunchThroughLauncher)
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo(launcher!) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(launcher!)! };
                foreach (var argument in args) start.ArgumentList.Add(argument);
                using var _ = System.Diagnostics.Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception) { /* a pessoa recusou o pedido de administrador */ }
            Shutdown();
            return false;
        }
        try { GlassDialog.Tell(null, "Abra pelo HIDRA.exe", LauncherContract.RefusedMessage); }
        catch (Exception) { /* sem tela: o código de saída basta */ }
        Shutdown(13);
        return false;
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
            if (!GlassDialog.Ask(null, "Instalar o HIDRA Optimizer?",
                    "Fica em Arquivos de Programas, com atalhos na área de trabalho e no menu Iniciar.", "INSTALAR", "SÓ ABRIR"))
                return false;
            // Sem administrador, a instalação roda numa cópia elevada (UAC) e esta espera o resultado.
            var installCode = IsElevated()
                ? SetupRuntime.Run(new SetupCommand(SetupAction.Install, Quiet: false), new RestoreAllAdapter())
                : Elevation.TryRunElevated(new[] { SetupCommands.InstallFlag }, out var elevatedCode) ? elevatedCode : SetupExitCodes.Cancelled;
            if (installCode != SetupExitCodes.Ok)
                return false;
            // A instalada usa a mesma trava de instância única: solta antes de abri-la.
            try { _single?.ReleaseMutex(); } catch (ApplicationException) { }
            _single?.Dispose();
            _single = null;
            try
            {
                using var installed = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(layout.InstalledExecutable)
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
