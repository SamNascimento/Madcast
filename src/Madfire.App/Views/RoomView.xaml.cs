using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Madfire.App.ViewModels;

namespace Madfire.App.Views;

public partial class RoomView : UserControl
{
    public RoomView() => InitializeComponent();

    /// <summary>Uma ficha recém-aberta pode nascer fora da parte visível das abas.</summary>
    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // As listas de dentro das abas também avisam as suas escolhas por este mesmo evento.
        if (e.OriginalSource != sender || sender is not TabControl tabs)
            return;
        // Depois do layout, porque a aba nova ainda não tem lugar.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
            () => (tabs.ItemContainerGenerator.ContainerFromItem(tabs.SelectedItem) as TabItem)?.BringIntoView());
    }

    private void OnCopyAddress(object sender, RoutedEventArgs e)
    {
        var room = (RoomViewModel)DataContext;
        try
        {
            Clipboard.SetText(room.ShareAddress);
        }
        catch (ExternalException)
        {
            // Outro programa pode estar segurando a área de transferência.
            room.ShowError("Não consegui copiar agora. Tente de novo.");
        }
    }
}
