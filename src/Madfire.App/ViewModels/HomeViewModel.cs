using System.Collections.ObjectModel;
using System.IO;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madfire.App.Services;
using Madfire.Core.Contracts;
using Madfire.Core.Rooms;
using Madfire.Server;

namespace Madfire.App.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly IDialogs _dialogs;

    [ObservableProperty] private string _nick;
    [ObservableProperty] private string _joinAddress;
    [ObservableProperty] private string _newRoomName = "";
    [ObservableProperty] private string _newRoomSystem = "";
    [ObservableProperty] private string _port = RoomProtocol.DefaultPort.ToString();
    [ObservableProperty] private bool _acceptRemote;
    [ObservableProperty] private string _error = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public HomeViewModel(AppSettings settings, IDialogs dialogs, string error = "")
    {
        _settings = settings;
        _dialogs = dialogs;
        _nick = settings.Nick;
        _joinAddress = settings.LastAddress;
        _error = error;
        Rooms = [.. settings.Rooms.OrderByDescending(r => r.LastOpened)];
    }

    public event Action<RoomViewModel>? RoomOpened;

    public ObservableCollection<SavedRoom> Rooms { get; }
    public bool HasRooms => Rooms.Count > 0;
    public bool IsIdle => !IsBusy;

    // Senhas não são gravadas nem exibidas; o PasswordBox do WPF não aceita binding.
    public string JoinPassword { get; set; } = "";
    public string HostPassword { get; set; } = "";

    [RelayCommand]
    private Task CreateRoom() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(NewRoomName))
            throw new RoomException(ErrorCodes.InvalidInput, "Dê um nome para a mesa.");
        ValidateHosting();
        if (!ConfirmPassword(hadPassword: false))
            return;

        var room = new SavedRoom(Guid.NewGuid().ToString("N"), NewRoomName.Trim(), NewRoomSystem.Trim(), DateTimeOffset.Now);
        var directory = _settings.RoomDirectory(room.Id);
        try
        {
            RoomHost.SaveRoomInfo(directory, new RoomInfo { Name = room.Name, System = room.System });
            await HostAsync(room);
        }
        catch
        {
            // A mesa nem chegou a abrir. Sem isto, cada nova tentativa deixaria uma cópia vazia.
            DeleteQuietly(directory);
            throw;
        }
    });

    [RelayCommand]
    private Task OpenRoom(SavedRoom room) => RunAsync(async () =>
    {
        ValidateHosting();
        if (ConfirmPassword(room.HasPassword))
            await HostAsync(room);
    });

    [RelayCommand]
    private Task JoinRoom() => RunAsync(async () =>
    {
        ValidateNick();
        var endpoint = RoomAddress.Parse(JoinAddress);
        _settings.LastAddress = JoinAddress.Trim();
        _settings.Save();
        var room = await ConnectAsync(endpoint, JoinPassword, host: null, shareAddress: "");
        RoomOpened?.Invoke(room);
    });

    [RelayCommand]
    private void ShowAbout() => _dialogs.ShowAbout();

    private async Task HostAsync(SavedRoom room)
    {
        RoomHost host;
        try
        {
            // Fora da thread da interface: abrir o banco e o servidor travaria a janela.
            host = await Task.Run(() => RoomHost.StartAsync(new RoomHostOptions
            {
                DataDirectory = _settings.RoomDirectory(room.Id),
                Password = HostPassword,
                Port = ParsePort(),
                AcceptRemote = AcceptRemote,
            }));
        }
        catch (IOException error) when (error.InnerException is not null)
        {
            throw new RoomException(ErrorCodes.InvalidInput, $"A porta {Port} já está em uso. Escolha outra.");
        }
        catch (SocketException)
        {
            throw new RoomException(ErrorCodes.InvalidInput, $"Não consegui usar a porta {Port}. Escolha outra.");
        }

        RoomViewModel? opened = null;
        try
        {
            var ip = AcceptRemote ? RoomAddress.FindLocalNetworkAddress() ?? "127.0.0.1" : "127.0.0.1";
            opened = await ConnectAsync(new RoomEndpoint(host.LocalAddress, host.Code), HostPassword, host,
                RoomAddress.Format(ip, host.Port, host.Code));
            Remember(room);
        }
        catch
        {
            // A mesa aberta encerra o próprio servidor; sem ela, sobra só o servidor.
            await (opened?.DisposeAsync() ?? host.DisposeAsync());
            throw;
        }
        RoomOpened?.Invoke(opened);
    }

    private void Remember(SavedRoom room)
    {
        _settings.Rooms.RemoveAll(r => r.Id == room.Id);
        _settings.Rooms.Add(room with { LastOpened = DateTimeOffset.Now, HasPassword = HostPassword.Length > 0 });
        _settings.Save();
    }

    /// <summary>Abrir sem senha é permitido, mas nunca por esquecimento.</summary>
    private bool ConfirmPassword(bool hadPassword)
    {
        if (HostPassword.Length > 0)
            return true;
        if (AcceptRemote)
            return _dialogs.Confirm("Abrir a mesa sem senha? Qualquer pessoa na sua rede poderá entrar e ler o histórico.");
        return !hadPassword || _dialogs.Confirm("Esta mesa tinha senha da última vez. Abrir sem senha?");
    }

    private static void DeleteQuietly(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Sobra uma pasta que nenhuma lista mostra; o erro que importa é o da abertura.
        }
    }

    private async Task<RoomViewModel> ConnectAsync(RoomEndpoint endpoint, string password, RoomHost? host, string shareAddress)
    {
        var credentials = new RoomCredentials(Nick.Trim(), password, _settings.ClientSecret, host?.MasterKey);
        var client = new RoomClient(endpoint, credentials, _settings.AudioCacheDirectory);
        // O view model precisa existir antes de conectar, para não perder a primeira foto da mesa.
        var room = new RoomViewModel(client, _settings, _dialogs, host, shareAddress);
        try
        {
            await client.ConnectAsync();
        }
        catch
        {
            room.Sound.Dispose();
            await client.DisposeAsync();
            throw;
        }
        return room;
    }

    private void ValidateHosting()
    {
        ValidateNick();
        ParsePort();
    }

    private void ValidateNick()
    {
        if (string.IsNullOrWhiteSpace(Nick))
            throw new RoomException(ErrorCodes.InvalidInput, "Escolha um nick primeiro.");
        _settings.Nick = Nick.Trim();
        _settings.Save();
    }

    private int ParsePort() =>
        int.TryParse(Port, out var port) && port is >= 1024 and <= 65535
            ? port
            : throw new RoomException(ErrorCodes.InvalidInput, "A porta deve ficar entre 1024 e 65535.");

    private async Task RunAsync(Func<Task> action)
    {
        if (IsBusy)
            return;
        IsBusy = true;
        Error = "";
        try
        {
            await action();
        }
        catch (Exception error)
        {
            Error = RoomClient.Describe(error);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
