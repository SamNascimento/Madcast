using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Madcast.App.ViewModels;

namespace Madcast.App.Views;

public partial class LibraryView : UserControl
{
    public LibraryView() => InitializeComponent();

    /// <summary>
    /// O Tab para na árvore, e não em um item, e dali as setas não fazem nada. Passa o foco para o item
    /// escolhido ou o primeiro.
    /// </summary>
    private void OnTreeFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var tree = (TreeView)sender;
        // Voltando de um item (Shift+Tab) o foco fica na árvore, ou não se sairia mais dela.
        if (e.NewFocus != tree || Mouse.LeftButton == MouseButtonState.Pressed
            || (e.OldFocus is DependencyObject old && tree.IsAncestorOf(old)))
            return;
        var target = tree.SelectedItem is { } selected && tree.ItemContainerGenerator.ContainerFromItem(selected) is TreeViewItem item
            ? item
            : tree.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;
        target?.Focus();
    }

    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // O evento passa também pelas pastas acima; só o item clicado está selecionado.
        if (sender is TreeViewItem { IsSelected: true })
            e.Handled = Open(sender);
    }

    private void OnItemKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TreeViewItem { IsSelected: true } item)
            return;
        if (e.Key == Key.Enter)
            e.Handled = Open(sender);
        else if (IsMenuKey(e) && HeaderOf(item) is { } header)
        {
            // O foco fica no item da árvore, e o menu pertence ao conteúdo dele: o WPF não o encontraria sozinho.
            ContextMenus.OpenFor(header, header);
            e.Handled = true;
        }
        else if (e.Key == Key.Tab && e.KeyboardDevice.Modifiers == ModifierKeys.Shift)
        {
            // Com um item escolhido, a árvore devolve a ele o foco que recebe, e o Shift+Tab não sairia dela.
            e.Handled = Tree.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
        }
    }

    private static bool IsMenuKey(KeyEventArgs e) =>
        e.Key == Key.Apps || (e.Key == Key.System && e.SystemKey == Key.F10 && e.KeyboardDevice.Modifiers == ModifierKeys.Shift);

    private static FrameworkElement? HeaderOf(TreeViewItem item) =>
        item.Template.FindName("PART_Header", item) is ContentPresenter presenter && VisualTreeHelper.GetChildrenCount(presenter) > 0
            ? VisualTreeHelper.GetChild(presenter, 0) as FrameworkElement
            : null;

    private void OnMoreClick(object sender, RoutedEventArgs e) =>
        ContextMenus.OpenFor((FrameworkElement)((FrameworkElement)sender).Parent, (UIElement)sender);

    private static bool Open(object sender)
    {
        if (((FrameworkElement)sender).DataContext is not LibraryNodeViewModel { IsFolder: false } node)
            return false;
        node.OpenCommand.Execute(null);
        return true;
    }
}
