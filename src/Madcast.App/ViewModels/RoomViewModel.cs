using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madcast.App.Services;
using Madcast.Core.Contracts;
using Madcast.Core.Rooms;
using Madcast.Core.Sheets;
using Madcast.Server;

namespace Madcast.App.ViewModels;

/// <summary>Primeira aba, com chat, biblioteca, som, jogadores e combate.</summary>
public sealed record TableTab(RoomViewModel Room)
{
    public string Title => "Mesa";
}

public sealed partial class RoomViewModel : ObservableObject, IAsyncDisposable
{
    private static readonly TimeSpan FieldSendInterval = TimeSpan.FromMilliseconds(400);

    private readonly RoomHost? _host;

    // Campos de ficha digitados aqui que a mesa ainda não confirmou.
    private readonly Dictionary<(string ItemId, string Key), SheetFieldChange> _unsentFields = [];
    private bool _isSendScheduled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModerated))]
    private RoomInfo _info = new() { Name = "Mesa" };

    [ObservableProperty] private object? _selectedTab;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isReconnecting;
    [ObservableProperty] private bool _isMaster;

    /// <param name="host">Servidor aberto por este app, encerrado junto com a mesa. Nulo para jogadores.</param>
    /// <param name="shareAddress">Endereço que o mestre passa aos jogadores.</param>
    public RoomViewModel(RoomClient client, AppSettings settings, IDialogs dialogs, RoomHost? host, string shareAddress)
    {
        Client = client;
        Dialogs = dialogs;
        _host = host;
        ShareAddress = shareAddress;
        Chat = new ChatViewModel(this);
        Library = new LibraryViewModel(this);
        Combat = new CombatViewModel(this);
        Sound = new SoundViewModel(this, settings);
        // O papel precisa estar certo antes da primeira foto, porque os itens dependem dele.
        _isMaster = host is not null;
        Tabs = [new TableTab(this)];
        _selectedTab = Tabs[0];

        client.SnapshotReceived += ApplySnapshot;
        client.RoomChanged += info => Info = info;
        client.ChatReceived += Chat.Add;
        client.ParticipantsChanged += ApplyParticipants;
        client.LibraryChanged += ApplyLibrary;
        client.SheetFieldChanged += ApplyField;
        client.CombatChanged += Combat.Apply;
        client.TracksChanged += Sound.ApplyTracks;
        client.MusicChanged += Sound.ApplyMusic;
        client.EffectPlayed += Sound.PlayEffect;
        client.IsReconnectingChanged += value => IsReconnecting = value;
        client.Disconnected += reason => Ended?.Invoke(reason);
    }

    /// <summary>A mesa terminou. O texto é o motivo, ou nulo quando o próprio usuário saiu.</summary>
    public event Action<string?>? Ended;

    public RoomClient Client { get; }
    public IDialogs Dialogs { get; }
    public ChatViewModel Chat { get; }
    public LibraryViewModel Library { get; }
    public CombatViewModel Combat { get; }
    public SoundViewModel Sound { get; }
    public string ShareAddress { get; }
    public string MyId => Client.ParticipantId;
    public ObservableCollection<ParticipantViewModel> Participants { get; } = [];
    public ObservableCollection<object> Tabs { get; }

    public bool IsModerated
    {
        get => Info.IsModerated;
        set => _ = TryAsync(c => c.SendAsync("SetModerated", value));
    }

    /// <summary>Executa uma ação na mesa e mostra o erro, se houver. Devolve se deu certo.</summary>
    public async Task<bool> TryAsync(Func<RoomClient, Task> action)
    {
        try
        {
            Error = "";
            await action(Client);
            return true;
        }
        catch (Exception error)
        {
            ShowError(RoomClient.Describe(error));
            return false;
        }
    }

    public void ShowError(string message) => Error = message;

    /// <summary>
    /// Guarda uma mudança de ficha na hora e a envia em seguida, agrupando a digitação. Ela só sai
    /// da fila quando a mesa confirma, então não se perde se a aba fechar ou a conexão cair.
    /// </summary>
    public async void QueueField(SheetFieldChange change)
    {
        _unsentFields[(change.ItemId, change.Key)] = change;
        Library.ApplyField(change);
        if (_isSendScheduled)
            return;

        _isSendScheduled = true;
        await Task.Delay(FieldSendInterval);
        _isSendScheduled = false;
        await FlushFieldsAsync();
    }

    public async Task FlushFieldsAsync()
    {
        foreach (var change in _unsentFields.Values.ToList())
        {
            // Enquanto os anteriores eram enviados, este campo pode ter mudado de novo e já ter ido.
            if (!IsUnsent(change))
                continue;
            try
            {
                await Client.SendAsync("SetSheetField", change);
                Forget(change);
            }
            catch (RoomException error) when (error.Code != ErrorCodes.NotJoined)
            {
                // A mesa recusou, e insistir não mudaria a resposta.
                Forget(change);
                ShowError(error.Message);
            }
            catch (Exception error)
            {
                // Sem conexão: continua na fila e vai de novo quando a mesa voltar.
                if (!IsReconnecting)
                    ShowError(RoomClient.Describe(error));
                return;
            }
        }
    }

    private bool IsUnsent(SheetFieldChange change) =>
        ReferenceEquals(_unsentFields.GetValueOrDefault((change.ItemId, change.Key)), change);

    private void Forget(SheetFieldChange change)
    {
        if (IsUnsent(change))
            _unsentFields.Remove((change.ItemId, change.Key));
    }

    public void OpenSheet(LibraryItem item)
    {
        var sheet = Tabs.OfType<SheetViewModel>().FirstOrDefault(s => s.Item.Id == item.Id);
        if (sheet is null)
        {
            sheet = new SheetViewModel(this, item);
            Tabs.Add(sheet);
        }
        SelectedTab = sheet;
    }

    public void CloseSheet(SheetViewModel sheet)
    {
        if (SelectedTab == sheet)
            SelectedTab = Tabs[0];
        Tabs.Remove(sheet);
    }

    public async ValueTask DisposeAsync()
    {
        // O tempo é curto porque, se a conexão já caiu, não há para quem mandar.
        await Task.WhenAny(FlushFieldsAsync(), Task.Delay(TimeSpan.FromSeconds(2)));
        Sound.Dispose();
        await Client.DisposeAsync();
        if (_host is not null)
            await _host.DisposeAsync();
    }

    private void ApplySnapshot(RoomSnapshot snapshot)
    {
        Info = snapshot.Room;
        ApplyParticipants(snapshot.Participants);
        Chat.Reset(snapshot.Messages);
        ApplyLibrary(snapshot.Library);
        foreach (var sheet in Tabs.OfType<SheetViewModel>())
            sheet.ReceiveAllFields();
        Combat.Apply(snapshot.Combat);
        Sound.ApplyTracks(snapshot.Tracks);
        Sound.ApplyMusic(snapshot.Music);
        _ = FlushFieldsAsync();
    }

    private void ApplyParticipants(IReadOnlyList<Participant> participants)
    {
        Participants.Sync(participants, p => p.Model.Id, p => p.Id,
            p => new ParticipantViewModel(this, p), (item, model) => item.Model = model);
        foreach (var participant in Participants)
            participant.RefreshPermissions();
    }

    private void ApplyLibrary(IReadOnlyList<LibraryItem> items)
    {
        Library.Apply(items);
        // A lista vem da mesa e pode ser mais antiga do que o que acabou de ser digitado aqui.
        foreach (var change in _unsentFields.Values)
            Library.ApplyField(change);
        foreach (var sheet in Tabs.OfType<SheetViewModel>().ToList())
        {
            if (Library.Find(sheet.Item.Id) is { } item)
                sheet.Update(item);
            else
                CloseSheet(sheet);
        }
    }

    private void ApplyField(SheetFieldChange change)
    {
        // O valor digitado aqui ainda vai chegar à mesa e prevalecer; aceitar este piscaria na tela.
        if (_unsentFields.ContainsKey((change.ItemId, change.Key)))
            return;
        Library.ApplyField(change);
        Tabs.OfType<SheetViewModel>().FirstOrDefault(s => s.Item.Id == change.ItemId)?.ReceiveField(change);
    }

    [RelayCommand]
    private void DismissError() => Error = "";

    [RelayCommand]
    private void Leave()
    {
        if (!IsMaster || Dialogs.Confirm("Fechar a mesa? Todos os jogadores serão desconectados. O que foi feito fica salvo."))
            Ended?.Invoke(null);
    }
}
