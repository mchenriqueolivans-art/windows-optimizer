using System.Windows;
using System.Windows.Controls;

namespace ResetExplode;

/// <summary>Configurações > Aplicativo > Idioma: marca o idioma salvo e troca a interface na hora (Loc).</summary>
public partial class MainWindow
{
    private bool _langPainting;

    private void LangPicker_Loaded(object sender, RoutedEventArgs e)
    {
        _langPainting = true;
        try
        {
            foreach (var tile in LangPicker.Children.OfType<RadioButton>())
                tile.IsChecked = (string)tile.Tag == Loc.Current;
        }
        finally { _langPainting = false; }
    }

    private void Lang_Checked(object sender, RoutedEventArgs e)
    {
        if (_langPainting || sender is not FrameworkElement { Tag: string code } || code == Loc.Current) return;
        _settings.Language = Loc.Normalize(code);
        try { _settings.Save(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("Idioma não salvo: " + ex.Message);
        }
        Loc.SetLanguage(code);
    }
}
