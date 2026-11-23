using System.Windows;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Painel CONFIGURAR CONTA. Ainda não existe servidor de conta: <see cref="DisconnectedAccount"/> informa
/// "não conectado" e os botões sem motor ficam desabilitados. Só "Desfazer otimização" funciona hoje.
/// </summary>
public partial class MainWindow
{
    private readonly IAccountInfo _account = new DisconnectedAccount();

    private void RefreshAccount()
    {
        var view = AccountView.From(_account);
        AccountBadgeText.Text = view.StatusBadge;
        SideAccountStatus.Text = _account.IsConnected ? view.AccountName : AccountView.NotConnected;
        AccountEmail.Text = view.Email;
        AccountName.Text = view.AccountName;
        AccountDiscord.Text = view.Discord;
        AccountPlan.Text = view.Plan;
        AccountValidity.Text = view.Validity;
        AccountPaymentMethod.Text = view.PaymentMethod;

        // Campo vazio (não conectado) fica apagado; valor real, em branco.
        var valueBrush = (Brush)FindResource(_account.IsConnected ? "Fg" : "Faint");
        foreach (var field in new[] { AccountEmail, AccountName, AccountDiscord, AccountPlan, AccountValidity, AccountPaymentMethod })
            field.Foreground = valueBrush;

        AccountPayments.ItemsSource = _account.Payments;
        AccountPaymentsEmpty.Text = view.PaymentHistoryEmpty;
        AccountPaymentsEmptyRow.Visibility = _account.Payments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        BtnAccountSignIn.IsEnabled = _account.CanSignIn;
        BtnAccountPayment.IsEnabled = _account.CanManagePayment;
        BtnUninstall.IsEnabled = _account.CanUninstall;

        // Estado real do Windows Update, lido do Windows (não muda nada).
        var update = WindowsUpdateStatus.Read();
        WindowsUpdateStateText.Text = WindowsUpdateStatus.Text(update).ToUpperInvariant();
        WindowsUpdateStateText.Foreground = (Brush)FindResource(update switch
        {
            WindowsUpdateState.Active => "Ok",
            WindowsUpdateState.Blocked => "Warn",
            _ => "Muted",
        });
        var (tint, edge) = update switch
        {
            WindowsUpdateState.Active => ("#1F6FD6A0", "#4D6FD6A0"),
            WindowsUpdateState.Blocked => ("#1FFFC46B", "#4DFFC46B"),
            _ => ("#14FFFFFF", "#26FFFFFF"),
        };
        WindowsUpdateBadge.Background = (Brush)new BrushConverter().ConvertFromString(tint)!;
        WindowsUpdateBadge.BorderBrush = (Brush)new BrushConverter().ConvertFromString(edge)!;
        BtnWindowsUpdateOn.IsEnabled = _account.CanReenableWindowsUpdate && update == WindowsUpdateState.Blocked;
    }

    private void ShowAccountStatus(string text)
    {
        AccountStatus.Text = text;
        AccountStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
