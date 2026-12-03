using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ResetExplode;

/// <summary>
/// Escolha do jogo do Modo de Jogo, no vidro do app: uma lista com ícone e nome (o jogo aberto agora em primeiro).
/// Só lê ícones de arquivos; não abre nem altera nada. Fechar de qualquer outro jeito = nenhuma escolha.
/// </summary>
public static class GamePickerWindow
{
    private const double CardWidth = 440;

    public static GamePickerItem? Pick(Window? owner, IReadOnlyList<GamePickerItem> games, string? currentKey)
    {
        var app = Application.Current;
        T Res<T>(string key) => (T)app.FindResource(key);
        GamePickerItem? chosen = null;

        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Title = "Escolha o jogo", UseLayoutRounding = true,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI, Yu Gothic UI, Malgun Gothic"), FontSize = 13,
        };
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        if (owner is { IsLoaded: true }) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = "Escolha o jogo", FontFamily = Res<FontFamily>("Display"), FontSize = 20, FontWeight = FontWeights.SemiBold,
            Foreground = Res<Brush>("Fg"),
        });
        body.Children.Add(new TextBlock
        {
            Text = games.Count == 0
                ? "Nenhum jogo encontrado. Abra o jogo e tente de novo."
                : "Ele, o launcher e o anti-cheat dele ficam abertos.",
            Foreground = Res<Brush>("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 16),
        });

        if (games.Count > 0)
        {
            var list = new StackPanel();
            foreach (var game in games)
            {
                var row = new Button
                {
                    Style = Res<Style>("OutlineButton"), Padding = new Thickness(0), Margin = new Thickness(0, 0, 0, 8),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    BorderBrush = string.Equals(game.Key, currentKey, StringComparison.OrdinalIgnoreCase) ? Res<Brush>("VioletEdge") : new SolidColorBrush(Color.FromRgb(0xDD, 0xE4, 0xEE)),
                };
                System.Windows.Automation.AutomationProperties.SetName(row, "Jogo " + game.Name);
                var grid = new Grid { Margin = new Thickness(12, 9, 14, 9), Width = CardWidth - 52 - 26 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(Icon(game, Res<FontFamily>("Icons"), Res<Brush>("VioletSoft")));
                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
                Grid.SetColumn(names, 1);
                names.Children.Add(new TextBlock
                {
                    Text = game.Name, Foreground = Res<Brush>("Fg"), FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                if (game.Store.Length > 0)
                    names.Children.Add(new TextBlock { Text = game.Store, Foreground = Res<Brush>("Faint"), FontSize = 11.5, FontWeight = FontWeights.Normal });
                grid.Children.Add(names);
                if (game.IsRunning)
                {
                    var pill = new Border { Style = Res<Style>("Pill"), VerticalAlignment = VerticalAlignment.Center };
                    pill.Child = new TextBlock { Text = "ABERTO", Style = Res<Style>("PillText") };
                    Grid.SetColumn(pill, 2);
                    grid.Children.Add(pill);
                }
                row.Content = grid;
                row.Click += (_, _) => { chosen = game; window.Close(); };
                list.Children.Add(row);
            }
            body.Children.Add(new ScrollViewer
            {
                Content = list, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 10),
            });
        }

        var cancel = new Button
        {
            Content = games.Count == 0 ? "OK" : "CANCELAR", IsCancel = true, Style = Res<Style>("OutlineButton"),
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(cancel, games.Count == 0 ? "OK" : "Cancelar");
        cancel.Click += (_, _) => window.Close();
        body.Children.Add(cancel);

        var root = new Grid { Margin = new Thickness(28) };
        root.Children.Add(new Border
        {
            Margin = new Thickness(-22), CornerRadius = new CornerRadius(48), Opacity = 0.4, IsHitTestVisible = false,
            Background = Res<Brush>("VioletGlow"),
        });
        root.Children.Add(new Border { CornerRadius = new CornerRadius(22), Width = CardWidth, Background = new SolidColorBrush(Colors.White) });
        root.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(22), Width = CardWidth, BorderThickness = new Thickness(1), Padding = new Thickness(26, 24, 26, 22),
            Background = Res<Brush>("GlassRaised"), BorderBrush = Res<Brush>("GlassRaisedEdge"), Child = body,
        });
        window.Content = root;
        window.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) window.DragMove(); };
        window.Loaded += (_, _) => Entrance.Play(root, 10, 200);
        window.ShowDialog();
        return chosen;
    }

    /// <summary>Ícone do executável (32 px); sem executável legível, o controle de jogo do tema.</summary>
    private static FrameworkElement Icon(GamePickerItem game, FontFamily icons, Brush tint)
    {
        var source = game.ExePath is { } exe && File.Exists(exe) ? ReadIcon(exe) : null;
        if (source is not null) return new Image { Source = source, Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center };
        return new TextBlock
        {
            Text = "", FontFamily = icons, FontSize = 22, Foreground = tint, Width = 32,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    private static ImageSource? ReadIcon(string path)
    {
        const uint Icon = 0x100, LargeIcon = 0x0;
        var info = new ShFileInfo();
        try
        {
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), Icon | LargeIcon) == IntPtr.Zero || info.hIcon == IntPtr.Zero)
                return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; }
        finally
        {
            if (info.hIcon != IntPtr.Zero) DestroyIcon(info.hIcon);
        }
    }
}
