using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Madcast.App.ViewModels;
using Madcast.App.Views;
using Madcast.Core.Combat;
using Madcast.Core.Sheets;
using static Madcast.Tests.ThemeServiceTests;

namespace Madcast.Tests;

/// <summary>Teclado, foco e tamanhos das telas, montadas sem abrir uma janela.</summary>
[Collection(WpfCollection.Name)]
public class ViewTests
{
    private static LibraryItem Item(string name, LibraryItemKind kind, string? parent = null) =>
        new() { Id = name, Name = name, Kind = kind, ParentId = parent };

    private static (LibraryView View, TreeView Tree) Library(RoomViewModel room, double width, params LibraryItem[] items)
    {
        room.Library.Apply(items);
        var view = new LibraryView { DataContext = room.Library };
        Lay(view, width);
        return (view, Find<TreeView>(view, _ => true)!);
    }

    private static string NameOf(TreeViewItem? item) => ((LibraryNodeViewModel)item!.DataContext).Name;

    private static void WithRoom(Action<RoomViewModel> test) => WpfHost.Run(() =>
    {
        LoadStartupResources();
        using var directory = new TemporaryDirectory();
        test(OfflineRoom(directory));
    });

    [Fact]
    public void Returning_to_the_tree_keeps_an_item_selected_inside_a_folder() => WithRoom(room =>
    {
        var (view, tree) = Library(room, 260,
            Item("Criaturas", LibraryItemKind.Folder), Item("Heróis", LibraryItemKind.Folder),
            Item("Lia", LibraryItemKind.Character, "Heróis"));
        Assert.Equal("Criaturas", NameOf(LibraryView.ItemToFocus(tree)));

        room.Library.Roots.Single(n => n.Name == "Heróis").Children[0].IsSelected = true;
        Lay(view, 260);
        Assert.Equal("Lia", NameOf(LibraryView.ItemToFocus(tree)));
    });

    [Fact]
    public void The_menu_of_an_item_is_found_for_the_keyboard() => WithRoom(room =>
    {
        var (_, tree) = Library(room, 260, Item("Lia", LibraryItemKind.Character));
        Assert.NotNull(LibraryView.HeaderOf(LibraryView.ItemToFocus(tree)!)?.ContextMenu);
    });

    [Theory]
    [InlineData(Key.Apps, Key.None, ModifierKeys.None, true)]
    [InlineData(Key.System, Key.F10, ModifierKeys.Shift, true)]
    [InlineData(Key.System, Key.F10, ModifierKeys.None, false)]
    [InlineData(Key.Enter, Key.None, ModifierKeys.None, false)]
    public void Menu_keys_are_recognized(Key key, Key systemKey, ModifierKeys modifiers, bool expected) =>
        Assert.Equal(expected, LibraryView.IsMenuKey(key, systemKey, modifiers));

    [Fact]
    public void Only_shift_tab_goes_back()
    {
        Assert.True(LibraryView.IsBackTab(Key.Tab, ModifierKeys.Shift));
        Assert.False(LibraryView.IsBackTab(Key.Tab, ModifierKeys.None));
    }

    private static double RightOfOptions(LibraryView view, TreeView tree, string name)
    {
        var button = Find<Button>(tree, b => AutomationProperties.GetName(b) == $"Opções de {name}")!;
        Assert.True(button.ActualWidth >= 28);
        return button.TranslatePoint(new Point(button.ActualWidth, 0), view).X;
    }

    [Fact]
    public void A_long_name_does_not_push_the_options_of_the_others_away() => WithRoom(room =>
    {
        var longName = new string('a', 80);
        var (view, tree) = Library(room, 260,
            Item(longName, LibraryItemKind.Note), Item("Lia", LibraryItemKind.Character));
        Assert.InRange(RightOfOptions(view, tree, "Lia"), 240, 260);
        Assert.InRange(RightOfOptions(view, tree, longName), 240, 260);
    });

    [Fact]
    public void Deep_folders_keep_their_options_in_view() => WithRoom(room =>
    {
        var folders = Enumerable.Range(0, 10)
            .Select(i => Item($"Pasta {i}", LibraryItemKind.Folder, i == 0 ? null : $"Pasta {i - 1}"))
            .ToArray();
        var (view, tree) = Library(room, 220, folders);
        Assert.InRange(RightOfOptions(view, tree, "Pasta 9"), 200, 220);
    });

    [Fact]
    public void Only_a_pressed_button_counts_as_the_mouse()
    {
        Assert.False(LibraryView.IsMouseInUse(MouseButtonState.Released, MouseButtonState.Released));
        Assert.True(LibraryView.IsMouseInUse(MouseButtonState.Released, MouseButtonState.Pressed));
    }

    /// <summary>Teclado com o Shift apertado, que um teste não consegue apertar de verdade.</summary>
    private sealed class ShiftKeyboard() : KeyboardDevice(InputManager.Current)
    {
        protected override KeyStates GetKeyStatesFromSystem(Key key) =>
            key == Key.LeftShift ? KeyStates.Down : KeyStates.None;
    }

    [Fact]
    public void Shift_tab_on_an_item_leaves_the_tree() => WithRoom(room =>
    {
        room.Library.Apply([Item("Lia", LibraryItemKind.Character)]);
        var asked = new List<UIElement>();
        var view = new LibraryView(element =>
        {
            asked.Add(element);
            return true;
        }) { DataContext = room.Library };
        // O evento de tecla exige uma origem. Esta janela nunca aparece.
        using var source = new HwndSource(new HwndSourceParameters("Test") { Width = 300, Height = 300, WindowStyle = 0 }) { RootVisual = view };
        Lay(view, 260);
        var tree = Find<TreeView>(view, _ => true)!;
        var item = LibraryView.ItemToFocus(tree)!;
        item.IsSelected = true;

        var press = new KeyEventArgs(new ShiftKeyboard(), source, 0, Key.Tab) { RoutedEvent = UIElement.KeyDownEvent };
        item.RaiseEvent(press);

        Assert.Same(tree, Assert.Single(asked));
        Assert.True(press.Handled);
    });

    [Fact]
    public void Many_sheets_stay_in_one_row_and_the_open_one_is_in_view() => WithRoom(room =>
    {
        var view = new RoomView { DataContext = room };
        Lay(view, 964);
        foreach (var i in Enumerable.Range(1, 8))
            room.OpenSheet(new LibraryItem { Id = $"{i}", Name = $"Personagem comprido {i}", Kind = LibraryItemKind.Character, TemplateId = "d20" });
        Lay(view, 964);
        Lay(view, 964);

        var scroller = Find<ScrollViewer>(view, s => s.Name == "TabScroller")!;
        var tabs = new List<TabItem>();
        Find<TabItem>(view, tab =>
        {
            tabs.Add(tab);
            return false;
        });
        Assert.Equal(9, tabs.Count);
        Assert.Single(tabs.Select(tab => tab.TranslatePoint(new Point(), view).Y).Distinct());
        var last = tabs.Single(tab => tab.IsSelected);
        Assert.True(last.TranslatePoint(new Point(last.ActualWidth, 0), scroller).X <= scroller.ActualWidth + 1);
    });
    [Fact]
    public void Table_columns_fit_the_smallest_window() => WithRoom(room =>
    {
        // 964 é a largura de dentro da janela mínima, de 980.
        var view = new RoomView { DataContext = room };
        Lay(view, 964);
        var grid = Find<Grid>(view, g => g.ColumnDefinitions.Count == 5)!;
        Assert.True(grid.ColumnDefinitions.Sum(c => c.ActualWidth) <= grid.ActualWidth + 0.5);
    });

    [Fact]
    public void Npc_name_fits_the_narrowest_chat() => WithRoom(room =>
    {
        room.IsMaster = true;
        room.Chat.PersonaIndex = 2;
        var view = new ChatView { DataContext = room.Chat };
        Lay(view, 316);
        var name = Find<TextBox>(view, b => "Nome do NPC".Equals(b.ToolTip))!;
        Assert.True(name.TranslatePoint(new Point(name.ActualWidth, 0), view).X <= 304);
    });

    [Fact]
    public void Clicking_the_history_leaves_the_focus_where_it_was() => WithRoom(room =>
    {
        var view = new ChatView { DataContext = room.Chat };
        Lay(view, 600);
        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
        Find<Grid>(view, g => g.Name == "History")!.RaiseEvent(click);
        // Tratado aqui, o clique não chega ao ScrollViewer, que pegaria o foco.
        Assert.True(click.Handled);
    });

    [Fact]
    public void Splitters_take_the_focus_from_the_keyboard_but_not_from_the_mouse() => WithRoom(room =>
    {
        var view = new RoomView { DataContext = room };
        Lay(view, 1200);
        var splitter = Find<GridSplitter>(view, _ => true)!;
        Assert.True(splitter.Focusable);
        splitter.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
        Assert.False(splitter.Focusable);
        splitter.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
        Assert.True(splitter.Focusable);
    });

    private static (RoomView View, TabStripScroller Scroller, List<TabItem> Tabs) RoomWithSheets(RoomViewModel room, int sheets)
    {
        var view = new RoomView { DataContext = room };
        Lay(view, 964);
        foreach (var i in Enumerable.Range(1, sheets))
            room.OpenSheet(new LibraryItem { Id = $"{i}", Name = $"Personagem comprido {i}", Kind = LibraryItemKind.Character, TemplateId = "d20" });
        Lay(view, 964);
        Lay(view, 964);
        var tabs = new List<TabItem>();
        Find<TabItem>(view, tab =>
        {
            tabs.Add(tab);
            return false;
        });
        return (view, Find<TabStripScroller>(view, _ => true)!, tabs);
    }

    [Fact]
    public void Sheet_tabs_are_one_tab_stop_and_the_arrows_are_theirs() => WithRoom(room =>
    {
        var (view, scroller, tabs) = RoomWithSheets(room, 8);
        var strip = (StackPanel)scroller.Content;
        Assert.Equal((KeyboardNavigationMode.Once, KeyboardNavigationMode.Cycle, 1),
            (KeyboardNavigation.GetTabNavigation(strip), KeyboardNavigation.GetDirectionalNavigation(strip), KeyboardNavigation.GetTabIndex(strip)));

        using var source = new HwndSource(new HwndSourceParameters("Test") { Width = 964, Height = 800, WindowStyle = 0 }) { RootVisual = view };
        var arrow = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Left) { RoutedEvent = UIElement.KeyDownEvent };
        tabs[^1].RaiseEvent(arrow);
        Assert.False(arrow.Handled);
    });

    [Fact]
    public void Wheel_scrolls_the_sheet_tabs_and_the_bar_does_not_cover_them() => WithRoom(room =>
    {
        var (view, scroller, tabs) = RoomWithSheets(room, 8);
        Assert.Equal(Visibility.Visible, scroller.ComputedHorizontalScrollBarVisibility);
        Assert.Equal(16, ((StackPanel)scroller.Content).Margin.Bottom);
        var before = scroller.HorizontalOffset;
        Assert.True(before > 0);

        scroller.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
        Lay(view, 964);
        Assert.True(scroller.HorizontalOffset < before);
    });

    [Fact]
    public void Deeper_folders_are_still_indented() => WithRoom(room =>
    {
        var folders = Enumerable.Range(0, 7)
            .Select(i => Item($"Pasta {i}", LibraryItemKind.Folder, i == 0 ? null : $"Pasta {i - 1}"))
            .ToArray();
        var (view, tree) = Library(room, 260, folders);
        var lefts = Enumerable.Range(0, 7)
            .Select(i => Find<TextBlock>(tree, t => t.Text == $"Pasta {i}")!.TranslatePoint(new Point(), view).X)
            .ToList();
        Assert.All(lefts.Zip(lefts.Skip(1)), pair => Assert.True(pair.Second > pair.First));
    });

    [Fact]
    public void Clicking_a_splitter_that_has_the_focus_keeps_it() => WpfHost.Run(() =>
    {
        var splitter = new GridSplitter { Focusable = true };
        TabOnlyFocus.Press(splitter, hasFocus: true);
        Assert.True(splitter.Focusable);
        TabOnlyFocus.Press(splitter, hasFocus: false);
        Assert.False(splitter.Focusable);
    });

    [Fact]
    public void Npc_name_wraps_aligned_and_apart_from_the_list() => WithRoom(room =>
    {
        room.IsMaster = true;
        room.Chat.PersonaIndex = 2;
        var view = new ChatView { DataContext = room.Chat };
        Lay(view, 316);
        var name = Find<TextBox>(view, b => "Nome do NPC".Equals(b.ToolTip))!;
        var label = Find<TextBlock>(view, t => t.Text == "Falar como")!;
        var list = Find<ComboBox>(view, c => "Falar como".Equals(c.ToolTip))!;
        var corner = name.TranslatePoint(new Point(), view);
        Assert.Equal(label.TranslatePoint(new Point(), view).X, corner.X, 1);
        Assert.True(corner.Y >= list.TranslatePoint(new Point(0, list.ActualHeight), view).Y + 3.5);
    });

    private static void AssertTabOrder(params FrameworkElement[] elements) =>
        Assert.Equal(Enumerable.Range(0, elements.Length), elements.Select(KeyboardNavigation.GetTabIndex));

    [Fact]
    public void Fields_come_before_the_buttons_beside_them() => WithRoom(room =>
    {
        var chat = new ChatView { DataContext = room.Chat };
        Lay(chat, 600);
        AssertTabOrder(Find<TextBox>(chat, b => b.Name == "InputBox")!, Find<Button>(chat, b => "Enviar".Equals(b.Content))!);

        room.IsMaster = true;
        room.Combat.Apply(new CombatState { Actors = [new CombatActor { Id = "a", Name = "Lia" }] });
        var combat = new CombatView { DataContext = room.Combat };
        Lay(combat, 350);
        TextBox Box(string tip) => Find<TextBox>(combat, b => tip.Equals(b.ToolTip))!;
        Button Act(string tip) => Find<Button>(combat, b => tip.Equals(b.ToolTip))!;
        AssertTabOrder(Box("Iniciativa"), Box("Nome do ator"), Act("Adicionar efeito"), Act("Tirar do combate"));
        AssertTabOrder(Box("Nome do novo ator"), Find<Button>(combat, b => "Adicionar".Equals(b.Content))!);

        var sheet = new SheetView
        {
            DataContext = new SheetViewModel(room, new LibraryItem { Id = "s", Name = "Lia", Kind = LibraryItemKind.Character, TemplateId = "d20" }),
        };
        Lay(sheet, 900);
        AssertTabOrder(Find<TextBox>(sheet, b => AutomationProperties.GetName(b) == "Força")!,
            Find<Button>(sheet, b => AutomationProperties.GetName(b) == "Rolar Força")!);
    });

    [Fact]
    public void The_confirmation_window_is_named_after_its_question() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var window = new ConfirmWindow("Excluir Lia? Não dá para desfazer.");
        Assert.Equal("Excluir Lia? Não dá para desfazer.", AutomationProperties.GetName(window));
    });
}
