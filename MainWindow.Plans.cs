using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// "Gerenciar assinatura" (pedido do dono, 3 Dez 2026): painel no meio com o plano atual, os planos (valor por mês e
/// economia calculados em <see cref="HermesPlans"/>), Pix ou cartão, e o botão que abre o pagamento no site
/// (Mercado Pago). O app não cobra nada sozinho e nunca vê dado de cartão nem a chave do Mercado Pago.
/// </summary>
public partial class MainWindow
{
    private HermesPlan _selectedPlan = HermesPlans.Default;
    private PaymentMethodChoice _payMethod = PaymentMethodChoice.Pix;
    private bool _plansKeysHooked;

    private void BtnAccountPayment_Click(object sender, RoutedEventArgs e) => ShowPlans();

    private void ShowPlans()
    {
        PaintCurrentPlan();
        PaintPlans();
        if (!_plansKeysHooked)
        {
            _plansKeysHooked = true;
            PreviewKeyDown += (_, ev) =>
            {
                if (ev.Key == System.Windows.Input.Key.Escape && PlansSheet.Visibility == Visibility.Visible)
                {
                    PlansSheet.Visibility = Visibility.Collapsed;
                    ev.Handled = true;
                }
            };
        }
        PlansSheet.Visibility = Visibility.Visible;
        if (IsLoaded) Entrance.Play(PlansCard);
    }

    /// <summary>O que está valendo agora neste PC, sem inventar: conta conectada, recibo pago, teste ou nada.</summary>
    private void PaintCurrentPlan()
    {
        ActivationStatus status;
        try { status = RestoreRuntime.CurrentActivation(); } catch { status = ActivationStatus.Locked; }
        string title, sub, pill;
        if (_account.IsConnected && !string.IsNullOrWhiteSpace(_account.PlanName))
        {
            title = _account.PlanName!;
            sub = _account.ValidUntil is { } until ? $"Válido até {ShortDate.Day(until.ToLocalTime())}. Escolha abaixo para renovar ou subir de plano." : "Escolha abaixo para renovar ou subir de plano.";
            pill = "ATIVO";
        }
        else switch (status)
        {
            case ActivationStatus.Active:
                title = "Assinatura ativa"; sub = "Pagamento confirmado neste PC. Escolha abaixo para renovar ou subir de plano."; pill = "ATIVO"; break;
            case ActivationStatus.Grace:
                title = "Assinatura vencendo"; sub = "Renove para não perder o acesso."; pill = "RENOVAR"; break;
            case ActivationStatus.TestActive:
                title = "Liberação de teste"; sub = "Este PC está liberado só para teste (sem pagamento). Escolha um plano para ativar de verdade."; pill = "TESTE"; break;
            default:
                title = "Nenhum plano ativo"; sub = "Escolha um plano abaixo. Pix aprova na hora."; pill = "SEM PLANO"; break;
        }
        PlanCurrentText.Text = title;
        PlanCurrentSub.Text = sub;
        PlanCurrentPillText.Text = pill;
        PlansHeading.Text = pill == "ATIVO" ? "RENOVAR OU SUBIR DE PLANO" : "ESCOLHA O PLANO";
    }

    // O que todo plano libera. Só coisas que o app faz de verdade (nada de "+FPS garantido").
    private static readonly string[] PlanPerkLines =
    {
        "Otimização em 2 etapas, com Desfazer",
        "Modo de Jogo na hora da partida",
        "Diagnóstico e Anti-Cheat do PC",
        "Ping e desempenho medidos de verdade",
    };

    private void PaintPlans()
    {
        var blue = Res("Violet");

        if (PlanPerks.Children.Count == 0)
            foreach (var line in PlanPerkLines)
            {
                var perk = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 11) };
                perk.Children.Add(new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = ThemeManager.Brush("#2E5BFF", ColorRole.Background),
                    Child = new LineIcon { Data = (Geometry)FindResource("Ico.Check"), Foreground = Brushes.White, Width = 11, Height = 11, StrokeThickness = 2.6 },
                });
                perk.Children.Add(new TextBlock { Text = line, Foreground = ThemeManager.Brush("#E6EDFF", ColorRole.Foreground), FontSize = 12.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                PlanPerks.Children.Add(perk);
            }

        PlanTiles.Children.Clear();
        foreach (var plan in HermesPlans.All)
        {
            bool selected = plan == _selectedPlan;
            int savings = HermesPlans.SavingsPercent(plan);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Bolinha de escolha (rádio) desenhada: cheia e azul quando é o plano escolhido.
            var radio = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(selected ? 6 : 1.5), BorderBrush = selected ? blue : ThemeManager.Brush("#CBD5E1", ColorRole.Border), Background = ThemeManager.Brush("#FFFFFF", ColorRole.Background),
            };
            row.Children.Add(radio);

            var name = new StackPanel { Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            title.Children.Add(new TextBlock { Text = plan.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = ThemeManager.Brush("#0F1B33", ColorRole.Foreground), VerticalAlignment = VerticalAlignment.Center });
            if (plan.BestValue)
                title.Children.Add(Badge("MELHOR VALOR", blue, Brushes.White));
            if (plan.WasCents > plan.PriceCents)
                title.Children.Add(Badge(Loc.T("PROMOÇÃO"), ThemeManager.Brush("#FDECEC", ColorRole.Background), ThemeManager.Brush("#C81E1E", ColorRole.Foreground)));
            if (savings > 0)
                title.Children.Add(Badge($"-{savings}%", ThemeManager.Brush("#E7F8EE", ColorRole.Background), Res("Ok")));
            name.Children.Add(title);
            name.Children.Add(new TextBlock
            {
                Text = PlanSubText(plan),
                FontSize = 11.5, Foreground = Res("Muted"), Margin = new Thickness(0, 2, 0, 0),
            });
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var price = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (plan.WasCents > plan.PriceCents)
                price.Children.Add(new TextBlock { Text = HermesPlans.Money(plan.WasCents), FontSize = 11.5, Foreground = Res("Muted"), TextDecorations = TextDecorations.Strikethrough, HorizontalAlignment = HorizontalAlignment.Right });
            price.Children.Add(new TextBlock { Text = HermesPlans.Money(plan.PriceCents), FontSize = 17, FontWeight = FontWeights.Bold, Foreground = ThemeManager.Brush("#0F1B33", ColorRole.Foreground), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(price, 2);
            row.Children.Add(price);

            var tile = new Button
            {
                Style = (Style)FindResource("BareTile"),
                Margin = new Thickness(0, 0, 0, plan == HermesPlans.All[^1] ? 0 : 8),
                Tag = plan,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new Border
                {
                    CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 11, 18, 11),
                    BorderThickness = new Thickness(selected ? 2 : 1),
                    BorderBrush = selected ? blue : ThemeManager.Brush("#E5EAF2", ColorRole.Border),
                    Background = selected ? ThemeManager.Brush("#F3F7FF", ColorRole.Background) : ThemeManager.Brush("#FFFFFF", ColorRole.Background),
                    Child = row,
                },
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, $"{plan.Name}, {HermesPlans.Money(plan.PriceCents)}");
            tile.Click += (_, _) => { _selectedPlan = (HermesPlan)tile.Tag; PaintPlans(); };
            PlanTiles.Children.Add(tile);
        }

        PayPix.Style = PayCard.Style = (Style)FindResource("BareTile");
        PayPix.Content = MethodPill("Pix", "Ico.Zap", _payMethod == PaymentMethodChoice.Pix);
        PayCard.Content = MethodPill("Cartão", "Ico.Shield", _payMethod == PaymentMethodChoice.Card);

        PlanTotal.Text = HermesPlans.Money(_selectedPlan.PriceCents);
        PlanTotalSub.Text = _selectedPlan.Lifetime
            ? PlanSubText(_selectedPlan)
            : _selectedPlan.Months > 0
                ? $"Acesso por {_selectedPlan.Name} · {HermesPlans.Money(_selectedPlan.MonthlyCents)}/mês"
                : $"Acesso por {_selectedPlan.Name}";
        PlanPayText.Text = HermesPlans.PayButtonText(_selectedPlan, _payMethod);
    }

    /// <summary>Linha de baixo do plano. Vitalício em promoção diz até quando vale o preço (mesma data do site).</summary>
    private static string PlanSubText(HermesPlan plan) =>
        plan.Lifetime
            ? (plan.WasCents > plan.PriceCents
                ? string.Format(Loc.T("Vitalício · de {0} por {1} até {2}"), HermesPlans.Money(plan.WasCents), HermesPlans.Money(plan.PriceCents), HermesPlans.MaxPromoEndText)
                : Loc.T("Vitalício: acesso para sempre"))
            : plan.Months > 0 ? $"{HermesPlans.Money(plan.MonthlyCents)} por mês" : $"Acesso por {plan.Name}";

    private static Border Badge(string text, Brush back, Brush fore) => new()
    {
        CornerRadius = new CornerRadius(8), Background = back, Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = fore },
    };

    /// <summary>Um lado do seletor Pix | Cartão: o escolhido fica branco e "levantado" sobre o fundo cinza.</summary>
    private Border MethodPill(string title, string icon, bool selected)
    {
        var blue = Res("Violet");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new LineIcon { Data = (Geometry)FindResource(icon), Foreground = selected ? blue : Res("Muted"), Width = 14, Height = 14, StrokeThickness = 2.1, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = selected ? ThemeManager.Brush("#0F1B33", ColorRole.Foreground) : Res("Muted"), Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 7, 16, 7),
            Background = selected ? ThemeManager.Brush("#FFFFFF", ColorRole.Background) : Brushes.Transparent,
            Effect = selected ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.12, Color = Colors.Black } : null,
            Child = row,
        };
    }

    private static SolidColorBrush Brush(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

    private void PayMethod_Click(object sender, RoutedEventArgs e)
    {
        _payMethod = (sender as FrameworkElement)?.Tag as string == "Card" ? PaymentMethodChoice.Card : PaymentMethodChoice.Pix;
        PaintPlans();
    }

    /// <summary>Abre a loja do site com o plano e a forma escolhidos. No modo teste, só mostra o endereço.</summary>
    private void PlanPay_Click(object sender, RoutedEventArgs e)
    {
        var url = HermesPlans.CheckoutUrl(_selectedPlan, _payMethod);
        if (IsOptimizationTestMode)
        {
            PlanPayNote.Text = $"Modo teste: abriria {url}. Nada foi cobrado.";
            return;
        }
        try
        {
            LinkOpener.Open(url);
            PlanPayNote.Text = "Abrimos o pagamento no seu navegador. Depois de pagar, volte aqui.";
        }
        catch (Exception ex)
        {
            PlanPayNote.Text = $"Não abriu o navegador ({ex.Message}). Acesse {HermesPlans.StoreUrl}/loja.";
        }
    }

    private void PlansClose_Click(object sender, RoutedEventArgs e) => PlansSheet.Visibility = Visibility.Collapsed;
    private void PlansBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => PlansSheet.Visibility = Visibility.Collapsed;
}
