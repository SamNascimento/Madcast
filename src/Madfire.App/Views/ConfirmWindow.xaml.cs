using System.Windows;
using System.Windows.Automation;

namespace Madfire.App.Views;

/// <summary>Pergunta de sim ou não. A <c>MessageBox</c> do Windows ignora o tema do app.</summary>
public partial class ConfirmWindow : Window
{
    public ConfirmWindow(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
        // O foco vai direto para "Não": sem a pergunta no nome da janela, o Narrador não a leria.
        AutomationProperties.SetName(this, message);
        Loaded += (_, _) => NoButton.Focus();
    }

    private void OnYes(object sender, RoutedEventArgs e) => DialogResult = true;
}
