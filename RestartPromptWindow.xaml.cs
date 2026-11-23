using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

namespace ResetExplode;

/// <summary>
/// "Reinício necessário": restart now, postpone ten minutes, or later.
/// Closing it any other way (X, Esc, Alt+F4) postpones ten minutes, like "Adiar 10 minutos"; it never restarts on its own.
/// </summary>
public partial class RestartPromptWindow : Window
{
    private const int MaxListedApps = 8;

    public RestartChoice Choice { get; private set; } = RestartPrompt.ClosedWithoutChoice;

    public RestartPromptWindow(string message)
    {
        InitializeComponent();
        PromptText.Text = message;
        var apps = OpenWindowNames();
        if (apps.Count == 0)
        {
            PromptAppsBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            var listed = string.Join(", ", apps.Take(MaxListedApps));
            PromptApps.Text = apps.Count > MaxListedApps ? $"{listed} e mais {apps.Count - MaxListedApps}" : listed;
        }
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) => Entrance.Play(Body, 10, 200);
    }

    /// <summary>Names of the other programs that currently have a visible main window.</summary>
    private static List<string> OpenWindowNames()
    {
        var own = Environment.ProcessId;
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == own || process.MainWindowHandle == IntPtr.Zero) continue;
                    if (string.IsNullOrWhiteSpace(process.MainWindowTitle)) continue;
                    if (process.ProcessName is "explorer" or "TextInputHost" or "ApplicationFrameHost" or "SystemSettings") continue;
                    names.Add(process.ProcessName);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // Processo encerrou ou não permite leitura: fica fora da lista.
                }
            }
        }
        return names.ToList();
    }

    private void RestartNow_Click(object sender, RoutedEventArgs e) { Choice = RestartChoice.RestartNow; Close(); }
    private void Postpone_Click(object sender, RoutedEventArgs e) { Choice = RestartChoice.Postpone; Close(); }
    private void Later_Click(object sender, RoutedEventArgs e) { Choice = RestartChoice.Later; Close(); }
}

/// <summary>
/// Confirmation and notice in the app's glass language (replaces the white system MessageBox in the app's own screens).
/// Short title, one short line, at most two buttons. Closing it any other way counts as "no".
/// </summary>
public static class GlassDialog
{
    /// <summary>Asks a yes/no question. Returns true only when the primary button was clicked.</summary>
    public static bool Ask(Window? owner, string title, string text, string yes = "CONTINUAR", string no = "CANCELAR") =>
        Show(owner, title, text, yes, no, danger: false);

    /// <summary>Same as <see cref="Ask"/>, with the primary button in red (irreversible actions such as uninstalling).</summary>
    public static bool AskDanger(Window? owner, string title, string text, string yes, string no = "CANCELAR") =>
        Show(owner, title, text, yes, no, danger: true);

    /// <summary>Shows a notice with a single OK button.</summary>
    public static void Tell(Window? owner, string title, string text) => Show(owner, title, text, "OK", null, danger: false);

    private static bool Show(Window? owner, string title, string text, string yes, string? no, bool danger)
    {
        var app = Application.Current;
        T Res<T>(string key) => (T)app.FindResource(key);
        bool result = false;

        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Title = title, UseLayoutRounding = true,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13,
        };
        System.Windows.Media.TextOptions.SetTextFormattingMode(window, System.Windows.Media.TextFormattingMode.Display);
        if (owner is { IsLoaded: true }) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var body = new System.Windows.Controls.StackPanel();
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = title, FontFamily = Res<System.Windows.Media.FontFamily>("Display"), FontSize = 20, FontWeight = FontWeights.SemiBold,
            Foreground = Res<System.Windows.Media.Brush>("Fg"), TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = text, Foreground = Res<System.Windows.Media.Brush>("Muted"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 22), MaxHeight = 220, TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var buttons = new System.Windows.Controls.StackPanel
        { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var primary = new System.Windows.Controls.Button
        {
            Content = yes, IsDefault = no == null, Style = Res<Style>(danger ? "DangerButton" : "PrimaryButton"), MinWidth = 120,
        };
        System.Windows.Automation.AutomationProperties.SetName(primary, yes);
        primary.Click += (_, _) => { result = true; window.Close(); };
        if (no != null)
        {
            var secondary = new System.Windows.Controls.Button
            { Content = no, IsCancel = true, IsDefault = true, Style = Res<Style>("OutlineButton"), Margin = new Thickness(0, 0, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(secondary, no);
            secondary.Click += (_, _) => window.Close();
            buttons.Children.Add(secondary);
        }
        else primary.IsCancel = true;
        buttons.Children.Add(primary);
        body.Children.Add(buttons);

        var root = new System.Windows.Controls.Grid { Margin = new Thickness(28) };
        root.Children.Add(new System.Windows.Controls.Border
        {
            Margin = new Thickness(-22), CornerRadius = new CornerRadius(48), Opacity = 0.4, IsHitTestVisible = false,
            Background = Res<System.Windows.Media.Brush>("VioletGlow"),
        });
        root.Children.Add(new System.Windows.Controls.Border
        {
            CornerRadius = new CornerRadius(22), Width = 420,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xF7, 0x09, 0x06, 0x12)),
        });
        root.Children.Add(new System.Windows.Controls.Border
        {
            CornerRadius = new CornerRadius(22), Width = 420, BorderThickness = new Thickness(1), Padding = new Thickness(26, 24, 26, 22),
            Background = Res<System.Windows.Media.Brush>("GlassRaised"), BorderBrush = Res<System.Windows.Media.Brush>("GlassRaisedEdge"),
            Child = body,
        });
        window.Content = root;
        window.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) window.DragMove(); };
        window.Loaded += (_, _) => Entrance.Play(root, 10, 200);
        window.ShowDialog();
        return result;
    }
}
