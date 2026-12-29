using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Madcast.App.ViewModels;

namespace Madcast.App.Views;

public partial class LibraryView : UserControl
{
    public LibraryView() => InitializeComponent();

    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // O evento passa também pelas pastas acima; só o item clicado está selecionado.
        if (sender is TreeViewItem { IsSelected: true })
            e.Handled = Open(sender);
    }

    private void OnItemKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TreeViewItem { IsSelected: true })
            e.Handled = Open(sender);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e) =>
        ContextMenus.OpenFor((FrameworkElement)((FrameworkElement)sender).Parent);

    private static bool Open(object sender)
    {
        if (((FrameworkElement)sender).DataContext is not LibraryNodeViewModel { IsFolder: false } node)
            return false;
        node.OpenCommand.Execute(null);
        return true;
    }
}
