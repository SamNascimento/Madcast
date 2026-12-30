using System.Windows;
using System.Windows.Input;

namespace Madcast.App.Views;

/// <summary>
/// Foco do teclado, isolado porque o de verdade depende da janela ativa no Windows, e um teste não
/// pode depender do que mais acontece na área de trabalho.
/// </summary>
public interface IKeyboardFocus
{
    IInputElement? Focused { get; }
    bool IsWithin(UIElement element);

    /// <summary>Devolve falso se o elemento não pode mais receber o foco.</summary>
    bool MoveTo(IInputElement element);
    void Clear();
}

internal sealed class KeyboardFocus : IKeyboardFocus
{
    public IInputElement? Focused => Keyboard.FocusedElement;
    public bool IsWithin(UIElement element) => element.IsKeyboardFocusWithin;
    public bool MoveTo(IInputElement element) => element.Focus();
    public void Clear() => Keyboard.ClearFocus();
}
