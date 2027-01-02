using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madfire.App.Services;
using Madfire.Core.Combat;

namespace Madfire.App.ViewModels;

public sealed partial class CombatActorViewModel(CombatViewModel combat, CombatActor actor) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Initiative), nameof(Bonus), nameof(Notes), nameof(DispositionIndex),
        nameof(VisibilityIndex), nameof(Effects),
        nameof(DispositionText), nameof(DispositionIcon))]
    private CombatActor _model = actor;

    [ObservableProperty] private bool _isCurrent;

    public bool IsMaster => combat.Room.IsMaster;
    public IReadOnlyList<CombatEffect> Effects => Model.Effects;
    public IReadOnlyList<string> Dispositions { get; } = ["Amigável", "Neutro", "Hostil"];
    public IReadOnlyList<string> Visibilities { get; } = ["Visível", "Protegido", "Oculto"];

    public string DispositionText => Dispositions[DispositionIndex];

    public string DispositionIcon => Model.Disposition switch
    {
        Disposition.Friend => "\uEB51",
        Disposition.Foe => "\uE7BA",
        _ => "\uE738",
    };

    public string Name
    {
        get => Model.Name;
        set => Change(Model with { Name = value });
    }

    /// <summary>Texto, e não número, para o campo poder ficar vazio antes da rolagem.</summary>
    public string Initiative
    {
        get => Model.Initiative?.ToString() ?? "";
        set => Change(Model with { Initiative = int.TryParse(value, out var number) ? number : null });
    }

    public string Bonus
    {
        get => Model.Bonus.ToString("+0;-0;0");
        set => Change(Model with { Bonus = int.TryParse(value, out var number) ? number : 0 });
    }

    public string Notes
    {
        get => Model.Notes;
        set => Change(Model with { Notes = value });
    }

    public int DispositionIndex
    {
        get => (int)Model.Disposition;
        set => ChangeIndex(value, Model with { Disposition = (Disposition)value });
    }

    public int VisibilityIndex
    {
        get => (int)Model.Visibility;
        set => ChangeIndex(value, Model with { Visibility = (ActorVisibility)value });
    }

    [RelayCommand]
    private async Task AddEffect()
    {
        var answer = combat.Room.Dialogs.Prompt(new PromptRequest($"Efeito em {Name}")
        {
            TextLabel = "Efeito ou condição",
            NumberLabel = "Duração em rodadas",
        });
        if (answer is not null)
            await combat.Send("AddEffect", Model.Id, answer.Text, answer.Number);
    }

    [RelayCommand]
    private Task RemoveEffect(CombatEffect effect) => combat.Send("RemoveEffect", Model.Id, effect.Id);

    [RelayCommand]
    private Task Remove() => combat.Send("RemoveActor", Model.Id);

    private void ChangeIndex(int index, CombatActor changed)
    {
        // O ComboBox manda -1 ao ser descarregado, o que não é uma escolha do usuário.
        if (index >= 0)
            Change(changed);
    }

    private async void Change(CombatActor changed)
    {
        // Sem esta comparação, a própria atualização da tela viraria um novo envio.
        if (!IsMaster || changed == Model)
            return;
        await combat.Send("UpdateActor", changed);
        // Recusado ou corrigido pelo servidor, o campo volta a mostrar o valor que vale.
        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class CombatViewModel(RoomViewModel room) : ObservableObject
{
    [ObservableProperty] private string _newActorName = "";
    [ObservableProperty] private string _roundText = "";
    [ObservableProperty] private bool _isEmpty = true;

    public RoomViewModel Room => room;
    public ObservableCollection<CombatActorViewModel> Actors { get; } = [];

    public void Apply(CombatState state)
    {
        Actors.Sync(state.Actors, a => a.Model.Id, a => a.Id,
            a => new CombatActorViewModel(this, a),
            (item, model) =>
            {
                item.Model = model;
                item.IsCurrent = model.Id == state.CurrentActorId;
            });
        RoundText = state.Round == 0 ? "Fora de combate" : $"Rodada {state.Round}";
        IsEmpty = state.Actors.Count == 0;
    }

    public Task<bool> Send(string method, params object?[] arguments) =>
        room.TryAsync(client => client.SendAsync(method, arguments));

    [RelayCommand]
    private async Task AddActor()
    {
        if (string.IsNullOrWhiteSpace(NewActorName))
            return;
        if (await Send("AddActor", new CombatActor { Id = "", Name = NewActorName, Disposition = Disposition.Foe }))
            NewActorName = "";
    }

    [RelayCommand] private Task AddAllPlayers() => Send("AddAllPlayers");
    [RelayCommand] private Task RollInitiatives() => Send("RollInitiatives");
    [RelayCommand] private Task NextTurn() => Send("NextTurn");

    [RelayCommand]
    private async Task Clear()
    {
        if (room.Dialogs.Confirm("Encerrar o combate e apagar a lista de atores?"))
            await Send("ClearCombat");
    }
}
