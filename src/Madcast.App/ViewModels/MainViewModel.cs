using CommunityToolkit.Mvvm.ComponentModel;
using Madcast.App.Services;

namespace Madcast.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly IDialogs _dialogs;

    [ObservableProperty] private object _current = null!;

    public MainViewModel(AppSettings settings, IDialogs dialogs)
    {
        _settings = settings;
        _dialogs = dialogs;
        ShowHome();
    }

    /// <summary>Encerra a mesa aberta, se houver. Chamado também ao fechar a janela.</summary>
    public async Task CloseRoomAsync()
    {
        if (Current is not RoomViewModel room)
            return;
        ShowHome();
        await room.DisposeAsync();
    }

    private void ShowHome(string error = "")
    {
        var home = new HomeViewModel(_settings, _dialogs, error);
        home.RoomOpened += room =>
        {
            room.Ended += reason => OnRoomEnded(room, reason);
            Current = room;
        };
        Current = home;
    }

    private async void OnRoomEnded(RoomViewModel room, string? reason)
    {
        if (Current != room)
            return;
        ShowHome(reason ?? "");
        await room.DisposeAsync();
    }
}
