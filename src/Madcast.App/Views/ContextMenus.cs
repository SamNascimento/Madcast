using System.Windows;

namespace Madcast.App.Views;

internal static class ContextMenus
{
    /// <summary>Abre por um botão o mesmo menu do clique direito, que é difícil de descobrir sozinho.</summary>
    public static void OpenFor(FrameworkElement element)
    {
        if (element.ContextMenu is not { } menu)
            return;
        menu.PlacementTarget = element;
        menu.DataContext = element.DataContext;
        menu.IsOpen = true;
    }
}
