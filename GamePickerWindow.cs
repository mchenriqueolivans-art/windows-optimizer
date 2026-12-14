using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>Uma linha da prévia ou do resultado: ícone (chave Ico.*), texto, detalhe menor e se é um aviso.</summary>
public sealed record GameLaunchRow(string Icon, string Text, string? Detail = null, bool Warn = false);

/// <summary>O que vai acontecer com o jogo escolhido (lido agora, só leitura) e a nota de rodapé.</summary>
public sealed record GameLaunchPreview(IReadOnlyList<GameLaunchRow> Rows, string Note);

/// <summary>
/// Janela do Modo de Jogo no meio da tela (pedido do dono, 3 Dez 2026: sem aba própria). À esquerda a biblioteca em
/// grade (busca, o jogo aberto agora em primeiro, "Adicionar outro jogo"); à direita o jogo escolhido, o que vai
/// acontecer (lido agora) e INICIAR. Só lê; quem executa é a janela principal depois do INICIAR.
/// Fechar de qualquer outro jeito = nada acontece. As cores vêm do tema (HIDRA).
/// </summary>
public static class GamePickerWindow
{
    private const double TileWidth = 150;
    private const double SideWidth = 330;

    /// <param name="addExe">Guarda um jogo escolhido pelo .exe e devolve o item dele (nulo = não deu para guardar).</param>
    /// <param name="preview">Lê o que vai acontecer com o jogo (sem alterar nada).</param>
    /// <returns>O jogo para iniciar, ou nulo se a pessoa cancelou.</returns>
    public static GamePickerItem? Launch(Window? owner, IReadOnlyList<GamePickerItem> games, string? currentKey,
        Func<string, GamePickerItem?>? addExe, Func<GamePickerItem, Task<GameLaunchPreview>> preview)
    {
        var app = Application.Current;
        T Res<T>(string key) => (T)app.FindResource(key);
        Brush Edge() => ThemeManager.Brush("#DDE4EE", ColorRole.Border);
        GamePickerItem? selected = null;
        GamePickerItem? chosen = null;
        int previewVersion = 0;

        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Title = "Modo de Jogo", UseLayoutRounding = true,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI, Yu Gothic UI, Malgun Gothic"), FontSize = 13,
        };
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        if (owner is { IsLoaded: true }) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // ---------------- Esquerda: biblioteca ----------------
        var left = new StackPanel { Width = 3 * (TileWidth + 10) + 14 };
        left.Children.Add(new TextBlock { Text = "MODO DE JOGO", Style = Res<Style>("Label") });
        left.Children.Add(new TextBlock
        {
            Text = "Escolha o jogo", FontFamily = Res<FontFamily>("Display"), FontSize = 22, FontWeight = FontWeights.SemiBold,
            Foreground = Res<Brush>("Fg"), Margin = new Thickness(0, 4, 0, 0),
        });
        left.Children.Add(new TextBlock
        {
            Text = "Ele, o launcher e o anti-cheat dele ficam abertos.",
            Foreground = Res<Brush>("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14),
        });

        var search = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Res<Brush>("Fg"), CaretBrush = Res<Brush>("Fg"),
            FontSize = 13.5, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), Margin = new Thickness(34, 0, 12, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(search, "Buscar jogo");
        var hint = new TextBlock
        {
            Text = "Buscar jogo", Foreground = Res<Brush>("Faint"), FontSize = 13.5, IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(36, 0, 12, 0),
        };
        var searchGrid = new Grid { Height = 40 };
        searchGrid.Children.Add(new LineIcon
        {
            Data = Res<Geometry>("Ico.Search"), Foreground = Res<Brush>("Muted"), Width = 16, Height = 16,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0),
        });
        searchGrid.Children.Add(hint);
        searchGrid.Children.Add(search);
        left.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = Edge(),
            Background = ThemeManager.Brush("#FFFFFF", ColorRole.Background), Child = searchGrid, Margin = new Thickness(0, 0, 10, 14),
        });

        var grid = new WrapPanel();
        var tiles = new List<(Button Tile, GamePickerItem Game)>();
        var empty = new TextBlock
        {
            Text = "Nenhum jogo com esse nome.", Foreground = Res<Brush>("Muted"), Visibility = Visibility.Collapsed, Margin = new Thickness(2, 0, 0, 12),
        };
        left.Children.Add(empty);
        left.Children.Add(new ScrollViewer
        {
            Content = grid, Height = 372, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });

        // ---------------- Direita: jogo escolhido, o que vai acontecer, INICIAR ----------------
        var heroIcon = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var heroRing = new Grid { Width = 104, Height = 104, HorizontalAlignment = HorizontalAlignment.Center };
        heroRing.Children.Add(new System.Windows.Shapes.Ellipse { Margin = new Thickness(-16), Fill = Res<Brush>("VioletGlow"), Opacity = 0.5, IsHitTestVisible = false });
        heroRing.Children.Add(new System.Windows.Shapes.Ellipse { Fill = Res<Brush>("GlassRaised"), Stroke = Res<Brush>("Violet"), StrokeThickness = 1.5 });
        heroRing.Children.Add(heroIcon);
        var heroName = new TextBlock
        {
            FontFamily = Res<FontFamily>("Display"), FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Res<Brush>("Fg"),
            HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = SideWidth - 40, Margin = new Thickness(0, 12, 0, 0),
        };
        var heroStore = new TextBlock { Foreground = Res<Brush>("Faint"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
        var rows = new StackPanel();
        var note = new TextBlock { Foreground = Res<Brush>("Faint"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };

        var start = new Button { Style = Res<Style>("PrimaryButton"), Padding = new Thickness(20, 12, 20, 12), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = false };
        System.Windows.Automation.AutomationProperties.SetName(start, "Iniciar Modo de Jogo");
        var startBody = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        startBody.Children.Add(new LineIcon
        {
            Data = Res<Geometry>("Ico.Play"), Foreground = ThemeManager.Brush("#FFFFFF", ColorRole.Foreground), Width = 16, Height = 16,
            Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        startBody.Children.Add(new TextBlock { Text = "INICIAR MODO DE JOGO", VerticalAlignment = VerticalAlignment.Center });
        start.Content = startBody;
        start.Click += (_, _) => { if (selected is null) return; chosen = selected; window.Close(); };

        var cancel = new Button
        {
            Content = "CANCELAR", IsCancel = true, Style = Res<Style>("OutlineButton"), HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(20, 9, 20, 9),
        };
        System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancelar");
        cancel.Click += (_, _) => window.Close();

        var sideBody = new StackPanel();
        sideBody.Children.Add(heroRing);
        sideBody.Children.Add(heroName);
        sideBody.Children.Add(heroStore);
        sideBody.Children.Add(new TextBlock { Text = "O QUE VAI ACONTECER", Style = Res<Style>("Label"), Margin = new Thickness(0, 18, 0, 10) });
        sideBody.Children.Add(rows);
        sideBody.Children.Add(note);
        var sideGrid = new Grid();
        sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sideGrid.Children.Add(new ScrollViewer { Content = sideBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var buttons = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(start);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 1);
        sideGrid.Children.Add(buttons);
        var side = new Border
        {
            Width = SideWidth, Padding = new Thickness(22, 26, 22, 20), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1),
            Background = ThemeManager.Brush("#F8FBFF", ColorRole.Background), BorderBrush = Edge(), Margin = new Thickness(14, 0, 0, 0),
            Child = sideGrid,
        };

        async void Select(GamePickerItem game)
        {
            selected = game;
            foreach (var (tile, item) in tiles)
            {
                bool on = ReferenceEquals(item, game);
                tile.BorderBrush = on ? Res<Brush>("Violet") : Edge();
                tile.BorderThickness = new Thickness(on ? 2 : 1);
            }
            heroIcon.Child = Icon(game, 52, Res<Geometry>("Ico.Gamepad"), Res<Brush>("Violet"));
            heroName.Text = game.Name;
            heroStore.Text = game.Store;
            heroStore.Visibility = game.Store.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            start.IsEnabled = false;
            ShowRows(new[] { new GameLaunchRow("Ico.Refresh", "Lendo os programas abertos…") }, "");
            int version = ++previewVersion;
            GameLaunchPreview result;
            try { result = await preview(game); }
            catch (Exception ex) { result = new(new[] { new GameLaunchRow("Ico.Alert", "Não foi possível ler agora: " + ex.Message, Warn: true) }, ""); }
            if (version != previewVersion || !window.IsVisible) return;
            ShowRows(result.Rows, result.Note);
            start.IsEnabled = !result.Rows.Any(r => r.Warn && r.Icon == "Ico.Alert"); // leitura falhou ou sem navegador padrão: não inicia às cegas
        }

        void ShowNothing()
        {
            heroIcon.Child = new LineIcon { Data = Res<Geometry>("Ico.Gamepad"), Foreground = Res<Brush>("Violet"), Width = 44, Height = 44, StrokeThickness = 1.5 };
            heroName.Text = "Escolha seu jogo";
            heroStore.Text = "";
            heroStore.Visibility = Visibility.Collapsed;
            ShowRows(new[] { new GameLaunchRow("Ico.Gamepad", "Escolha um jogo para ver o que vai acontecer.") }, "");
        }

        void ShowRows(IReadOnlyList<GameLaunchRow> list, string text)
        {
            rows.Children.Clear();
            foreach (var row in list) rows.Children.Add(Row(row, Res<Brush>("Fg"), Res<Brush>("Faint"), Res<Brush>("Violet")));
            note.Text = text;
            note.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        Button AddTile(GamePickerItem game, int index = -1)
        {
            var tile = Tile(game);
            tile.Click += (_, _) => Select(game);
            tile.MouseDoubleClick += (_, _) => { if (start.IsEnabled && ReferenceEquals(selected, game)) { chosen = game; window.Close(); } };
            tiles.Add((tile, game));
            if (index < 0) grid.Children.Add(tile); else grid.Children.Insert(index, tile);
            return tile;
        }

        foreach (var game in games) AddTile(game);

        var add = new Button
        {
            Style = Res<Style>("OutlineButton"), Width = TileWidth, Height = 140, Padding = new Thickness(10), Margin = new Thickness(0, 0, 10, 10),
            BorderBrush = Res<Brush>("VioletSoft"),
        };
        System.Windows.Automation.AutomationProperties.SetName(add, "Adicionar outro jogo");
        var addBody = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        addBody.Children.Add(new TextBlock
        {
            Text = "+", FontSize = 34, FontWeight = FontWeights.Light, Foreground = Res<Brush>("Violet"),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -6, 0, 2),
        });
        addBody.Children.Add(new TextBlock
        {
            Text = "Adicionar outro jogo", Foreground = Res<Brush>("Fg"), FontSize = 13, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Width = TileWidth - 24,
        });
        addBody.Children.Add(new TextBlock
        {
            Text = "Escolha o .exe do jogo", Foreground = Res<Brush>("Faint"), FontSize = 11.5, FontWeight = FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Width = TileWidth - 24, Margin = new Thickness(0, 3, 0, 0),
        });
        add.Content = addBody;
        add.Visibility = addExe is null ? Visibility.Collapsed : Visibility.Visible;
        add.Click += (_, _) =>
        {
            if (addExe is null) return;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = Loc.T("Escolha o .exe do jogo"), Filter = Loc.T("Jogo") + " (*.exe)|*.exe", CheckFileExists = true, Multiselect = false,
            };
            if (dialog.ShowDialog(window) != true) return;
            if (addExe(dialog.FileName) is not { } item) return;
            var existing = tiles.FirstOrDefault(t => string.Equals(t.Game.Key, item.Key, StringComparison.OrdinalIgnoreCase));
            if (existing.Tile is not null) { Select(existing.Game); return; }
            AddTile(item, grid.Children.IndexOf(add));
            Select(item);
        };
        grid.Children.Add(add);

        search.TextChanged += (_, _) =>
        {
            var text = search.Text.Trim();
            hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            int shown = 0;
            foreach (var (tile, game) in tiles)
            {
                bool match = text.Length == 0 || game.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                             || game.Store.Contains(text, StringComparison.CurrentCultureIgnoreCase);
                tile.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) shown++;
            }
            empty.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        // Enter escolhe o primeiro jogo que aparece na busca.
        search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            var first = tiles.FirstOrDefault(t => t.Tile.Visibility == Visibility.Visible);
            if (first.Tile is not null) Select(first.Game);
            e.Handled = true;
        };

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.Children.Add(left);
        Grid.SetColumn(side, 1);
        layout.Children.Add(side);

        var root = new Grid { Margin = new Thickness(28) };
        root.Children.Add(new Border
        {
            Margin = new Thickness(-22), CornerRadius = new CornerRadius(48), Opacity = 0.4, IsHitTestVisible = false,
            Background = Res<Brush>("VioletGlow"),
        });
        // Fundo firme atrás do vidro: a cor de fundo do tema.
        root.Children.Add(new Border { CornerRadius = new CornerRadius(22), Background = ThemeManager.Brush("#FFFFFF", ColorRole.Background) });
        root.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1), Padding = new Thickness(26, 24, 22, 22),
            Background = Res<Brush>("GlassRaised"), BorderBrush = Res<Brush>("GlassRaisedEdge"), Child = layout,
        });
        window.Content = root;
        window.Loaded += (_, _) => PlaceOverOwner(window); // sem arrastar: fica no centro do app
        window.Loaded += (_, _) =>
        {
            Entrance.Play(root, 10, 200);
            // Já vem escolhido: o jogo da última vez; senão o jogo aberto agora (o primeiro da lista, se estiver aberto).
            var first = games.FirstOrDefault(g => string.Equals(g.Key, currentKey, StringComparison.OrdinalIgnoreCase))
                        ?? games.FirstOrDefault(g => g.IsRunning);
            if (first is not null) Select(first); else ShowNothing();
            search.Focus();
        };
        window.ShowDialog();
        return chosen;

        Button Tile(GamePickerItem game)
        {
            var tile = new Button
            {
                Style = Res<Style>("OutlineButton"), Width = TileWidth, Height = 140, Padding = new Thickness(10), Margin = new Thickness(0, 0, 10, 10),
                BorderBrush = Edge(), ToolTip = game.Store.Length > 0 ? game.Name + " · " + game.Store : game.Name,
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, "Jogo " + game.Name);
            var inner = new Grid { Width = TileWidth - 22, Height = 118 };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(Icon(game, 44, Res<Geometry>("Ico.Gamepad"), Res<Brush>("VioletSoft")));
            stack.Children.Add(new TextBlock
            {
                Text = game.Name, Foreground = Res<Brush>("Fg"), FontSize = 13, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                MaxHeight = 36, Width = TileWidth - 26, Margin = new Thickness(0, 10, 0, 0),
            });
            if (game.Store.Length > 0)
                stack.Children.Add(new TextBlock
                {
                    Text = game.Store, Foreground = Res<Brush>("Faint"), FontSize = 11.5, FontWeight = FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0),
                });
            inner.Children.Add(stack);
            if (game.IsRunning)
            {
                var pill = new Border
                {
                    Style = Res<Style>("Pill"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -4, -4, 0),
                };
                pill.Child = new TextBlock { Text = "ABERTO", Style = Res<Style>("PillText") };
                inner.Children.Add(pill);
            }
            tile.Content = inner;
            return tile;
        }
    }

    /// <summary>Centraliza a janela sobre o app (o dono da janela), sem deixar arrastar para fora dele.</summary>
    internal static void PlaceOverOwner(Window popup)
    {
        var owner = popup.Owner;
        if (owner is null) return;
        popup.Left = owner.Left + (owner.ActualWidth - popup.ActualWidth) / 2;
        popup.Top = owner.Top + (owner.ActualHeight - popup.ActualHeight) / 2;
    }

    /// <summary>Resultado depois de rodar (medido) ou da simulação: as linhas e OK. Nada é executado aqui.</summary>
    public static void ShowReport(Window? owner, string title, IReadOnlyList<GameLaunchRow> rows, string note, string icon = "Ico.Gamepad")
    {
        var app = Application.Current;
        T Res<T>(string key) => (T)app.FindResource(key);
        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Title = title, UseLayoutRounding = true,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI, Yu Gothic UI, Malgun Gothic"), FontSize = 13,
        };
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        if (owner is { IsLoaded: true }) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var body = new StackPanel { Width = 420 };
        var badge = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(28), HorizontalAlignment = HorizontalAlignment.Left,
            Background = ThemeManager.Brush("#DCFCE7", ColorRole.Background),
            Child = new LineIcon { Data = Res<Geometry>(icon), Foreground = ThemeManager.Brush("#16A34A", ColorRole.Foreground), Width = 28, Height = 28, StrokeThickness = 1.8 },
        };
        body.Children.Add(badge);
        body.Children.Add(new TextBlock
        {
            Text = title, FontFamily = Res<FontFamily>("Display"), FontSize = 22, FontWeight = FontWeights.SemiBold,
            Foreground = Res<Brush>("Fg"), Margin = new Thickness(0, 14, 0, 16), TextWrapping = TextWrapping.Wrap,
        });
        // Dono (14 Dez 2026): o OK tem que estar sempre à vista. A lista da Etapa 2 é longa e empurrava o botão para fora
        // da tela; agora as linhas rolam dentro de uma área com altura limitada e o OK fica fixo embaixo, largo e grande.
        var list = new StackPanel();
        foreach (var row in rows) list.Children.Add(Row(row, Res<Brush>("Fg"), Res<Brush>("Faint"), Res<Brush>("Violet")));
        if (note.Length > 0)
            list.Children.Add(new TextBlock { Text = note, Foreground = Res<Brush>("Faint"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        body.Children.Add(new ScrollViewer
        {
            Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(180, WorkAreaOf(window.Owner).Height - 330), Focusable = false,
        });
        var ok = new Button
        {
            Content = new TextBlock { Text = "OK", FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center },
            IsCancel = true, IsDefault = true, Style = Res<Style>("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(28, 14, 28, 14), Margin = new Thickness(0, 20, 0, 0), MinHeight = 50,
        };
        System.Windows.Automation.AutomationProperties.SetName(ok, "OK");
        ok.Click += (_, _) => window.Close();
        body.Children.Add(ok);

        var root = new Grid { Margin = new Thickness(28) };
        root.Children.Add(new Border
        {
            Margin = new Thickness(-22), CornerRadius = new CornerRadius(48), Opacity = 0.4, IsHitTestVisible = false, Background = Res<Brush>("VioletGlow"),
        });
        root.Children.Add(new Border { CornerRadius = new CornerRadius(22), Background = ThemeManager.Brush("#FFFFFF", ColorRole.Background) });
        root.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1), Padding = new Thickness(28, 26, 28, 22),
            Background = Res<Brush>("GlassRaised"), BorderBrush = Res<Brush>("GlassRaisedEdge"), Child = body,
        });
        window.Content = root;
        window.Loaded += (_, _) => { PlaceOverOwner(window); KeepOnScreen(window); }; // centro do app, sem sair da tela (o OK sempre à vista)
        window.Loaded += (_, _) => { Entrance.Play(root, 10, 200); ok.Focus(); };
        window.ShowDialog();
    }

    /// <summary>Empurra a janela para dentro da área de trabalho do monitor do app (app arrastado para baixo ou monitor menor).</summary>
    private static void KeepOnScreen(Window popup)
    {
        var area = WorkAreaOf(popup.Owner ?? popup);
        popup.Top = Math.Max(area.Top, Math.Min(popup.Top, area.Bottom - popup.ActualHeight));
        popup.Left = Math.Max(area.Left, Math.Min(popup.Left, area.Right - popup.ActualWidth));
    }

    /// <summary>Área de trabalho (sem a barra de tarefas), em unidades do WPF, do monitor onde a janela está.</summary>
    internal static Rect WorkAreaOf(Window? window)
    {
        try
        {
            if (window is not null)
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                var monitor = hwnd == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) && PresentationSource.FromVisual(window)?.CompositionTarget is { } target)
                {
                    var m = target.TransformFromDevice;
                    var topLeft = m.Transform(new Point(info.WorkLeft, info.WorkTop));
                    var bottomRight = m.Transform(new Point(info.WorkRight, info.WorkBottom));
                    return new Rect(topLeft, bottomRight);
                }
            }
        }
        catch (Exception) { }
        return SystemParameters.WorkArea;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public int MonLeft, MonTop, MonRight, MonBottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>Uma linha: ícone num círculo, o texto e, se houver, o detalhe menor embaixo.</summary>
    private static FrameworkElement Row(GameLaunchRow row, Brush fg, Brush faint, Brush violet)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), VerticalAlignment = VerticalAlignment.Top,
            Background = row.Warn ? ThemeManager.Brush("#FFF4E5", ColorRole.Background) : ThemeManager.Brush("#EEF4FF", ColorRole.Background),
            Child = new LineIcon
            {
                Data = (Geometry)Application.Current.FindResource(row.Icon), Width = 15, Height = 15, StrokeThickness = 1.8,
                Foreground = row.Warn ? ThemeManager.Brush("#B45309", ColorRole.Foreground) : violet,
            },
        });
        var text = new StackPanel { Margin = new Thickness(12, 4, 0, 0) };
        Grid.SetColumn(text, 1);
        text.Children.Add(new TextBlock { Text = row.Text, Foreground = fg, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(row.Detail))
            text.Children.Add(new TextBlock { Text = row.Detail, Foreground = faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        grid.Children.Add(text);
        return grid;
    }

    /// <summary>Ícone do executável; sem executável legível, o controle de jogo do tema.</summary>
    public static FrameworkElement Icon(GamePickerItem game, double size, Geometry fallback, Brush tint)
    {
        var source = GameIcons.Read(game.ExePath);
        if (source is not null)
        {
            var image = new Image { Source = source, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }
        return new LineIcon
        {
            Data = fallback, Foreground = tint, Width = size * 0.8, Height = size * 0.8, StrokeThickness = 1.6,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(size * 0.1),
        };
    }
}
