using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

namespace ResetExplode;

/// <summary>
/// "Reinício necessário": restart now, postpone ten minutes, or later.
/// Closing it any other way counts as <see cref="RestartChoice.Later"/>; it never restarts on its own.
/// </summary>
public partial class RestartPromptWindow : Window
{
    private const int MaxListedApps = 8;

    public RestartChoice Choice { get; private set; } = RestartChoice.Later;

    public RestartPromptWindow(string message)
    {
        InitializeComponent();
        PromptText.Text = message;
        var apps = OpenWindowNames();
        if (apps.Count == 0)
        {
            PromptAppsLabel.Visibility = Visibility.Collapsed;
            PromptApps.Visibility = Visibility.Collapsed;
        }
        else
        {
            var listed = string.Join(", ", apps.Take(MaxListedApps));
            PromptApps.Text = apps.Count > MaxListedApps ? $"{listed} e mais {apps.Count - MaxListedApps}" : listed;
        }
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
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
