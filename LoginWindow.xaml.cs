using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ResetExplode;

public enum LoginStart { SignIn, Renew }

/// <summary>
/// Telinha de login do Hermes (3 Dez 2026): pequena, sem moldura, com o orbe animado (halo pulsando, anéis girando,
/// ponto em órbita). Entrar abre o site no navegador (Discord) e espera a volta em 127.0.0.1; o site responde se a
/// conta tem licença e se este é o PC dela. Fechar sem entrar deixa <see cref="LoggedIn"/> falso e o app não abre.
/// </summary>
public partial class LoginWindow : Window
{
    // Marca do Discord (simple-icons, 24x24), só no botão "Entrar com Discord".
    private const string DiscordPath =
        "M20.317 4.3698a19.7913 19.7913 0 0 0-4.8851-1.5152.0741.0741 0 0 0-.0785.0371c-.211.3753-.4447.8648-.6083 1.2495-1.8447-.2762-3.68-.2762-5.4868 0-.1636-.3933-.4058-.8742-.6177-1.2495a.077.077 0 0 0-.0785-.037 19.7363 19.7363 0 0 0-4.8852 1.515.0699.0699 0 0 0-.0321.0277C.5334 9.0458-.319 13.5799.0992 18.0578a.0824.0824 0 0 0 .0312.0561c2.0528 1.5076 4.0413 2.4228 5.9929 3.0294a.0777.0777 0 0 0 .0842-.0276c.4616-.6304.8731-1.2952 1.226-1.9942a.076.076 0 0 0-.0416-.1057c-.6528-.2476-1.2743-.5495-1.8722-.8923a.077.077 0 0 1-.0076-.1277c.1258-.0943.2517-.1923.3718-.2914a.0743.0743 0 0 1 .0776-.0105c3.9278 1.7933 8.18 1.7933 12.0614 0a.0739.0739 0 0 1 .0785.0095c.1202.099.246.1981.3728.2924a.077.077 0 0 1-.0066.1276 12.2986 12.2986 0 0 1-1.873.8914.0766.0766 0 0 0-.0407.1067c.3604.698.7719 1.3628 1.225 1.9932a.076.076 0 0 0 .0842.0286c1.961-.6067 3.9495-1.5219 6.0023-3.0294a.077.077 0 0 0 .0313-.0552c.5004-5.177-.8382-9.6739-3.5485-13.6604a.061.061 0 0 0-.0312-.0286zM8.02 15.3312c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9555-2.4189 2.157-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.9555 2.4189-2.1569 2.4189zm7.9748 0c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9554-2.4189 2.1569-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.946 2.4189-2.1568 2.4189Z";

    private readonly LoginStart _start;
    private readonly List<AnimationClock> _loops = new();
    private CancellationTokenSource? _cts;
    private bool _cancelled;
    private string? _browserUrl;
    private Action? _primary, _secondary;

    /// <summary>Verdadeiro quando a conta entrou (licença ativa, este PC): o app pode abrir.</summary>
    public bool LoggedIn { get; private set; }
    /// <summary>Falso só quando entrou pelo recibo guardado, sem internet.</summary>
    public bool CheckedOnline { get; private set; } = true;

    /// <summary>Oferta de atualização que veio na renovação do login (a janela principal a usa logo ao abrir).</summary>
    public HermesUpdateJson? Update { get; private set; }
    public HermesSession? Session { get; private set; }

    public LoginWindow(LoginStart start, string? notice = null)
    {
        InitializeComponent();
        _start = start;
        try { DiscordIcon.Data = Geometry.Parse(DiscordPath); }
        catch (Exception) { DiscordIcon.Visibility = Visibility.Collapsed; }
        if (start == LoginStart.Renew) ShowChecking("Conferindo sua licença…", "Um instante.");
        else ShowIdle(notice);
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) =>
        {
            Entrance.Play(Body, 14, 280);
            StartLoops();
            if (_start == LoginStart.Renew) _ = RenewAsync();
        };
        Closed += (_, _) => { _cancelled = true; _cts?.Cancel(); };
    }

    // ---- estados ---------------------------------------------------------------------------------------------
    private void ShowIdle(string? notice = null) => Show(
        "Entre na sua conta",
        notice ?? "Use o mesmo Discord da compra no site da BLACK HOLE. É só uma vez: o login fica salvo neste PC.",
        "ENTRAR COM DISCORD", () => _ = SignInAsync(), discord: true, speed: 1);

    private void ShowChecking(string title, string sub) =>
        Show(title, sub, "CONFERINDO…", null, speed: 2.4);

    private void ShowFailed(string title, string sub, string retryText, Action retry) =>
        Show(title, sub, retryText, retry, secondary: "ENTRAR COM OUTRA CONTA", secondaryAction: () => _ = SignInAsync(), speed: 0.5);

    private void Show(string title, string sub, string primary, Action? primaryAction, bool discord = false,
        string? secondary = null, Action? secondaryAction = null, string? detailLabel = null, string? detail = null,
        string? name = null, double speed = 1)
    {
        TitleText.Text = Loc.T(title);
        NameText.Text = name ?? "";
        NameText.Visibility = string.IsNullOrEmpty(name) ? Visibility.Collapsed : Visibility.Visible;
        SubText.Text = Loc.T(sub);
        DetailBox.Visibility = detail is null ? Visibility.Collapsed : Visibility.Visible;
        DetailLabel.Text = Loc.T(detailLabel ?? "");
        DetailText.Text = detail ?? "";
        PrimaryText.Text = Loc.T(primary);
        DiscordIcon.Visibility = discord && DiscordIcon.Data is not null ? Visibility.Visible : Visibility.Collapsed;
        _primary = primaryAction;
        BtnPrimary.IsEnabled = primaryAction is not null;
        AutomationPropertiesName(BtnPrimary, primary);
        _secondary = secondaryAction;
        BtnSecondary.Visibility = secondary is null ? Visibility.Collapsed : Visibility.Visible;
        SecondaryText.Text = Loc.T(secondary ?? "");
        FootText.Text = Loc.T("Login pelo site da BLACK HOLE · 1 PC por conta");
        SetSpeed(speed);
        AnimateTextsIn();
    }

    private static void AutomationPropertiesName(DependencyObject element, string text) =>
        System.Windows.Automation.AutomationProperties.SetName(element, Loc.T(text));

    // ---- fluxos -------------------------------------------------------------------------------------------------
    private async Task SignInAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _cancelled = false;
        Show("Termine no navegador",
            "Abrimos o site da BLACK HOLE. Entre com o Discord e clique em Conectar ao HIDRA.",
            "ABRIR O SITE DE NOVO", ReopenBrowser, secondary: "CANCELAR", secondaryAction: CancelSignIn, speed: 1.8);
        var code = await HermesAuth.WaitBrowserCode(url => _browserUrl = url, _cts.Token);
        if (!IsLoaded) return;
        if (code is null)
        {
            if (_cancelled) ShowIdle();
            else ShowFailed("O tempo acabou", "Não recebemos o login em 5 minutos. Tente de novo.", "ENTRAR COM DISCORD", () => _ = SignInAsync());
            return;
        }
        BringToFront();
        await ActivateAsync(code, swap: false);
    }

    private async Task ActivateAsync(string code, bool swap)
    {
        ShowChecking("Conferindo sua licença…", "Ligando sua conta a este PC.");
        var reply = await HermesAuth.Activate(code, swap, CancellationToken.None);
        if (!IsLoaded) return;
        Handle(reply, code, swap);
    }

    private async Task RenewAsync()
    {
        ShowChecking("Conferindo sua licença…", "Um instante.");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var reply = await HermesAuth.Renew(cts.Token);
        if (!IsLoaded) return;
        if (reply.Ok && HermesAuth.Load() is { } session) { Update = reply.Update; Success(session, quick: true); return; }
        // Sem internet: o recibo guardado (assinado pelo site na última conferência, desta conta e deste PC) segura
        // até vencer. Site respondeu que acabou: nunca abre.
        if (reply.Error == HermesErrors.Offline && HermesAuth.Load() is { } saved && HermesGate.Opens(HermesAuth.OfflineVerdict(saved)))
        {
            try { HermesAuth.SyncProtectedReceipt(saved); } catch (Exception) { }
            CheckedOnline = false;
            Success(saved, quick: true);
            return;
        }
        Handle(reply, null, false);
    }

    private void Handle(HermesReply reply, string? code, bool swap)
    {
        if (reply.Ok)
        {
            Update = reply.Update;
            var session = HermesSession.FromReply(reply, null, DateTimeOffset.UtcNow);
            if (session is null) { ShowFailed("Não deu certo", "Resposta incompleta do site. Tente de novo.", "ENTRAR COM DISCORD", () => _ = SignInAsync()); return; }
            try { HermesAuth.Save(session); }
            catch (Exception ex)
            {
                ShowFailed("Não deu para salvar", Loc.T("O login não pôde ser guardado neste PC.") + " " + ex.Message, "TENTAR DE NOVO", () => _ = SignInAsync());
                return;
            }
            Success(session, quick: false);
            return;
        }
        switch (reply.Error)
        {
            case HermesErrors.OtherPc: ShowOtherPc(reply, code); break;
            case HermesErrors.NoLicense: ShowNoLicense(reply); break;
            case HermesErrors.SessionEnded: ShowIdle("Sua sessão foi encerrada. Entre de novo com o Discord."); break;
            case HermesErrors.CodeExpired:
                ShowFailed("O login expirou", "Passou tempo demais entre o site e o app. É só entrar de novo.", "ENTRAR COM DISCORD", () => _ = SignInAsync());
                break;
            case HermesErrors.Offline:
                ShowFailed("Sem conexão com o site", reply.Message, "TENTAR DE NOVO",
                    code is null ? () => _ = RenewAsync() : () => _ = ActivateAsync(code, swap));
                break;
            default:
                ShowFailed("Não deu certo", reply.Message.Length > 0 ? reply.Message : "Tente de novo em instantes.", "ENTRAR COM DISCORD", () => _ = SignInAsync());
                break;
        }
    }

    private void ShowOtherPc(HermesReply reply, string? code)
    {
        var pc = string.IsNullOrWhiteSpace(reply.CurrentPc) ? Loc.T("Outro computador") : reply.CurrentPc!;
        if (reply.CanSwap && code is not null)
        {
            Show("Conta ligada a outro PC",
                "A licença vale para 1 PC por vez. Você pode passar para este PC agora (1 troca a cada 30 dias).",
                "USAR ESTE PC", () => _ = ActivateAsync(code, swap: true),
                secondary: "ENTRAR COM OUTRA CONTA", secondaryAction: () => _ = SignInAsync(),
                detailLabel: "PC DA LICENÇA", detail: pc, speed: 0.6);
            return;
        }
        if (reply.CanSwap)
        {
            Show("Conta ligada a outro PC", "A licença está em outro PC. Entre de novo com o Discord para passar para este.",
                "ENTRAR COM DISCORD", () => _ = SignInAsync(), discord: true, detailLabel: "PC DA LICENÇA", detail: pc, speed: 0.6);
            return;
        }
        Show("Conta ligada a outro PC",
            "A licença vale para 1 PC por vez e a troca deste mês já foi usada. Precisa de ajuda? Fale com a BLACK HOLE no Discord.",
            "ENTRAR COM OUTRA CONTA", () => _ = SignInAsync(), detailLabel: "PC DA LICENÇA", detail: pc, speed: 0.4);
        if (reply.SwapAt is { } at) FootText.Text = Loc.T("Próxima troca liberada em") + " " + ShortDate.Day(at.ToLocalTime());
    }

    private void ShowNoLicense(HermesReply reply)
    {
        var account = reply.Account?.Name is { Length: > 0 } n ? n : null;
        Show("Sem licença ativa",
            reply.Message.Length > 0 ? reply.Message : "Esta conta não tem o HIDRA ativo.",
            "VER PLANOS", OpenPlans, secondary: "ENTRAR COM OUTRA CONTA", secondaryAction: () => _ = SignInAsync(),
            detailLabel: account is null ? null : "CONTA", detail: account, speed: 0.4);
        FootText.Text = Loc.T("Assinou agora? Clique em Entrar com outra conta e entre de novo.");
    }

    private void Success(HermesSession session, bool quick)
    {
        var sub = session.Staff ? Loc.T("Acesso da equipe BLACK HOLE.")
            : session.Until is { } until ? Loc.T("Licença ativa até") + " " + ShortDate.Day(until.ToLocalTime()) + "."
            : Loc.T("Licença ativa.");
        Show("Bem-vindo!", sub, "ABRINDO…", null, name: session.Name.Length > 0 ? session.Name : null, speed: 0);
        PlaySuccess();
        Session = session;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(quick ? 750 : 1500) };
        timer.Tick += (_, _) => { timer.Stop(); LoggedIn = true; Close(); };
        timer.Start();
    }

    // ---- botões -----------------------------------------------------------------------------------------------
    private void Primary_Click(object sender, RoutedEventArgs e) => _primary?.Invoke();
    private void Secondary_Click(object sender, RoutedEventArgs e) => _secondary?.Invoke();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void CancelSignIn()
    {
        _cancelled = true;
        _cts?.Cancel();
    }

    private void ReopenBrowser()
    {
        if (_browserUrl is null) return;
        try { LinkOpener.Open(_browserUrl); }
        catch (Exception) { }
    }

    private void OpenPlans()
    {
        try { LinkOpener.Open(HermesLogin.PlansUrl()); }
        catch (Exception) { }
    }

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Topmost = true;
        Activate();
        Topmost = false;
    }

    // ---- animação ------------------------------------------------------------------------------------------------
    private void StartLoops()
    {
        if (!SystemParameters.ClientAreaAnimation) return; // Windows com animações desligadas: orbe parado
        Loop(RingOuterTurn, RotateTransform.AngleProperty, 0, 360, 7, false);
        Loop(RingInnerTurn, RotateTransform.AngleProperty, 360, 0, 11, false);
        Loop(OrbitTurn, RotateTransform.AngleProperty, 0, 360, 3.4, false);
        Loop(HaloScale, ScaleTransform.ScaleXProperty, 0.88, 1.06, 1.7, true);
        Loop(HaloScale, ScaleTransform.ScaleYProperty, 0.88, 1.06, 1.7, true);
        SetSpeed(_start == LoginStart.Renew ? 2.4 : 1);
    }

    private void Loop(Animatable target, DependencyProperty property, double from, double to, double seconds, bool pulse)
    {
        var animation = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = pulse };
        if (pulse) animation.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
        var clock = animation.CreateClock();
        target.ApplyAnimationClock(property, clock);
        _loops.Add(clock);
    }

    /// <summary>Esperando: anéis rápidos. Parado (erro): devagar. Sucesso: param e somem.</summary>
    private void SetSpeed(double speed)
    {
        foreach (var clock in _loops)
            if (clock.Controller is { } c) c.SpeedRatio = Math.Max(speed, 0.0001);
        var visible = speed > 0 ? 1.0 : 0.0;
        foreach (var ring in new UIElement[] { RingOuter, RingInner, Orbit })
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(visible, TimeSpan.FromMilliseconds(280)));
    }

    private void AnimateTextsIn()
    {
        if (!IsLoaded) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Texts.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        TextsShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
    }

    private void PlaySuccess()
    {
        HaloEllipse.Fill = new RadialGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(0x55, 0x16, 0xA3, 0x4A), 0),
            new GradientStop(Color.FromArgb(0x1E, 0x16, 0xA3, 0x4A), 0.55),
            new GradientStop(Color.FromArgb(0x00, 0x16, 0xA3, 0x4A), 1),
        });
        CheckBadge.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        CheckMark.BeginAnimation(Shape_StrokeDashOffset, new DoubleAnimation(9, 0, TimeSpan.FromMilliseconds(420))
        {
            BeginTime = TimeSpan.FromMilliseconds(160), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        var pop = new DoubleAnimation(1, 1.1, TimeSpan.FromMilliseconds(170)) { AutoReverse = true, EasingFunction = new QuadraticEase() };
        CoreScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        CoreScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    private static readonly DependencyProperty Shape_StrokeDashOffset = System.Windows.Shapes.Shape.StrokeDashOffsetProperty;

    private void Terms_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e) => LinkOpener.Open(MainWindow.TermsUrl);
}
