using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madfire.Core.Chat;
using Madfire.Core.Contracts;

namespace Madfire.App.ViewModels;

public sealed partial class ChatViewModel(RoomViewModel room) : ObservableObject
{
    private const int MaxVisibleMessages = 500;

    private readonly List<string> _sent = [];
    private int _sentIndex;
    private string _draft = "";

    [ObservableProperty] private string _input = "";
    [ObservableProperty] private string _npcName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNpc))]
    private int _personaIndex;

    public RoomViewModel Room => room;
    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];
    public IReadOnlyList<string> Personas { get; } = ["Eu", "Narrador", "NPC"];
    public IReadOnlyList<int> Dice { get; } = [4, 6, 8, 10, 12, 20, 100];
    public bool IsNpc => PersonaIndex == (int)PersonaKind.Npc;

    public void Reset(IEnumerable<ChatMessage> messages)
    {
        Messages.Clear();
        foreach (var message in messages)
            Messages.Add(new ChatMessageViewModel(message));
    }

    public void Add(ChatMessage message)
    {
        if (Messages.Count >= MaxVisibleMessages)
            Messages.RemoveAt(0);
        Messages.Add(new ChatMessageViewModel(message));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Send()
    {
        var text = Input.Trim();
        if (text.Length == 0)
            return;

        var persona = new Persona(room.IsMaster ? (PersonaKind)PersonaIndex : PersonaKind.Self, NpcName);
        Input = "";
        _sent.Add(text);
        _sentIndex = _sent.Count;
        _draft = "";

        // Se a mesa recusar, devolve o texto para a pessoa corrigir em vez de digitar de novo.
        if (!await room.TryAsync(client => client.SendAsync("SendChat", text, persona)) && Input.Length == 0)
            Input = text;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RollDie(int sides) =>
        room.TryAsync(client => client.SendAsync("SendChat", $"/r 1d{sides}", Persona.Self));

    /// <summary>Navega pelo que já foi enviado, como em um terminal.</summary>
    public void RecallSent(int step)
    {
        var target = Math.Clamp(_sentIndex + step, 0, _sent.Count);
        if (target == _sentIndex)
            return;

        // O fim da lista é o que a pessoa estava escrevendo, que ainda não foi enviado.
        if (_sentIndex == _sent.Count)
            _draft = Input;
        _sentIndex = target;
        Input = target == _sent.Count ? _draft : _sent[target];
    }
}
