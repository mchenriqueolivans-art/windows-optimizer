using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Markup;

namespace ResetExplode;

/// <summary>Tradutor na tela: pega cada texto quando ele entra numa janela do app e troca pela tradução (Loc.cs tem o dicionário).</summary>
public static partial class Loc
{
    // ---------------- Na tela ----------------

    /// <summary>Marca um texto que não deve ser traduzido (ex.: os nomes dos idiomas no seletor).</summary>
    public static readonly DependencyProperty SkipProperty = DependencyProperty.RegisterAttached(
        "Skip", typeof(bool), typeof(Loc), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetSkip(DependencyObject d) => (bool)d.GetValue(SkipProperty);
    public static void SetSkip(DependencyObject d, bool value) => d.SetValue(SkipProperty, value);

    private sealed class Slot
    {
        public string Source = "";
        public string Output = "";
    }

    private static readonly ConditionalWeakTable<DependencyObject, Slot> Slots = new();
    private static readonly DependencyPropertyDescriptor TextBlockText = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
    private static readonly DependencyPropertyDescriptor AccessTextText = DependencyPropertyDescriptor.FromProperty(AccessText.TextProperty, typeof(AccessText));
    private static bool _hooked;
    private static bool _writing;

    /// <summary>
    /// Marca de "dentro de uma janela do app", herdada por todo elemento. O WPF avisa cada texto quando ele entra
    /// (ou sai) de uma janela marcada; é por aqui que o tradutor pega cada texto. (O evento Loaded não serve: o WPF
    /// só o entrega a quem tem tratador próprio.)
    /// </summary>
    private static readonly DependencyProperty ScopeProperty = DependencyProperty.RegisterAttached(
        "Scope", typeof(bool), typeof(Loc), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, OnScopeChanged));

    /// <summary>Liga o tradutor em todas as janelas do app. Chamar uma vez, antes da primeira janela.</summary>
    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        // Janelas: marcadas na primeira medida. Dicas (ToolTip) e menus moram fora da janela: marcados ao abrir.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => Mark(s)), true);
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) => Mark(s)), true);
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Mark(s)), true);
        // Idioma do texto (escolhe as letras certas de japonês/coreano/hindi) para todas as janelas criadas daqui em diante.
        try
        {
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(Window),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Info(Current).Culture)));
        }
        catch (ArgumentException) { /* já definido */ }
    }

    private static void Mark(object sender)
    {
        if (sender is DependencyObject d && !(bool)d.GetValue(ScopeProperty)) d.SetValue(ScopeProperty, true);
        if (sender is Window w) w.Language = XmlLanguage.GetLanguage(Info(Current).Culture);
    }

    private static void OnScopeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        bool inside = (bool)e.NewValue;
        switch (d)
        {
            case TextBlock tb:
                if (!inside) { TextBlockText.RemoveValueChanged(tb, OnTextChanged); return; }
                if (GetSkip(tb) || IsInsideEditor(tb)) return;
                if (IsSimple(tb))
                {
                    TextBlockText.RemoveValueChanged(tb, OnTextChanged); // nunca dois avisos no mesmo texto
                    TextBlockText.AddValueChanged(tb, OnTextChanged);
                    Apply(tb, TextBlock.TextProperty, tb.Text);
                }
                else
                {
                    foreach (var run in Runs(tb.Inlines)) Apply(run, Run.TextProperty, run.Text);
                }
                break;
            case AccessText at:
                if (!inside) { AccessTextText.RemoveValueChanged(at, OnTextChanged); return; }
                if (GetSkip(at)) return;
                AccessTextText.RemoveValueChanged(at, OnTextChanged);
                AccessTextText.AddValueChanged(at, OnTextChanged);
                Apply(at, AccessText.TextProperty, at.Text);
                break;
        }
    }
    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (_writing) return;
        switch (sender)
        {
            case TextBlock tb: Apply(tb, TextBlock.TextProperty, tb.Text); break;
            case AccessText at: Apply(at, AccessText.TextProperty, at.Text); break;
        }
    }

// Coreano quebra linha nos espaços, não no meio da palavra (o WPF quebraria entre quaisquer sílabas: "경 / 우").
    // Um WORD JOINER (invisível) entre as letras de cada palavra deixa a quebra só nos espaços.
    private static readonly Regex KoreanWordInside =
        new(@"(?<=[\uAC00-\uD7A3])(?=[\p{L}\p{N}\)\]\.,:;!?%])|(?<=[\p{L}\p{N}\(\[])(?=[\uAC00-\uD7A3])", RegexOptions.Compiled);

    private static string ForScreen(string text) =>
        Current == "ko" && text.Length > 1 ? KoreanWordInside.Replace(text, "\u2060") : text;

    /// <summary>Guarda o original em português e escreve a tradução (sem desfazer bindings: SetCurrentValue).</summary>
    private static void Apply(DependencyObject target, DependencyProperty property, string? value)
    {
        value ??= "";
        var slot = Slots.GetValue(target, _ => new Slot());
        if (value == slot.Output && slot.Output.Length > 0) return; // é a nossa própria escrita
        slot.Source = value;
        var output = ForScreen(T(value));
        if (MissLog is not null && output == value && Current != "pt") RecordMiss(value);
        Write(target, property, slot, output);
    }

    // Conferência das traduções: com HERMES_LOC_MISSES=<arquivo>, anota cada texto em português que ficou sem tradução na tela.
    // Só no build de desenvolvimento (DEBUG): o app publicado roda como administrador e nunca grava num caminho vindo
    // de variável de ambiente (qualquer programa da conta grava HKCU\Environment).
#if DEBUG
    private static readonly string? MissLog = Environment.GetEnvironmentVariable("HERMES_LOC_MISSES");
#else
    private static readonly string? MissLog = null;
#endif
    private static readonly HashSet<string> Misses = new(StringComparer.Ordinal);

    private static void RecordMiss(string text)
    {
        if (!text.Any(char.IsLetter) || !Misses.Add(text)) return; // tudo o que ficou igual (a conferência separa marcas e nomes)
        try { File.AppendAllText(MissLog!, Current + "\t" + text.Replace("\n", "\\n") + Environment.NewLine, Encoding.UTF8); }
        catch (IOException) { /* só conferência */ }
    }

    private static void Write(DependencyObject target, DependencyProperty property, Slot slot, string output)
    {
        slot.Output = output;
        if ((string?)target.GetValue(property) == output) return;
        _writing = true;
        try { target.SetCurrentValue(property, output); }
        finally { _writing = false; }
    }

    /// <summary>Idioma trocado com o app aberto: tudo o que já foi mostrado volta ao original e é traduzido de novo.</summary>
    static partial void OnLanguageSwitched()
    {
        foreach (var (target, slot) in Slots)
        {
            var property = target switch
            {
                TextBlock => TextBlock.TextProperty,
                AccessText => AccessText.TextProperty,
                Run => Run.TextProperty,
                _ => null,
            };
            if (property is null || target.Dispatcher is { } d && !d.CheckAccess()) continue;
            Write(target, property, slot, ForScreen(T(slot.Source)));
        }
        if (Application.Current is { } app)
            foreach (Window w in app.Windows) w.Language = XmlLanguage.GetLanguage(Info(Current).Culture);
    }

    /// <summary>Texto de um só pedaço (o caso comum): traduz pelo Text. Com negrito/partes, traduz parte por parte.</summary>
    private static bool IsSimple(TextBlock tb) =>
        tb.Inlines.Count == 0 || tb.Inlines.Count == 1 && tb.Inlines.FirstInline is Run;

    private static IEnumerable<Run> Runs(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is Run r) yield return r;
            else if (inline is Span s) foreach (var inner in Runs(s.Inlines)) yield return inner;
        }
    }

    /// <summary>Texto dentro de caixas de digitação (o que a pessoa escreveu) nunca é traduzido.</summary>
    private static bool IsInsideEditor(DependencyObject d)
    {
        for (var p = System.Windows.Media.VisualTreeHelper.GetParent(d); p is not null; p = System.Windows.Media.VisualTreeHelper.GetParent(p))
            if (p is TextBoxBase or PasswordBox) return true;
        return false;
    }
}
