using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

namespace ResetExplode;

/// <summary>
/// Tela de ativação mostrada no boot quando o app está travado (sem recibo pago nem liberação de teste). "Pagar e
/// ativar" abre a loja; "Liberar no modo teste" (só enquanto não há servidor) marca a liberação fake. Fechar sem ativar
/// deixa <see cref="ActivatedInTest"/> falso, e o app encerra — não dá para usar sem ativar.
/// </summary>
public partial class ActivationWindow : Window
{
    private const string StoreUrl = "https://blackholecup.com.br";

    /// <summary>Verdadeiro quando a pessoa liberou pelo modo teste nesta tela.</summary>
    public bool ActivatedInTest { get; private set; }

    public ActivationWindow(string machineId, bool allowTestActivation)
    {
        InitializeComponent();
        FingerprintText.Text = machineId;
        if (allowTestActivation)
        {
            BtnTest.Visibility = Visibility.Visible;
            TestNote.Visibility = Visibility.Visible;
        }
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) => Entrance.Play(Body, 10, 200);
    }

    private void Pay_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(StoreUrl) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            GlassDialog.Tell(this, "Abra a loja", "Não consegui abrir o navegador. Acesse " + StoreUrl + " para ativar.");
        }
    }

    private void Test_Click(object sender, RoutedEventArgs e) { ActivatedInTest = true; Close(); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
