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

    private void PaintPlans()
    {
        var blue = Res("Violet");
        PlanTiles.Children.Clear();
        foreach (var plan in HermesPlans.All)
        {
            bool selected = plan == _selectedPlan;
            int savings = HermesPlans.SavingsPercent(plan);
            var body = new StackPanel();
            var top = new Grid { Height = 22 };
            top.Children.Add(new TextBlock { Text = plan.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Brush("#0F1B33"), VerticalAlignment = VerticalAlignment.Center });
            if (plan.BestValue)
                top.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9), Background = blue, Padding = new Thickness(7, 2, 7, 3),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "MELHOR VALOR", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
                });
            body.Children.Add(top);
            body.Children.Add(new TextBlock { Text = HermesPlans.Money(plan.PriceCents), FontSize = 21, FontWeight = FontWeights.Bold, Foreground = Brush("#0F1B33"), Margin = new Thickness(0, 10, 0, 0) });
            body.Children.Add(new TextBlock { Text = HermesPlans.MonthlyLine(plan), FontSize = 11.5, Foreground = Res("Muted"), Margin = new Thickness(0, 2, 0, 0) });
            body.Children.Add(new TextBlock
            {
                Text = savings > 0 ? $"Economize {savings}%" : " ",
                FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Res("Ok"), Margin = new Thickness(0, 8, 0, 0),
            });

            var tile = new Button
            {
                Style = (Style)FindResource("BareTile"),
                Margin = new Thickness(0, 0, plan == HermesPlans.All[^1] ? 0 : 10, 0),
                Tag = plan,
                Content = new Border
                {
                    CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 12, 14, 12),
                    BorderThickness = new Thickness(selected ? 2 : 1),
                    BorderBrush = selected ? blue : Brush("#E2E8F0"),
                    Background = selected ? Brush("#F2F6FF") : Brushes.White,
                    Child = body,
                },
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, $"{plan.Name}, {HermesPlans.Money(plan.PriceCents)}");
            tile.Click += (_, _) => { _selectedPlan = (HermesPlan)tile.Tag; PaintPlans(); };
            PlanTiles.Children.Add(tile);
        }

        PayPix.Style = PayCard.Style = (Style)FindResource("BareTile");
        PayPix.Content = MethodTile("Pix", "Aprovação na hora · QR code ou copia e cola", "Ico.Zap", _payMethod == PaymentMethodChoice.Pix);
        PayCard.Content = MethodTile("Cartão de crédito", "Crédito pelo Mercado Pago", "Ico.Shield", _payMethod == PaymentMethodChoice.Card);
        PlanPayText.Text = HermesPlans.PayButtonText(_selectedPlan, _payMethod);
    }

    private Border MethodTile(string title, string sub, string icon, bool selected)
    {
        var blue = Res("Violet");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = selected ? blue : Res("VioletWash"),
            Child = new LineIcon { Data = (Geometry)FindResource(icon), Foreground = selected ? Brushes.White : blue, Width = 17, Height = 17, StrokeThickness = 2 },
        });
        var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Brush("#0F1B33") });
        text.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = Res("Muted"), Margin = new Thickness(0, 1, 0, 0) });
        row.Children.Add(text);
        return new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 11, 14, 11),
            BorderThickness = new Thickness(selected ? 2 : 1), BorderBrush = selected ? blue : Brush("#E2E8F0"),
            Background = selected ? Brush("#F2F6FF") : Brushes.White, Child = row,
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
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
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
