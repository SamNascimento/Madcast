using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Madfire.App.ViewModels;

namespace Madfire.App.Views;

public partial class LibraryView : UserControl
{
    private readonly Func<UIElement, bool> _moveBack;

    public LibraryView() : this(element => element.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)))
    {
    }

    /// <param name="moveBack">Substitui, nos testes, a saída do foco, que de verdade depende da janela ativa.</param>
    public LibraryView(Func<UIElement, bool> moveBack)
    {
        _moveBack = moveBack;
        InitializeComponent();
    }

    /// <summary>
    /// O Tab para na árvore, e não em um item, e dali as setas não fazem nada. Passa o foco para o item
    /// escolhido ou o primeiro.
    /// </summary>
    private void OnTreeFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var tree = (TreeView)sender;
        // Voltando de um item (Shift+Tab) o foco fica na árvore, ou não se sairia mais dela.
        if (e.NewFocus != tree || IsMouseInUse(Mouse.LeftButton, Mouse.RightButton, Mouse.MiddleButton)
            || (e.OldFocus is DependencyObject old && tree.IsAncestorOf(old)))
            return;
        ItemToFocus(tree)?.Focus();
    }

    /// <summary>
    /// O item escolhido, em qualquer nível, ou o primeiro. O gerador de cada nível só conhece os próprios
    /// filhos, e parar na raiz trocaria a seleção, que decide a pasta de um item novo.
    /// </summary>
    public static TreeViewItem? ItemToFocus(TreeView tree) =>
        SelectedContainer(tree) ?? tree.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;

    private static TreeViewItem? SelectedContainer(ItemsControl parent)
    {
        for (var i = 0; i < parent.Items.Count; i++)
        {
            if (parent.ItemContainerGenerator.ContainerFromIndex(i) is not TreeViewItem item)
                continue;
            if (item.IsSelected)
                return item;
            if (SelectedContainer(item) is { } nested)
                return nested;
        }
        return null;
    }

    /// <summary>Com qualquer botão apertado o foco veio do mouse, e selecionar um item por conta própria atrapalharia.</summary>
    public static bool IsMouseInUse(params MouseButtonState[] buttons) => buttons.Contains(MouseButtonState.Pressed);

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
        else if (IsMenuKey(e.Key, e.SystemKey, e.KeyboardDevice.Modifiers) && HeaderOf(item) is { } header)
        {
            // O foco fica no item da árvore, e o menu pertence ao conteúdo dele: o WPF não o encontraria sozinho.
            ContextMenus.OpenFor(header, header);
            e.Handled = true;
        }
        else if (IsBackTab(e.Key, e.KeyboardDevice.Modifiers))
        {
            // Com um item escolhido, a árvore devolve a ele o foco que recebe, e o Shift+Tab não sairia dela.
            e.Handled = _moveBack(Tree);
        }
    }

    /// <summary>Tecla de menu ou Shift+F10, que o WPF entrega como tecla de sistema.</summary>
    public static bool IsMenuKey(Key key, Key systemKey, ModifierKeys modifiers) =>
        key == Key.Apps || (key == Key.System && systemKey == Key.F10 && modifiers == ModifierKeys.Shift);

    public static bool IsBackTab(Key key, ModifierKeys modifiers) => key == Key.Tab && modifiers == ModifierKeys.Shift;

    /// <summary>O conteúdo da linha, que é quem tem o menu.</summary>
    public static FrameworkElement? HeaderOf(TreeViewItem item) =>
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
