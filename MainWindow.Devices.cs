using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ResetExplode;

/// <summary>
/// Página Teste de Dispositivo (pedido do dono, 16 Dez 2026): Teste de Som, Teste de Voz, Teste de Teclado e Teste de Rede
/// (a Rede veio de Meu PC). Tudo medido no PC na hora; nada vai para o disco nem para a internet (a Rede usa o servidor
/// público de velocidade, como antes). O microfone e o teclado só ficam ligados enquanto a página está aberta.
/// </summary>
public partial class MainWindow
{
    // ================= Página =================

    private bool _devicesWired;

    private void EnsureDevices()
    {
        if (!_devicesWired)
        {
            _devicesWired = true;
            BuildKeyboard();
            PreviewKeyDown += Kb_PreviewKeyDown;
            PreviewKeyUp += Kb_PreviewKeyUp;
            Closed += (_, _) => { StopMic(); _toneCts?.Cancel(); };
        }
        if (DevTabKb.IsChecked == true && !_kbActive) SetKbActive(true);
        Task.Run(() => (AudioTest.OutputName(), AudioTest.InputName())).ContinueWith(t =>
        {
            var (o, i) = t.Result;
            SoundDevice.Text = Loc.T("Saída: ") + (o ?? Loc.T("nenhum fone ou caixa encontrado"));
            MicDevice.Text = Loc.T("Microfone: ") + (i ?? Loc.T("nenhum microfone encontrado"));
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Saiu da página: fecha o microfone, para o som e desliga o teclado.</summary>
    private void LeaveDevices()
    {
        StopMic();
        _toneCts?.Cancel();
        if (_kbActive) SetKbActive(false);
    }

    private void DevTab_Checked(object sender, RoutedEventArgs e)
    {
        if (DevKbPanel == null || DevNetworkPanel == null || DevAudioPanel == null) return;
        FrameworkElement selected = sender == DevTabNetwork ? DevNetworkPanel : sender == DevTabKb ? DevKbPanel : DevAudioPanel;
        foreach (var panel in new FrameworkElement[] { DevAudioPanel, DevNetworkPanel, DevKbPanel })
            panel.Visibility = panel == selected ? Visibility.Visible : Visibility.Collapsed;
        if (selected != DevAudioPanel) { StopMic(); _toneCts?.Cancel(); }
        SetKbActive(selected == DevKbPanel);
        if (IsLoaded) Entrance.Play(selected);
    }

    // ================= Teste de Som =================

    private CancellationTokenSource? _toneCts;
    private readonly SemaphoreSlim _playback = new(1, 1);

    private async Task PlayOneAsync(short[] samples, int channels, CancellationToken token)
    {
        await _playback.WaitAsync(token);
        try { await AudioTest.Play(samples, channels, token); }
        finally { _playback.Release(); }
    }

    private async void Tone_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) { SoundStatus.Text = "Aguarde o teste de voz terminar."; return; }
        if (_mic != null) { StopMic(); MicStatus.Text = "Microfone fechado para isolar o som."; }
        var tone = Enum.Parse<AudioTest.Tone>((string)((FrameworkElement)sender).Tag);
        _toneCts?.Cancel();
        var cts = _toneCts = new CancellationTokenSource();
        string name = tone switch
        {
            AudioTest.Tone.Left => "Tocando só na ESQUERDA…",
            AudioTest.Tone.Right => "Tocando só na DIREITA…",
            AudioTest.Tone.Both => "Tocando nos DOIS lados…",
            AudioTest.Tone.Bass => "Tocando GRAVE (60 Hz). Fone pequeno às vezes quase não toca esse.",
            _ => "Tocando AGUDO (10 kHz). Se não ouvir nada, pode ser o fone ou a idade da audição (normal).",
        };
        SoundStatus.Text = Loc.T(name);
        try
        {
            await PlayOneAsync(AudioTest.Make(tone), 2, cts.Token);
            if (!cts.IsCancellationRequested)
                SoundStatus.Text = tone is AudioTest.Tone.Left or AudioTest.Tone.Right
                    ? "Ouviu nos dois lados? Confira o áudio mono, o som espacial e os efeitos do fone."
                    : "Teste concluído.";
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) { if (!cts.IsCancellationRequested) SoundStatus.Text = Loc.T(ex.Message); }
        finally { if (_toneCts == cts) _toneCts = null; cts.Dispose(); }
    }

    // ================= Teste de Voz =================

    private MicSession? _mic;
    private DispatcherTimer? _micTimer;
    private float _micShown;
    private bool _recording;

    private bool OpenMic()
    {
        if (_mic != null) return true;
        try { _mic = new MicSession(); }
        catch (Exception ex) { MicStatus.Text = Loc.T(ex.Message); return false; }
        _micTimer ??= new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        _micTimer.Tick -= MicTick;
        _micTimer.Tick += MicTick;
        _micTimer.Start();
        return true;
    }

    private void MicTick(object? sender, EventArgs e)
    {
        if (_mic == null) return;
        // barra em escala de dB (-60 a 0), sobe na hora e desce devagar
        double db = AudioTest.Db(_mic.Peak);
        float target = (float)Math.Clamp((db + 60) / 60, 0, 1);
        _micShown = target > _micShown ? target : _micShown * 0.88f + target * 0.12f;
        MicLevel.ScaleX = _micShown;
        MicLevelFill.Background = db > -1 ? (Brush)FindResource("Danger") : (Brush)FindResource("VioletFill");
        MicLevelText.Text = db <= -90 ? Loc.T("Volume da voz: silêncio") : string.Format(Loc.T("Volume da voz: {0} dB"), Math.Round(db));
    }

    private void StopMic()
    {
        _micTimer?.Stop();
        _mic?.Dispose();
        _mic = null;
        _recording = false;
        if (BtnMicListen == null) return;
        BtnMicListen.Content = Loc.T("OUVIR MINHA VOZ");
        BtnMicRecord.IsEnabled = true;
        MicLevel.ScaleX = 0;
        _micShown = 0;
        MicLevelText.Text = Loc.T("Volume da voz: microfone fechado");
    }

    private bool _keyboardGuide;
    private int _guidePage;
    private int _guideLast;

    private void ShowMicPage(int page)
    {
        var guide = _keyboardGuide ? DiagnosticShortcuts.KeyboardGuide : DiagnosticShortcuts.MicrophoneGuide;
        var steps = DiagnosticShortcuts.Steps(guide.HowTo);
        _guideLast = steps.Count - 1;
        _guidePage = Math.Clamp(page, 0, _guideLast);
        int index = _guidePage + (_keyboardGuide ? 0 : 1);
        string[] titles = ["Limpe e teste", "Abra o gerenciador", _keyboardGuide ? "Identifique o teclado" : "Identifique o microfone",
            "Remova apenas o dispositivo", "Reinicie e teste"];
        FrameworkElement[] pictures = [KeyboardCleanPicture, MicMenuPicture, MicDevicePicture, MicRemovePicture, MicRestartPicture];
        MenuCategory.Text = DeviceCategory.Text = _keyboardGuide ? "⌄   Teclados" : "⌄   Entradas e saídas de áudio";
        DeviceOther.Text = _keyboardGuide ? "Teclado padrão PS/2" : "Fones de ouvido";
        DeviceExample.Text = _keyboardGuide ? "Teclado HID (exemplo)" : "Microfone (exemplo)";
        RestartIcon.Data = (System.Windows.Media.Geometry)FindResource(_keyboardGuide ? "Ico.Keyboard" : "Ico.Headphones");
        RestartAction.Text = _keyboardGuide ? "Entrar no Windows" : "Reconectar";
        RestartTest.Text = _keyboardGuide ? "Testar teclas" : "Testar a voz";
        MicPageTitle.Text = titles[index];
        MicPageNumber.Text = $"{_guidePage + 1} de {steps.Count}";
        MicInstruction.Text = steps[_guidePage];
        for (int i = 0; i < pictures.Length; i++)
            pictures[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        HowToCommand.Visibility = Visibility.Collapsed;
        HowToOpen.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        HowToDetail.Visibility = _guidePage == 0 ? Visibility.Visible : Visibility.Collapsed;
        MicBack.Visibility = _guidePage == 0 ? Visibility.Hidden : Visibility.Visible;
        MicNext.Content = _guidePage == _guideLast ? "Concluir" : "Próximo";
        if (_guidePage > 0) Entrance.Play(pictures[index]);
    }

    private void MicGuideBack_Click(object sender, RoutedEventArgs e) => ShowMicPage(_guidePage - 1);
    private void MicGuideNext_Click(object sender, RoutedEventArgs e)
    {
        if (_guidePage < _guideLast) ShowMicPage(_guidePage + 1);
        else
        {
            HowToSheet.Visibility = Visibility.Collapsed;
            (_keyboardGuide ? KbHelp : MicHelp).Focus();
        }
    }

    private void KbHelp_Click(object sender, RoutedEventArgs e)
    {
        ReleaseTestKeys();
        ShowHowTo(DiagnosticShortcuts.KeyboardGuide);
    }

    private void MicHelp_Click(object sender, RoutedEventArgs e)
    {
        _toneCts?.Cancel();
        StopMic();
        MicStatus.Text = "Microfone fechado. Você pode repetir o teste ao voltar.";
        ShowHowTo(DiagnosticShortcuts.MicrophoneGuide);
    }

    private void MicListen_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) return;
        _toneCts?.Cancel();
        if (_mic is { Monitor: true }) { StopMic(); MicStatus.Text = Loc.T("Microfone fechado."); return; }
        if (!OpenMic()) return;
        _mic!.Monitor = true;
        BtnMicListen.Content = Loc.T("PARAR");
        MicStatus.Text = Loc.T("Fale: você está se ouvindo no fone. Na caixa de som a voz volta no microfone e apita.");
    }

    private async void MicRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) return;
        _toneCts?.Cancel();
        bool wasOpen = _mic != null;
        if (!OpenMic()) return;
        var session = _toneCts = new CancellationTokenSource();
        _mic!.Monitor = false;
        BtnMicListen.Content = Loc.T("OUVIR MINHA VOZ");
        _recording = true;
        BtnMicRecord.IsEnabled = false;
        try
        {
            _mic.StartRecording(5);
            for (int s = 5; s > 0; s--)
            {
                MicStatus.Text = string.Format(Loc.T("Gravando… fale normalmente, como no jogo ({0} s)"), s);
                await Task.Delay(1000, session.Token);
                if (_mic == null) return; // saiu da página
            }
            var rec = _mic.TakeRecording();
            if (!wasOpen) StopMic();
            var r = AudioTest.Analyze(rec);
            MicStatus.Text = Loc.T("Tocando a gravação: é assim que os outros te ouvem…");
            _recording = true;
            BtnMicRecord.IsEnabled = false;
            if (!r.AllSilent) await PlayOneAsync(rec.ToArray(), 1, session.Token);
            if (session.IsCancellationRequested) return;
            MicStatus.Text = Loc.T(r.Verdict) + "  " +
                string.Format(Loc.T("(voz {0} dB · ruído de fundo {1} dB · pico {2} dB)"), Math.Round(r.VoiceDb), Math.Round(r.NoiseDb), Math.Round(r.PeakDb));
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested) { }
        catch (Exception ex) { MicStatus.Text = Loc.T(ex.Message); }
        finally
        {
            if (_toneCts == session)
            {
                _toneCts = null;
                _recording = false;
                BtnMicRecord.IsEnabled = true;
            }
            session.Dispose();
        }
    }

    // ================= Teste de Teclado =================

    private sealed record KbLogRow(string Name, string Time);

    private readonly Dictionary<Key, List<Border>> _kbKeys = new();
    private readonly HashSet<Key> _kbTested = new();
    private readonly Dictionary<Key, long> _kbDown = new();
    private readonly System.Collections.ObjectModel.ObservableCollection<KbLogRow> _kbLog = new();
    private readonly Stopwatch _kbClock = Stopwatch.StartNew();
    private bool _kbActive;
    private int _kbMax;

    private void BuildKeyboard()
    {
        const double U = 40, Gap = 4;
        KbCanvas.Children.Clear();
        _kbKeys.Clear();
        foreach (var k in KeyboardLayout.Abnt2)
        {
            var text = new TextBlock
            {
                Text = k.Label, FontSize = k.Label.Length > 4 ? 10 : 12.5, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            };
            var b = new Border
            {
                Width = k.W * U - Gap, Height = k.H * U - Gap, CornerRadius = new CornerRadius(5),
                Background = (Brush)FindResource("Track"), Child = text,
            };
            Canvas.SetLeft(b, k.X * U);
            Canvas.SetTop(b, k.Y * U);
            KbCanvas.Children.Add(b);
            foreach (var key in k.Keys)
            {
                if (!_kbKeys.TryGetValue(key, out var list)) _kbKeys[key] = list = new List<Border>();
                list.Add(b);
            }
        }
        KbLog.ItemsSource = _kbLog;
        UpdateKbCount();
    }

    private void UpdateKbCount()
    {
        int total = KeyboardLayout.Abnt2.Count;
        int done = KeyboardLayout.Abnt2.Count(k => k.Keys.Any(_kbTested.Contains));
        KbCount.Text = string.Format(Loc.T("{0} de {1}"), done, total);
        KbRollover.Text = _kbMax.ToString();
    }

    private void SetKbActive(bool on)
    {
        _kbActive = on;
        if (on) ResetKeyboard();
        if (on) { Keyboard.ClearFocus(); Focus(); }
        ReleaseTestKeys();
    }

    private void ReleaseTestKeys()
    {
        foreach (var k in _kbDown.Keys.ToList()) Paint(k, _kbTested.Contains(k) ? "Violet" : "Track");
        _kbDown.Clear();
    }

    private void ResetKeyboard()
    {
        _kbTested.Clear();
        _kbDown.Clear();
        _kbLog.Clear();
        _kbMax = 0;
        var track = (Brush)FindResource("Track");
        foreach (var list in _kbKeys.Values) foreach (var b in list) b.Background = track;
        UpdateKbCount();
    }

    private void Paint(Key key, string brush)
    {
        if (!_kbKeys.TryGetValue(key, out var list)) return;
        var br = (Brush)FindResource(brush);
        foreach (var b in list) b.Background = br;
    }

    private static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        _ => e.Key,
    };

    private bool KbListening => _kbActive && HowToSheet.Visibility != Visibility.Visible && PageDevices.Visibility == Visibility.Visible && DevKbPanel.Visibility == Visibility.Visible;

    private void Kb_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!KbListening) return;
        e.Handled = true; // Tab, Espaço, Enter e Alt não mexem na janela durante o teste
        var key = RealKey(e);
        if (e.IsRepeat || _kbDown.ContainsKey(key)) return;
        _kbDown[key] = _kbClock.ElapsedTicks;
        _kbMax = Math.Max(_kbMax, _kbDown.Count);
        Paint(key, "Danger");
        UpdateKbCount();
    }

    private void Kb_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!KbListening) return;
        e.Handled = true;
        var key = RealKey(e);
        // Print Screen só avisa quando solta: conta como apertada e solta.
        if (key != Key.PrintScreen && !_kbDown.ContainsKey(key)) return;
        long start = _kbDown.TryGetValue(key, out var t) ? t : _kbClock.ElapsedTicks;
        _kbDown.Remove(key);
        double ms = (_kbClock.ElapsedTicks - start) * 1000.0 / Stopwatch.Frequency;
        _kbTested.Add(key);
        Paint(key, "Violet");
        _kbLog.Insert(0, new KbLogRow(KeyboardLayout.NameOf(key), ms < 1 ? "—" : $"{ms:0} ms"));
        while (_kbLog.Count > 6) _kbLog.RemoveAt(_kbLog.Count - 1);
        UpdateKbCount();
    }
}

/// <summary>Teclado ABNT2 completo desenhado na tela: posição e tamanho em unidades de tecla (1 = tecla de letra).</summary>
public static class KeyboardLayout
{
    public sealed record KeyCap(string Label, double X, double Y, double W, double H, Key[] Keys);

    private static Key Vk(int vk) => KeyInterop.KeyFromVirtualKey(vk);

    public static readonly IReadOnlyList<KeyCap> Abnt2 = Build();

    private static List<KeyCap> Build()
    {
        var l = new List<KeyCap>();
        void K(string label, double x, double y, Key key, double w = 1, double h = 1) => l.Add(new KeyCap(label, x, y, w, h, new[] { key }));
        void Row(double x, double y, params (string, Key)[] keys) { foreach (var (s, k) in keys) K(s, x++, y, k); }

        // Linha das funções
        K("Esc", 0, 0, Key.Escape);
        for (int i = 0; i < 12; i++) K("F" + (i + 1), 2 + i + (i / 4) * 0.5, 0, Key.F1 + i);
        K("PrtSc", 15.25, 0, Key.Snapshot); K("ScrLk", 16.25, 0, Key.Scroll); K("Pause", 17.25, 0, Key.Pause);

        // Números
        Row(0, 1.5, ("' \"", Vk(0xC0)), ("1", Key.D1), ("2", Key.D2), ("3", Key.D3), ("4", Key.D4), ("5", Key.D5), ("6", Key.D6),
            ("7", Key.D7), ("8", Key.D8), ("9", Key.D9), ("0", Key.D0), ("-", Key.OemMinus), ("=", Key.OemPlus));
        K("Backspace", 13, 1.5, Key.Back, 2);
        // Q
        K("Tab", 0, 2.5, Key.Tab, 1.5);
        Row(1.5, 2.5, ("Q", Key.Q), ("W", Key.W), ("E", Key.E), ("R", Key.R), ("T", Key.T), ("Y", Key.Y), ("U", Key.U), ("I", Key.I),
            ("O", Key.O), ("P", Key.P), ("´ `", Vk(0xDB)), ("[", Vk(0xDD)));
        K("Enter", 13.5, 2.5, Key.Return, 1.5, 2);
        // A
        K("Caps", 0, 3.5, Key.CapsLock, 1.5);
        Row(1.5, 3.5, ("A", Key.A), ("S", Key.S), ("D", Key.D), ("F", Key.F), ("G", Key.G), ("H", Key.H), ("J", Key.J), ("K", Key.K),
            ("L", Key.L), ("Ç", Vk(0xBA)), ("~ ^", Vk(0xDE)), ("]", Vk(0xDC)));
        // Z
        K("Shift", 0, 4.5, Key.LeftShift, 1.25);
        Row(1.25, 4.5, ("\\", Vk(0xE2)), ("Z", Key.Z), ("X", Key.X), ("C", Key.C), ("V", Key.V), ("B", Key.B), ("N", Key.N), ("M", Key.M),
            (",", Key.OemComma), (".", Key.OemPeriod), (";", Vk(0xBF)), ("/", Vk(0xC1)));
        K("Shift", 13.25, 4.5, Key.RightShift, 1.75);
        // Espaço
        K("Ctrl", 0, 5.5, Key.LeftCtrl, 1.25); K("Win", 1.25, 5.5, Key.LWin, 1.25); K("Alt", 2.5, 5.5, Key.LeftAlt, 1.25);
        K("", 3.75, 5.5, Key.Space, 6.25);
        K("AltGr", 10, 5.5, Key.RightAlt, 1.25); K("Win", 11.25, 5.5, Key.RWin, 1.25); K("Menu", 12.5, 5.5, Key.Apps, 1.25);
        K("Ctrl", 13.75, 5.5, Key.RightCtrl, 1.25);

        // Bloco de navegação
        K("Ins", 15.25, 1.5, Key.Insert); K("Home", 16.25, 1.5, Key.Home); K("PgUp", 17.25, 1.5, Key.PageUp);
        K("Del", 15.25, 2.5, Key.Delete); K("End", 16.25, 2.5, Key.End); K("PgDn", 17.25, 2.5, Key.PageDown);
        K("↑", 16.25, 4.5, Key.Up); K("←", 15.25, 5.5, Key.Left); K("↓", 16.25, 5.5, Key.Down); K("→", 17.25, 5.5, Key.Right);

        // Teclado numérico
        K("Num", 18.5, 1.5, Key.NumLock); K("/", 19.5, 1.5, Key.Divide); K("*", 20.5, 1.5, Key.Multiply); K("-", 21.5, 1.5, Key.Subtract);
        K("7", 18.5, 2.5, Key.NumPad7); K("8", 19.5, 2.5, Key.NumPad8); K("9", 20.5, 2.5, Key.NumPad9); K("+", 21.5, 2.5, Key.Add, 1, 2);
        K("4", 18.5, 3.5, Key.NumPad4); K("5", 19.5, 3.5, Key.NumPad5); K("6", 20.5, 3.5, Key.NumPad6);
        K("1", 18.5, 4.5, Key.NumPad1); K("2", 19.5, 4.5, Key.NumPad2); K("3", 20.5, 4.5, Key.NumPad3);
        l.Add(new KeyCap("Enter", 21.5, 4.5, 1, 2, new[] { Key.Return }));
        K("0", 18.5, 5.5, Key.NumPad0, 2);
        l.Add(new KeyCap(",", 20.5, 5.5, 1, 1, new[] { Key.Decimal, Vk(0xC2) }));
        return l;
    }

    private static readonly Dictionary<Key, string> Names = Abnt2
        .SelectMany(k => k.Keys.Select(key => (key, k.Label)))
        .GroupBy(p => p.key).ToDictionary(g => g.Key, g => g.First().Label.Length == 0 ? "Espaço" : g.First().Label);

    /// <summary>Nome para a lista: o da tecla na tela, com o lado quando existem duas.</summary>
    public static string NameOf(Key key) => key switch
    {
        Key.LeftShift => "Shift esquerdo", Key.RightShift => "Shift direito",
        Key.LeftCtrl => "Ctrl esquerdo", Key.RightCtrl => "Ctrl direito",
        Key.LWin => "Win esquerdo", Key.RWin => "Win direito",
        Key.Space => "Espaço",
        _ when key >= Key.NumPad0 && key <= Key.NumPad9 => "Num " + (key - Key.NumPad0),
        _ => Names.TryGetValue(key, out var n) ? n : key.ToString(),
    };
}
