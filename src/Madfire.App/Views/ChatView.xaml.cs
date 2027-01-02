using System.Windows.Controls;
using System.Windows.Input;
using Madfire.App.ViewModels;

namespace Madfire.App.Views;

public partial class ChatView : UserControl
{
    private bool _followsNewest = true;

    public ChatView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Scroller.ScrollToEnd();
            InputBox.Focus();
        };
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Mudança de conteúdo ou de tamanho: acompanha o fim, a menos que a pessoa esteja lendo acima.
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
        {
            if (_followsNewest)
                Scroller.ScrollToEnd();
            return;
        }
        _followsNewest = Scroller.VerticalOffset >= Scroller.ScrollableHeight - 8;
    }

    private void OnHistoryMouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        var step = e.Key switch { Key.Up => -1, Key.Down => 1, _ => 0 };
        if (step == 0)
            return;
        ((ChatViewModel)DataContext).RecallSent(step);
        InputBox.CaretIndex = InputBox.Text.Length;
        e.Handled = true;
    }
}
