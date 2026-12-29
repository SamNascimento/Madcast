using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Madcast.App.ViewModels;

namespace Madcast.App.Views;

public partial class RoomView : UserControl
{
    public RoomView() => InitializeComponent();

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
