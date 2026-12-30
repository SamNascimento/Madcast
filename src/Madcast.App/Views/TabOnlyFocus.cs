using System.Windows;
using System.Windows.Controls.Primitives;

namespace Madcast.App.Views;

/// <summary>
/// Deixa um divisor alcançável pelo Tab sem tirar o foco de quem o arrasta com o mouse, que
/// normalmente está no meio de uma mensagem.
/// </summary>
public static class TabOnlyFocus
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TabOnlyFocus), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(Thumb thumb) => (bool)thumb.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Thumb thumb, bool value) => thumb.SetValue(IsEnabledProperty, value);

    /// <summary>
    /// Se o foco já está no divisor, não há de quem tirá-lo, e deixar de poder recebê-lo o jogaria fora.
    /// </summary>
    public static void Press(Thumb thumb, bool hasFocus)
    {
        if (!hasFocus)
            thumb.Focusable = false;
    }

    private static void OnIsEnabledChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not Thumb thumb || e.NewValue is not true)
            return;
        // O Thumb chama Focus() no próprio clique; sem poder receber o foco, ele fica onde estava.
        thumb.PreviewMouseLeftButtonDown += (_, _) => Press(thumb, thumb.IsKeyboardFocused);
        thumb.DragCompleted += (_, _) => thumb.Focusable = true;
    }
}
