using System.Windows;
using System.Windows.Controls.Primitives;

namespace Madcast.App.Views;

internal static class ContextMenus
{
    /// <summary>
    /// Abre pelo botão ou pelo teclado o mesmo menu do clique direito, que é difícil de descobrir sozinho.
    /// </summary>
    /// <param name="anchor">Onde o menu aparece. Sem isto ele abriria junto do mouse, longe de quem usa o teclado.</param>
    public static void OpenFor(FrameworkElement element, UIElement anchor)
    {
        if (element.ContextMenu is not { } menu)
            return;
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.DataContext = element.DataContext;
        menu.Closed += RestorePlacement;
        menu.IsOpen = true;

        // O clique direito usa o mesmo menu e precisa continuar abrindo onde o mouse está.
        void RestorePlacement(object sender, RoutedEventArgs e)
        {
            menu.Closed -= RestorePlacement;
            menu.ClearValue(System.Windows.Controls.ContextMenu.PlacementProperty);
            menu.ClearValue(System.Windows.Controls.ContextMenu.PlacementTargetProperty);
        }
    }
}
