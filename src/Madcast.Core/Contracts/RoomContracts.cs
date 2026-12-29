using Madcast.Core.Chat;
using Madcast.Core.Combat;
using Madcast.Core.Rooms;
using Madcast.Core.Sheets;

namespace Madcast.Core.Contracts;

public static class RoomProtocol
{
    /// <summary>Aumente ao quebrar a compatibilidade entre app e servidor.</summary>
    public const int Version = 1;

    public const int DefaultPort = 7777;
    public const string HubPath = "/room";
    public const string AudioPath = "/audio";
    public const string SessionHeader = "X-Madcast-Session";
    public const long MaxAudioBytes = 100 * 1024 * 1024;

    public static IReadOnlyList<string> AudioExtensions { get; } = [".mp3", ".wav", ".m4a"];
}

/// <summary>Nomes dos eventos enviados do servidor para o app.</summary>
public static class RoomEvents
{
    public const string Snapshot = nameof(Snapshot);
    public const string RoomChanged = nameof(RoomChanged);
    public const string ChatReceived = nameof(ChatReceived);
    public const string ParticipantsChanged = nameof(ParticipantsChanged);
    public const string LibraryChanged = nameof(LibraryChanged);
    public const string SheetFieldChanged = nameof(SheetFieldChanged);
    public const string CombatChanged = nameof(CombatChanged);
    public const string TracksChanged = nameof(TracksChanged);
    public const string MusicChanged = nameof(MusicChanged);
    public const string SfxPlayed = nameof(SfxPlayed);

    /// <summary>A participação acabou por decisão do mestre. Traz o motivo, e o app não tenta voltar.</summary>
    public const string SessionEnded = nameof(SessionEnded);
}

/// <param name="Identity">Exclusiva desta mesa; veja <see cref="RoomKey.DeriveIdentity"/>.</param>
/// <param name="MasterKey">Chave que só o app que abriu a mesa conhece.</param>
public sealed record JoinRequest(int Protocol, string Nick, string Password, string Identity, string? MasterKey);

/// <param name="SessionToken">Autoriza baixar e enviar áudio por HTTP.</param>
public sealed record JoinResult(string ParticipantId, string SessionToken);

public sealed record RoomSnapshot(
    RoomInfo Room,
    IReadOnlyList<Participant> Participants,
    IReadOnlyList<ChatMessage> Messages,
    IReadOnlyList<LibraryItem> Library,
    CombatState Combat,
    IReadOnlyList<AudioTrack> Tracks,
    MusicState Music);

/// <summary>Personagem do mestre no chat: ele mesmo, o narrador ou um NPC.</summary>
public enum PersonaKind { Self, Narrator, Npc }

public sealed record Persona(PersonaKind Kind, string NpcName = "")
{
    public static Persona Self { get; } = new(PersonaKind.Self);
}

/// <summary>Edição de uma barra. Só leva o que a pessoa mudou, para não desfazer mudanças de outros.</summary>
/// <param name="PreviousName">Nome antes da edição; nulo em barra nova.</param>
/// <param name="Current">Nulo mantém o valor que a barra tiver no servidor.</param>
public sealed record BarEdit(string? PreviousName, string Name, int? Current, int Max);

public sealed record SheetFieldChange(string ItemId, string Key, string Value);

public sealed record NewLibraryItem(LibraryItemKind Kind, string Name, string? ParentId, string? TemplateId);

public enum AudioKind { Music, Sfx }

/// <param name="DurationSeconds">Medida pelo app do mestre no envio; o servidor não decodifica áudio.</param>
public sealed record AudioTrack(
    string Id, string Name, AudioKind Kind, string FileHash, string Extension, double DurationSeconds);

/// <param name="PlaybackId">Muda a cada play, pausa ou parada; distingue comandos atrasados.</param>
/// <param name="PositionSeconds">
/// Posição no momento do envio. Mandar a posição, e não o horário de início, evita depender
/// de relógios sincronizados entre os computadores.
/// </param>
public sealed record MusicState(
    string PlaybackId, AudioTrack? Track, bool IsPlaying, double PositionSeconds, bool Loop, double Volume)
{
    public static MusicState Stopped { get; } = new("", null, false, 0, true, 0.7);
}
