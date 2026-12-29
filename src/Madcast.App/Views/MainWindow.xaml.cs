using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Madcast.App.ViewModels;

namespace Madcast.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _model;
    private bool _isRoomClosed;

    public MainWindow(MainViewModel model)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        DataContext = _model = model;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_isRoomClosed || _model.Current is not RoomViewModel room)
            return;

        // Fechar a mesa é assíncrono e a janela não espera: cancela agora e fecha ao terminar.
        e.Cancel = true;
        if (room.IsMaster && !room.Dialogs.Confirm("Fechar o Madcast? A mesa será encerrada para todos. O que foi feito fica salvo."))
            return;

        // Alguns campos, como os do combate, só gravam ao perder o foco.
        Keyboard.ClearFocus();
        await _model.CloseRoomAsync();
        _isRoomClosed = true;
        Close();
    }
}
