using System.Windows;

namespace Madcast.App.Views;

/// <summary>Pergunta de sim ou não. A <c>MessageBox</c> do Windows ignora o tema do app.</summary>
public partial class ConfirmWindow : Window
{
    public ConfirmWindow(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
        Loaded += (_, _) => NoButton.Focus();
    }

    private void OnYes(object sender, RoutedEventArgs e) => DialogResult = true;
}
