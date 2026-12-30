using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madcast.Core.Contracts;
using Madcast.Core.Rooms;

namespace Madcast.App.ViewModels;

public sealed partial class BarEditor : ObservableObject
{
    /// <summary>A barra como estava ao abrir o editor; nulo se foi adicionada agora.</summary>
    public StatusBar? Original { get; init; }

    public bool IsChanged => Original is null || Original != new StatusBar(Name, Current, Max);

    /// <summary>Só leva o valor atual se a pessoa mexeu nele; senão, vale o que estiver na mesa.</summary>
    public BarEdit ToEdit() => new(Original?.Name, Name, Current == Original?.Current ? null : Current, Max);

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private int _current;
    [ObservableProperty] private int _max;
}

public sealed partial class ParticipantViewModel(RoomViewModel room, Participant participant) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Nick), nameof(Bars), nameof(StatusLine), nameof(Badges), nameof(IsOnline),
        nameof(HasBars), nameof(CanEdit), nameof(CanModerate), nameof(VoiceAction), nameof(MuteAction), nameof(RoleAction))]
    private Participant _model = participant;

    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private string _statusEditor = "";

    private int _originalBarCount;
    private string _originalStatus = "";

    public ObservableCollection<BarEditor> BarEditors { get; } = [];

    public string Nick => Model.Nick;
    public bool IsOnline => Model.IsOnline;
    public string StatusLine => Model.StatusLine;
    public IReadOnlyList<StatusBar> Bars => Model.Bars;
    public bool HasBars => Model.Role == ParticipantRole.Player;
    public bool CanEdit => HasBars && (room.IsMaster || Model.Id == room.MyId);
    public bool CanModerate => room.IsMaster && !Model.IsMaster;
    public string VoiceAction => Model.HasVoice ? "Tirar voz" : "Dar voz";
    public string MuteAction => Model.IsMuted ? "Permitir falar" : "Silenciar";
    public string RoleAction => Model.Role == ParticipantRole.Player ? "Tornar espectador" : "Tornar jogador";

    public string Badges => string.Join(" · ", new[]
    {
        Model.Role switch
        {
            ParticipantRole.Master => "Mestre",
            ParticipantRole.Player => "Jogador",
            _ => "Espectador",
        },
        Model.HasVoice ? "com voz" : null,
        Model.IsMuted ? "silenciado" : null,
        Model.IsOnline ? null : "desconectado",
    }.Where(text => text is not null));

    /// <summary>Permissões dependem de quem está vendo, que só é conhecido depois de entrar.</summary>
    public void RefreshPermissions()
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanModerate));
    }

    [RelayCommand]
    private void BeginEdit()
    {
        BarEditors.Clear();
        foreach (var bar in Model.Bars)
            BarEditors.Add(new BarEditor { Original = bar, Name = bar.Name, Current = bar.Current, Max = bar.Max });
        _originalBarCount = Model.Bars.Count;
        StatusEditor = _originalStatus = Model.StatusLine;
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit() => IsEditing = false;

    [RelayCommand]
    private void AddBar()
    {
        // Os nomes precisam ser únicos, porque é por eles que a mesa encontra a barra.
        var name = Enumerable.Range(1, BarEditors.Count + 1)
            .Select(i => i == 1 ? "Nova barra" : $"Nova barra {i}")
            .First(n => BarEditors.All(b => b.Name != n));
        BarEditors.Add(new BarEditor { Name = name, Current = 10, Max = 10 });
    }

    [RelayCommand]
    private void RemoveBar(BarEditor bar) => BarEditors.Remove(bar);

    [RelayCommand]
    private async Task SaveEdit()
    {
        var barsChanged = BarEditors.Count != _originalBarCount || BarEditors.Any(b => b.IsChanged);
        var edits = BarEditors.Select(b => b.ToEdit()).ToList();
        var saved = await room.TryAsync(async client =>
        {
            if (barsChanged)
                await client.SendAsync("EditBars", Model.Id, edits);
            if (StatusEditor != _originalStatus)
                await client.SendAsync("SetStatusLine", Model.Id, StatusEditor);
        });
        if (saved)
            IsEditing = false;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Decrease(StatusBar bar) => ChangeBar(bar, -1);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Increase(StatusBar bar) => ChangeBar(bar, +1);

    private Task ChangeBar(StatusBar bar, int amount) =>
        room.TryAsync(client => client.SendAsync("AdjustBar", Model.Id, bar.Name, amount));

    [RelayCommand]
    private Task ToggleVoice() => room.TryAsync(c => c.SendAsync("SetVoice", Model.Id, !Model.HasVoice));

    [RelayCommand]
    private Task ToggleMuted() => room.TryAsync(c => c.SendAsync("SetMuted", Model.Id, !Model.IsMuted));

    [RelayCommand]
    private Task ToggleRole() => room.TryAsync(c => c.SendAsync("SetRole", Model.Id,
        Model.Role == ParticipantRole.Player ? ParticipantRole.Spectator : ParticipantRole.Player));

    [RelayCommand]
    private async Task Kick()
    {
        if (room.Dialogs.Confirm($"Remover {Nick} da mesa? Quem sai pode entrar de novo com a senha."))
            await room.TryAsync(c => c.SendAsync("Kick", Model.Id));
    }
}
