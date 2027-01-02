using System.Security.Cryptography;
using System.Text;
using Madfire.Core.Chat;
using Madfire.Core.Combat;
using Madfire.Core.Contracts;
using Madfire.Core.Rooms;
using Madfire.Core.Sheets;

namespace Madfire.Server;

// Permissões, visibilidade, validação e envio. Tudo aqui pressupõe o lock já adquirido.
public sealed partial class RoomService
{
    private IEnumerable<Session> ActiveSessions => _sessions.Values.Where(s => !s.IsEnding);

    private Participant RequireParticipant(string connectionId) =>
        _sessions.TryGetValue(connectionId, out var session) && !session.IsEnding
            ? _participants[session.ParticipantId]
            : throw new RoomException(ErrorCodes.NotJoined, "Entre na mesa primeiro.");

    private void RequireMaster(string connectionId) => RequireMaster(RequireParticipant(connectionId));

    private static void RequireMaster(Participant participant)
    {
        if (!participant.IsMaster)
            throw Forbidden("Só o mestre pode fazer isso.");
    }

    private Participant RequireSelfOrMaster(string connectionId, string participantId)
    {
        var author = RequireParticipant(connectionId);
        if (author.Id != participantId)
            RequireMaster(author);
        return FindParticipant(participantId);
    }

    private void RequireCanSpeak(Participant author)
    {
        if (author.IsMaster)
            return;
        if (author.IsMuted)
            throw Forbidden("O mestre silenciou você.");
        if (_room.IsModerated && !author.HasVoice)
            throw Forbidden("O chat está moderado e você está sem voz.");
    }

    private LibraryItem RequireEditable(string connectionId, string itemId)
    {
        var author = RequireParticipant(connectionId);
        var item = FindItem(itemId);
        // Para quem não enxerga o item, a resposta é a mesma de um item inexistente.
        if (!CanSee(author, item))
            throw ItemNotFound();
        if (!author.IsMaster && item.OwnerId != author.Id)
            throw Forbidden("Só o dono ou o mestre pode alterar esse item.");
        return item;
    }

    private void RequireFolder(Participant author, string? folderId)
    {
        if (folderId is null)
            return;
        if (!_library.TryGetValue(folderId, out var folder)
            || folder.Kind != LibraryItemKind.Folder
            || !CanSee(author, folder))
            throw new RoomException(ErrorCodes.NotFound, "Essa pasta não existe mais.");
    }

    private static SheetField RequireField(LibraryItem item, string key) =>
        SheetTemplates.Find(item.TemplateId)?.FindField(key) ?? throw Invalid("Campo de ficha desconhecido.");

    private bool CanSee(Participant viewer, LibraryItem item)
    {
        if (viewer.IsMaster || item.OwnerId == viewer.Id)
            return true;

        return IsVisibleToEveryone(item);
    }

    private bool IsVisibleToEveryone(LibraryItem item)
    {
        // Um item público dentro de uma pasta escondida continua escondido.
        for (var current = item; ;)
        {
            if (!current.IsPublic)
                return false;
            if (current.ParentId is null || !_library.TryGetValue(current.ParentId, out var parent))
                return true;
            current = parent;
        }
    }

    private Participant FindParticipant(string id) =>
        _participants.GetValueOrDefault(id)
        ?? throw new RoomException(ErrorCodes.NotFound, "Esse participante não existe mais.");

    private Participant FindNonMaster(string id)
    {
        var participant = FindParticipant(id);
        return participant.IsMaster ? throw Invalid("Essa ação não vale para o mestre.") : participant;
    }

    private LibraryItem FindItem(string id) => _library.GetValueOrDefault(id) ?? throw ItemNotFound();

    private AudioTrack FindTrack(string id) =>
        _tracks.FirstOrDefault(t => t.Id == id)
        ?? throw new RoomException(ErrorCodes.NotFound, "Esse áudio não existe mais.");

    private List<LibraryItem> WithDescendants(string itemId)
    {
        var result = new List<LibraryItem> { FindItem(itemId) };
        for (var i = 0; i < result.Count; i++)
        {
            var parentId = result[i].Id;
            result.AddRange(_library.Values.Where(item => item.ParentId == parentId));
        }
        return result;
    }

    private List<string> MasterIds() =>
        _participants.Values.Where(p => p.IsMaster).Select(p => p.Id).ToList();

    // ---------- Envio ----------

    private RoomSnapshot SnapshotFor(Participant viewer) => new(
        _room,
        ParticipantList(),
        store.LoadRecentMessages(HistoryScan).Where(m => m.IsVisibleTo(viewer.Id)).TakeLast(HistorySize).ToList(),
        LibraryFor(viewer),
        CombatFor(viewer),
        viewer.IsMaster ? [.. _tracks] : [],
        CurrentMusic());

    private List<Participant> ParticipantList() =>
        [.. _participants.Values.OrderByDescending(p => p.Role).ThenBy(p => p.Nick, StringComparer.CurrentCultureIgnoreCase)];

    private List<LibraryItem> LibraryFor(Participant viewer) =>
        [.. _library.Values.Where(item => CanSee(viewer, item))];

    private CombatState CombatFor(Participant viewer) =>
        viewer.IsMaster ? _combat.State : _combat.State.ForPlayers();

    private void Broadcast(string eventName, Func<Participant, object> payloadFor)
    {
        foreach (var session in ActiveSessions)
            session.Channel.Post(eventName, payloadFor(_participants[session.ParticipantId]));
    }

    private void BroadcastParticipants()
    {
        var list = ParticipantList();
        Broadcast(RoomEvents.ParticipantsChanged, _ => list);
    }

    private void BroadcastLibrary() => Broadcast(RoomEvents.LibraryChanged, LibraryFor);

    private void BroadcastTracks()
    {
        foreach (var session in ActiveSessions.Where(s => _participants[s.ParticipantId].IsMaster))
            session.Channel.Post(RoomEvents.TracksChanged, _tracks.ToList());
    }

    private ChatMessage NewMessage(ChatKind kind, string author, string text) =>
        new() { Kind = kind, SentAt = clock.GetUtcNow(), Author = author, Text = text };

    private void AddSystemMessage(string text, IReadOnlyList<string>? audience = null) =>
        AddMessage(NewMessage(ChatKind.System, "", text) with { Audience = audience });

    private void AddMessage(ChatMessage message)
    {
        var saved = store.AddMessage(message);
        foreach (var session in ActiveSessions.Where(s => saved.IsVisibleTo(s.ParticipantId)))
            session.Channel.Post(RoomEvents.ChatReceived, saved);
    }

    // ---------- Gravação e validação ----------

    private void SaveParticipant(Participant participant)
    {
        _participants[participant.Id] = participant;
        store.Save(ParticipantKind, participant.Id, participant);
    }

    private void UpdateParticipant(Participant participant)
    {
        SaveParticipant(participant);
        BroadcastParticipants();
    }

    private void SaveItem(LibraryItem item)
    {
        _library[item.Id] = item;
        store.Save(LibraryKind, item.Id, item);
    }

    private static CombatActor CleanActor(CombatActor actor)
    {
        if (!Enum.IsDefined(actor.Disposition) || !Enum.IsDefined(actor.Visibility))
            throw Invalid("Dados do ator inválidos.");
        return actor with
        {
            Name = CleanName(actor.Name, "nome do ator"),
            Bonus = Math.Clamp(actor.Bonus, -999, 999),
            Initiative = actor.Initiative is { } value ? Math.Clamp(value, -999, 999) : null,
            Notes = Limit(actor.Notes, 500),
        };
    }

    private static StatusBar CleanBar(StatusBar bar)
    {
        var max = Math.Clamp(bar.Max, 1, 999_999);
        return new StatusBar(CleanName(bar.Name, "nome da barra"), Math.Clamp(bar.Current, 0, max), max);
    }

    private static double CleanVolume(double volume) => double.IsFinite(volume) ? Math.Clamp(volume, 0, 1) : 0;

    private static string CleanName(string? name, string what)
    {
        var clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length == 0)
            throw Invalid($"Preencha: {what}.");
        if (clean.Length > MaxNameLength)
            throw Invalid($"Texto longo demais em: {what} (máximo de {MaxNameLength} caracteres).");
        return clean;
    }

    private static string Limit(string? text, int length)
    {
        text = (text ?? "").Trim();
        return text.Length <= length ? text : text[..length];
    }

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    private static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// O mesmo computador gera ids diferentes como mestre e como jogador, para dar para testar
    /// a mesa sozinho.
    /// </summary>
    private static string DeriveParticipantId(string identity, bool isMaster)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes((isMaster ? "master:" : "player:") + identity));
        return Convert.ToHexString(hash)[..32];
    }

    // Comparação em tempo constante, para o tempo de resposta não dar pistas da senha.
    private static bool SecretEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));

    private static RoomException Invalid(string message) => new(ErrorCodes.InvalidInput, message);
    private static RoomException Forbidden(string message) => new(ErrorCodes.Forbidden, message);
    private static RoomException ItemNotFound() => new(ErrorCodes.NotFound, "Esse item não existe mais.");
}
