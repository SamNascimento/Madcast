namespace Madcast.Core.Rooms;

public enum ParticipantRole { Spectator, Player, Master }

public sealed record StatusBar(string Name, int Current, int Max);

public sealed record Participant
{
    public required string Id { get; init; }
    public required string Nick { get; init; }
    public ParticipantRole Role { get; init; } = ParticipantRole.Player;

    /// <summary>Permite falar mesmo com o chat moderado.</summary>
    public bool HasVoice { get; init; }
    public bool IsMuted { get; init; }
    public bool IsOnline { get; init; }
    public string StatusLine { get; init; } = "";
    public IReadOnlyList<StatusBar> Bars { get; init; } = DefaultBars;

    public bool IsMaster => Role == ParticipantRole.Master;

    public static IReadOnlyList<StatusBar> DefaultBars { get; } =
        [new("Vida", 10, 10), new("Energia", 10, 10)];
}

public sealed record RoomInfo
{
    public required string Name { get; init; }
    public string System { get; init; } = "";
    public string Welcome { get; init; } = "";
    public bool IsModerated { get; init; }
}
