using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Madcast.App.Views;

/// <summary>
/// Um ComboBox fechado e com foco troca de opção com a roda do mouse e com qualquer letra. Aqui isso
/// mudaria e gravaria o tema de quem só queria rolar a página ou voltar a escrever no chat.
/// </summary>
public partial class AppearancePicker : UserControl
{
    private readonly IKeyboardFocus _focus;
    private IInputElement? _focusedBefore;
    private bool _isUsingMouse;

    public AppearancePicker() : this(new KeyboardFocus())
    {
    }

    public AppearancePicker(IKeyboardFocus focus)
    {
        _focus = focus;
        InitializeComponent();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Com a lista aberta, o clique é na opção, e o foco de antes já foi guardado.
        var picker = (ComboBox)sender;
        if (picker.IsDropDownOpen)
            return;
        _isUsingMouse = true;
        _focusedBefore = _focus.IsWithin(picker) ? null : _focus.Focused;
    }

    /// <summary>Devolve o foco só a quem usou o mouse; pelo teclado, a pessoa perderia o lugar na tela.</summary>
    private void OnDropDownClosed(object? sender, EventArgs e)
    {
        if (_isUsingMouse && _focus.IsWithin((ComboBox)sender!) && (_focusedBefore is null || !_focus.MoveTo(_focusedBefore)))
            _focus.Clear();
        _isUsingMouse = false;
        _focusedBefore = null;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen)
            return;
        e.Handled = true;
        // Sai daqui de novo, já fora do ComboBox, para a página rolar.
        RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }
}
