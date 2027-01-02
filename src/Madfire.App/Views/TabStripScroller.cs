using System.Windows.Controls;
using System.Windows.Input;

namespace Madfire.App.Views;

/// <summary>Rolagem de uma fileira de abas.</summary>
public sealed class TabStripScroller : ScrollViewer
{
    private const double PixelsPerNotch = 48;

    /// <summary>
    /// As setas são das abas, que trocam com elas. O <see cref="ScrollViewer"/> as usaria para rolar antes de
    /// chegarem lá.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
    }

    /// <summary>A roda só rola na vertical, e uma fileira de abas cresce para o lado.</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (ScrollableWidth <= 0)
            return;
        ScrollToHorizontalOffset(HorizontalOffset - e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * PixelsPerNotch);
        e.Handled = true;
    }
}
