using System.Windows;
using System.Windows.Controls;

namespace Madcast.App.Views;

public partial class PeopleView : UserControl
{
    public PeopleView() => InitializeComponent();

    private void OnMoreClick(object sender, RoutedEventArgs e) =>
        ContextMenus.OpenFor((FrameworkElement)((Button)sender).Tag, (Button)sender);
}
