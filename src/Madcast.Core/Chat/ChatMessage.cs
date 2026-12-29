using Madcast.Core.Dice;

namespace Madcast.Core.Chat;

public enum ChatKind { Speech, Action, Narration, Npc, Whisper, Roll, System }

public sealed record ChatMessage
{
    public long Id { get; init; }
    public required ChatKind Kind { get; init; }
    public required DateTimeOffset SentAt { get; init; }

    /// <summary>Nome exibido: o nick de quem falou ou o NPC interpretado pelo mestre.</summary>
    public string Author { get; init; } = "";
    public string Text { get; init; } = "";
    public string? WhisperTo { get; init; }
    public RollResult? Roll { get; init; }

    /// <summary>Nulo quando todos podem ver; caso contrário, os ids de quem recebe.</summary>
    public IReadOnlyList<string>? Audience { get; init; }

    public bool IsVisibleTo(string participantId) => Audience is null || Audience.Contains(participantId);
}
