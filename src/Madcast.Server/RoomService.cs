using System.Security.Cryptography;
using System.Text;
using Madcast.Core.Chat;
using Madcast.Core.Combat;
using Madcast.Core.Contracts;
using Madcast.Core.Dice;
using Madcast.Core.Rooms;
using Madcast.Core.Sheets;

namespace Madcast.Server;

/// <summary>
/// Estado e permissões de uma mesa aberta. Toda decisão de "quem pode" e "quem vê" fica aqui:
/// o app esconde botões por conveniência, mas não é confiável para isso.
/// </summary>
public sealed partial class RoomService(
    RoomStore store, string password, string masterKey, IDiceRoller roller, TimeProvider clock)
{
    private const int HistorySize = 200;
    private const int HistoryScan = 1000;
    private const int MaxMessageLength = 2000;
    private const int MaxNameLength = 80;
    private const int MaxFieldLength = 20_000;
    private const int MaxBars = 6;

    private const string RoomKind = "room";
    private const string ParticipantKind = "participant";
    private const string LibraryKind = "library";
    private const string CombatKind = "combat";
    private const string TrackKind = "track";
    private const string SingletonId = "current";

    /// <param name="IsEnding">
    /// A despedida já saiu e a conexão está para fechar: não recebe nem faz mais nada.
    /// </param>
    private sealed record Session(string ParticipantId, string Token, IClientChannel Channel, bool IsEnding = false);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Session> _sessions = [];
    private readonly Dictionary<string, Participant> _participants =
        store.LoadAll<Participant>(ParticipantKind).ToDictionary(p => p.Id, p => p with { IsOnline = false });
    private readonly Dictionary<string, LibraryItem> _library =
        store.LoadAll<LibraryItem>(LibraryKind).ToDictionary(i => i.Id);
    private readonly List<AudioTrack> _tracks = [.. store.LoadAll<AudioTrack>(TrackKind)];
    private readonly CombatTracker _combat = new(store.LoadAll<CombatState>(CombatKind).FirstOrDefault());

    private RoomInfo _room = store.LoadAll<RoomInfo>(RoomKind).FirstOrDefault() ?? new RoomInfo { Name = "Mesa" };
    private MusicState _music = MusicState.Stopped;
    private DateTimeOffset _musicSince;

    // ---------- Entrada e saída ----------

    public JoinResult Join(string connectionId, JoinRequest request, IClientChannel channel)
    {
        if (request.Protocol != RoomProtocol.Version)
            throw new RoomException(ErrorCodes.ProtocolMismatch, "A versão do Madcast é diferente da usada pelo mestre.");
        if (request.Identity is not { Length: 64 } || !request.Identity.All(char.IsAsciiHexDigitUpper))
            throw Invalid("Identificação do aplicativo inválida.");

        var isMaster = request.MasterKey is not null;
        if (isMaster && !SecretEquals(request.MasterKey!, masterKey))
            throw Forbidden("Chave de mestre inválida.");
        if (!isMaster && !IsPasswordCorrect(request.Password))
            throw new RoomException(ErrorCodes.WrongPassword, "Senha da mesa incorreta.");

        var nick = CleanName(request.Nick, "nick");
        if (nick.Contains('"'))
            throw Invalid("O nick não pode ter aspas.");
        var id = DeriveParticipantId(request.Identity, isMaster);

        lock (_gate)
        {
            if (_participants.Values.Any(p => p.Id != id && p.IsOnline && SameName(p.Nick, nick)))
                throw new RoomException(ErrorCodes.NickInUse, "Já tem alguém na mesa com esse nick.");

            var wasOnline = _participants.TryGetValue(id, out var known) && known.IsOnline;
            var participant = (known ?? new Participant { Id = id, Nick = nick }) with { Nick = nick, IsOnline = true };
            if (isMaster)
                participant = participant with { Role = ParticipantRole.Master };
            SaveParticipant(participant);

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _sessions[connectionId] = new Session(id, token, channel);

            // A foto da mesa sai pelo mesmo canal dos eventos, então nada chega antes dela.
            channel.Post(RoomEvents.Snapshot, SnapshotFor(participant));
            BroadcastParticipants();
            if (!wasOnline)
                AddSystemMessage($"{nick} entrou na mesa.");
            return new JoinResult(id, token);
        }
    }

    public bool IsPasswordCorrect(string? attempt) => SecretEquals(attempt ?? "", password);

    public void Leave(string connectionId)
    {
        lock (_gate)
        {
            if (!_sessions.Remove(connectionId, out var session))
                return;
            if (_sessions.Values.Any(s => s.ParticipantId == session.ParticipantId))
                return;

            var participant = _participants[session.ParticipantId] with { IsOnline = false };
            SaveParticipant(participant);
            BroadcastParticipants();
            AddSystemMessage($"{participant.Nick} saiu da mesa.");
        }
    }

    public bool IsValidSession(string token, bool requireMaster)
    {
        lock (_gate)
        {
            var session = ActiveSessions.FirstOrDefault(s => SecretEquals(s.Token, token));
            return session is not null && (!requireMaster || _participants[session.ParticipantId].IsMaster);
        }
    }

    // ---------- Mesa e participantes ----------

    public void SetModerated(string connectionId, bool isModerated)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            _room = _room with { IsModerated = isModerated };
            store.Save(RoomKind, SingletonId, _room);
            Broadcast(RoomEvents.RoomChanged, _ => _room);
            AddSystemMessage(isModerated
                ? "O chat está moderado: só fala quem tem voz."
                : "O chat foi liberado para todos.");
        }
    }

    public void SetRole(string connectionId, string participantId, ParticipantRole role)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            if (role is not (ParticipantRole.Player or ParticipantRole.Spectator))
                throw Invalid("Papel inválido.");
            UpdateParticipant(FindNonMaster(participantId) with { Role = role });
        }
    }

    public void SetVoice(string connectionId, string participantId, bool hasVoice)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            UpdateParticipant(FindNonMaster(participantId) with { HasVoice = hasVoice });
        }
    }

    public void SetMuted(string connectionId, string participantId, bool isMuted)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            UpdateParticipant(FindNonMaster(participantId) with { IsMuted = isMuted });
        }
    }

    public void Kick(string connectionId, string participantId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            FindNonMaster(participantId);
            EndSessions(s => s.ParticipantId == participantId, "Você foi removido da mesa pelo mestre.");
        }
    }

    /// <summary>Avisa todos de que a mesa vai fechar, para os apps não tentarem reconectar.</summary>
    public void EndAllSessions()
    {
        lock (_gate)
            EndSessions(_ => true, "O mestre encerrou a mesa.");
    }

    public bool HasSessions
    {
        get
        {
            lock (_gate)
                return _sessions.Count > 0;
        }
    }

    private void EndSessions(Func<Session, bool> predicate, string reason)
    {
        foreach (var (connectionId, session) in _sessions.Where(s => !s.Value.IsEnding && predicate(s.Value)).ToList())
        {
            // Continua na lista até a conexão cair, para a saída ser anunciada uma vez só.
            _sessions[connectionId] = session with { IsEnding = true };
            session.Channel.Post(RoomEvents.SessionEnded, reason);
            session.Channel.Close();
        }
    }

    public void EditBars(string connectionId, string participantId, IReadOnlyList<BarEdit> edits)
    {
        lock (_gate)
        {
            var target = RequireSelfOrMaster(connectionId, participantId);
            if (edits is null || edits.Count > MaxBars)
                throw Invalid($"Use no máximo {MaxBars} barras.");

            var bars = edits.Select(edit =>
            {
                // O valor atual sai do servidor, não de quem editou: ele pode ter mudado nesse meio-tempo.
                var existing = target.Bars.FirstOrDefault(b => edit.PreviousName is not null && SameName(b.Name, edit.PreviousName));
                return CleanBar(new StatusBar(edit.Name, edit.Current ?? existing?.Current ?? edit.Max, edit.Max));
            }).ToList();

            // As barras são encontradas pelo nome, no chat e nos botões.
            if (bars.DistinctBy(b => b.Name.ToUpperInvariant()).Count() != bars.Count)
                throw Invalid("Cada barra precisa de um nome diferente.");
            UpdateParticipant(target with { Bars = bars });
        }
    }

    /// <summary>Soma ao valor atual da barra. Relativo para dois cliques simultâneos não se anularem.</summary>
    public void AdjustBar(string connectionId, string participantId, string barName, int amount)
    {
        lock (_gate)
        {
            var target = RequireSelfOrMaster(connectionId, participantId);
            var bar = FindBar(target, barName);
            ReplaceBar(target, bar, (long)bar.Current + amount);
        }
    }

    public void SetStatusLine(string connectionId, string participantId, string text)
    {
        lock (_gate)
        {
            var target = RequireSelfOrMaster(connectionId, participantId);
            UpdateParticipant(target with { StatusLine = Limit(text, 120) });
        }
    }

    // ---------- Chat ----------

    public void SendChat(string connectionId, string text, Persona? persona)
    {
        if (text is null || text.Length > MaxMessageLength)
            throw Invalid($"A mensagem pode ter até {MaxMessageLength} caracteres.");
        var command = ChatCommandParser.Parse(text);

        lock (_gate)
        {
            var author = RequireParticipant(connectionId);
            if (command is ChatCommand.Help)
            {
                _sessions[connectionId].Channel.Post(RoomEvents.ChatReceived, NewMessage(ChatKind.System, "", ChatCommandParser.HelpText));
                return;
            }

            if (command is ChatCommand.NextTurn)
            {
                NextTurn(connectionId);
                return;
            }

            RequireCanSpeak(author);
            Handle(author, command, persona ?? Persona.Self);
        }
    }

    private void Handle(Participant author, ChatCommand command, Persona persona)
    {
        switch (command)
        {
            case ChatCommand.Say say when persona.Kind == PersonaKind.Narrator:
                Handle(author, new ChatCommand.Narrate(say.Text), Persona.Self);
                break;
            case ChatCommand.Say say when persona.Kind == PersonaKind.Npc:
                Handle(author, new ChatCommand.SpeakAsNpc(persona.NpcName, say.Text), Persona.Self);
                break;
            case ChatCommand.Say say:
                AddMessage(NewMessage(ChatKind.Speech, author.Nick, say.Text));
                break;
            case ChatCommand.Act act:
                var actor = persona.Kind == PersonaKind.Npc && author.IsMaster
                    ? CleanName(persona.NpcName, "nome do NPC")
                    : author.Nick;
                AddMessage(NewMessage(ChatKind.Action, actor, act.Text));
                break;
            case ChatCommand.Narrate narrate:
                RequireMaster(author);
                AddMessage(NewMessage(ChatKind.Narration, author.Nick, narrate.Text));
                break;
            case ChatCommand.SpeakAsNpc npc:
                RequireMaster(author);
                AddMessage(NewMessage(ChatKind.Npc, CleanName(npc.Name, "nome do NPC"), npc.Text));
                break;
            case ChatCommand.Whisper whisper:
                var target = _participants.Values.FirstOrDefault(p => p.IsOnline && SameName(p.Nick, whisper.Nick))
                    ?? throw new RoomException(ErrorCodes.NotFound, $"Não achei \"{whisper.Nick}\" na mesa.");
                AddMessage(NewMessage(ChatKind.Whisper, author.Nick, whisper.Text) with
                {
                    WhisperTo = target.Nick,
                    Audience = [author.Id, target.Id],
                });
                break;
            case ChatCommand.Roll roll:
                AddRoll(author, roll.Expression, label: null, roll.IsSecret ? [author.Id, .. MasterIds()] : null);
                break;
            case ChatCommand.ChangeBar change:
                ChangeBar(author, change);
                break;
        }
    }

    private void ChangeBar(Participant author, ChatCommand.ChangeBar change)
    {
        var bar = FindBar(author, change.Bar);
        var updated = ReplaceBar(author, bar, change.IsRelative ? (long)bar.Current + change.Value : change.Value);
        AddSystemMessage($"{author.Nick}: {bar.Name} {bar.Current} → {updated.Current}/{updated.Max}");
    }

    private static StatusBar FindBar(Participant participant, string name) =>
        participant.Bars.FirstOrDefault(b => SameName(b.Name, name))
        ?? throw new RoomException(ErrorCodes.NotFound, $"Não há uma barra chamada \"{name}\".");

    private StatusBar ReplaceBar(Participant participant, StatusBar bar, long value)
    {
        var updated = bar with { Current = (int)Math.Clamp(value, 0, bar.Max) };
        UpdateParticipant(participant with { Bars = participant.Bars.Select(b => b == bar ? updated : b).ToList() });
        return updated;
    }

    private void AddRoll(Participant author, string expression, string? label, IReadOnlyList<string>? audience)
    {
        RollResult result;
        try
        {
            result = DiceExpression.Roll(expression, roller);
        }
        catch (DiceFormatException error)
        {
            throw new RoomException(ErrorCodes.InvalidRoll, error.Message);
        }

        if (label is not null)
            result = result with { Label = $"{label} {result.Label}".Trim() };
        AddMessage(NewMessage(ChatKind.Roll, author.Nick, "") with
        {
            Roll = result,
            Audience = audience?.Distinct().ToList(),
        });
    }

    // ---------- Biblioteca e fichas ----------

    public string CreateItem(string connectionId, NewLibraryItem request)
    {
        lock (_gate)
        {
            var author = RequireParticipant(connectionId);
            if (author.Role == ParticipantRole.Spectator)
                throw Forbidden("Espectadores não podem criar itens na biblioteca.");
            if (!author.IsMaster && request.Kind == LibraryItemKind.Folder)
                throw Forbidden("Só o mestre cria pastas.");
            if (!Enum.IsDefined(request.Kind))
                throw Invalid("Tipo de item inválido.");
            RequireFolder(author, request.ParentId);

            var templateId = request.Kind switch
            {
                LibraryItemKind.Note => SheetTemplates.NoteId,
                LibraryItemKind.Character => SheetTemplates.ForCharacters.FirstOrDefault(t => t.Id == request.TemplateId)?.Id
                    ?? throw Invalid("Modelo de ficha desconhecido."),
                _ => null,
            };
            var item = new LibraryItem
            {
                Id = NewId(),
                Kind = request.Kind,
                Name = CleanName(request.Name, "nome"),
                ParentId = request.ParentId,
                // Itens do mestre ficam sem dono, para ele poder entregá-los a um jogador depois.
                OwnerId = author.IsMaster ? null : author.Id,
                TemplateId = templateId,
            };
            SaveItem(item);
            BroadcastLibrary();
            return item.Id;
        }
    }

    public void RenameItem(string connectionId, string itemId, string name)
    {
        lock (_gate)
        {
            var item = RequireEditable(connectionId, itemId);
            SaveItem(item with { Name = CleanName(name, "nome") });
            BroadcastLibrary();
        }
    }

    public void SetItemPublic(string connectionId, string itemId, bool isPublic)
    {
        lock (_gate)
        {
            var item = RequireEditable(connectionId, itemId);
            SaveItem(item with { IsPublic = isPublic });
            BroadcastLibrary();
        }
    }

    public void SetItemOwner(string connectionId, string itemId, string? ownerId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            if (ownerId is not null && !_participants.ContainsKey(ownerId))
                throw new RoomException(ErrorCodes.NotFound, "Esse participante não existe mais.");
            SaveItem(FindItem(itemId) with { OwnerId = ownerId });
            BroadcastLibrary();
        }
    }

    public void MoveItem(string connectionId, string itemId, string? parentId)
    {
        lock (_gate)
        {
            var item = RequireEditable(connectionId, itemId);
            RequireFolder(RequireParticipant(connectionId), parentId);
            if (parentId is not null && WithDescendants(itemId).Any(i => i.Id == parentId))
                throw Invalid("Uma pasta não pode ir para dentro dela mesma.");
            SaveItem(item with { ParentId = parentId });
            BroadcastLibrary();
        }
    }

    public void DeleteItem(string connectionId, string itemId)
    {
        lock (_gate)
        {
            RequireEditable(connectionId, itemId);
            foreach (var item in WithDescendants(itemId))
            {
                _library.Remove(item.Id);
                store.Delete(LibraryKind, item.Id);
            }
            BroadcastLibrary();
        }
    }

    public void SetSheetField(string connectionId, SheetFieldChange change)
    {
        lock (_gate)
        {
            var item = RequireEditable(connectionId, change.ItemId);
            RequireField(item, change.Key);
            if (change.Value is null || change.Value.Length > MaxFieldLength)
                throw Invalid("O texto do campo é longo demais.");

            SaveItem(item with { Fields = new Dictionary<string, string>(item.Fields) { [change.Key] = change.Value } });

            // Quem digitou já tem o valor; devolvê-lo atrapalharia o cursor no meio da digitação.
            foreach (var (id, session) in _sessions)
            {
                if (id != connectionId && !session.IsEnding && CanSee(_participants[session.ParticipantId], item))
                    session.Channel.Post(RoomEvents.SheetFieldChanged, change);
            }
        }
    }

    public void RollSheetField(string connectionId, string itemId, string key)
    {
        lock (_gate)
        {
            var author = RequireParticipant(connectionId);
            var item = RequireEditable(connectionId, itemId);
            RequireCanSpeak(author);
            var field = RequireField(item, key);
            if (field.RollFormula is null)
                throw Invalid("Esse campo não tem rolagem.");

            // "atk1.bonus" e "roll1" usam o nome que o jogador deu, guardado em "atk1.name" e "roll1.name".
            var customName = item.Fields.GetValueOrDefault($"{key.Split('.')[0]}.name");
            var label = string.IsNullOrWhiteSpace(customName) ? field.Label : $"{field.Label} · {customName}";
            var formula = SheetFormula.Resolve(field.RollFormula, item.Fields);

            // O nome de um personagem escondido não pode vazar pela rolagem. Se é o mestre rolando,
            // o próprio teste já entregaria que ele existe, então vai só para quem conhece a ficha.
            if (IsVisibleToEveryone(item))
                AddRoll(author, formula, $"{item.Name}: {label}", audience: null);
            else if (author.IsMaster)
                AddRoll(author, formula, $"{item.Name}: {label}", [.. MasterIds(), .. item.OwnerId is null ? [] : new[] { item.OwnerId }]);
            else
                AddRoll(author, formula, label, audience: null);
        }
    }

    // ---------- Combate ----------

    public void AddActor(string connectionId, CombatActor actor) =>
        ChangeCombat(connectionId, () => _combat.Add(CleanActor(actor) with { Id = NewId(), Effects = [] }));

    /// <summary>Coloca no combate os jogadores online que ainda não estão nele.</summary>
    public void AddAllPlayers(string connectionId) => ChangeCombat(connectionId, () =>
    {
        var players = _participants.Values.Where(p => p.IsOnline && p.Role == ParticipantRole.Player);
        foreach (var player in players.Where(p => !_combat.State.Actors.Any(a => SameName(a.Name, p.Nick))))
            _combat.Add(new CombatActor { Id = NewId(), Name = player.Nick, Disposition = Disposition.Friend });
    });

    public void UpdateActor(string connectionId, CombatActor actor) =>
        ChangeCombat(connectionId, () => _combat.Update(CleanActor(actor)));

    public void RemoveActor(string connectionId, string actorId) => ChangeCombat(connectionId, () =>
    {
        if (_combat.Remove(actorId) is { } turn)
            AnnounceTurn(turn);
    });

    public void RollInitiatives(string connectionId) => ChangeCombat(connectionId, () =>
    {
        foreach (var id in _combat.State.Actors.Select(a => a.Id).ToList())
        {
            var actor = _combat.RollInitiative(id, roller);
            AddSystemMessage($"Iniciativa de {actor.Name}: {actor.Initiative}", AudienceFor(actor));
        }
    });

    public void NextTurn(string connectionId) =>
        ChangeCombat(connectionId, () => AnnounceTurn(_combat.NextTurn()));

    public void ClearCombat(string connectionId) => ChangeCombat(connectionId, _combat.Clear);

    public void AddEffect(string connectionId, string actorId, string name, int rounds) =>
        ChangeCombat(connectionId, () =>
        {
            if (rounds is < 1 or > 999)
                throw Invalid("A duração deve ficar entre 1 e 999 rodadas.");
            _combat.AddEffect(actorId, new CombatEffect(NewId(), CleanName(name, "efeito"), rounds));
        });

    public void RemoveEffect(string connectionId, string actorId, string effectId) =>
        ChangeCombat(connectionId, () => _combat.RemoveEffect(actorId, effectId));

    private void ChangeCombat(string connectionId, Action change)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            change();
            store.Save(CombatKind, SingletonId, _combat.State);
            Broadcast(RoomEvents.CombatChanged, CombatFor);
        }
    }

    private void AnnounceTurn(TurnStarted turn)
    {
        AddSystemMessage($"Rodada {turn.Round} — turno de {turn.Actor.Name}", AudienceFor(turn.Actor));
        var effectAudience = turn.Actor.Visibility == ActorVisibility.Public ? null : MasterIds();
        foreach (var effect in turn.ExpiredEffects)
            AddSystemMessage($"O efeito {effect.Name} de {turn.Actor.Name} acabou.", effectAudience);
    }

    private IReadOnlyList<string>? AudienceFor(CombatActor actor) =>
        actor.Visibility == ActorVisibility.Private ? MasterIds() : null;

    // ---------- Som ----------

    public AudioTrack AddTrack(string name, AudioKind kind, string fileHash, string extension, double durationSeconds)
    {
        lock (_gate)
        {
            var duration = double.IsFinite(durationSeconds) ? Math.Max(durationSeconds, 0) : 0;
            var track = new AudioTrack(NewId(), CleanName(name, "nome do áudio"), kind, fileHash, extension, duration);
            _tracks.Add(track);
            store.Save(TrackKind, track.Id, track);
            BroadcastTracks();
            return track;
        }
    }

    public void RemoveTrack(string connectionId, string trackId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            var track = FindTrack(trackId);
            if (_music.Track?.Id == trackId)
                SetMusic(isPlaying: false, track: null, position: 0);
            _tracks.Remove(track);
            store.Delete(TrackKind, trackId);
            BroadcastTracks();
        }
    }

    public string? FindAudioExtension(string fileHash)
    {
        lock (_gate)
            return _tracks.FirstOrDefault(t => t.FileHash == fileHash)?.Extension;
    }

    public void PlayMusic(string connectionId, string trackId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            SetMusic(isPlaying: true, FindTrack(trackId), position: 0);
        }
    }

    public void PauseMusic(string connectionId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            if (_music.IsPlaying)
                SetMusic(isPlaying: false, _music.Track, CurrentMusic().PositionSeconds);
        }
    }

    public void ResumeMusic(string connectionId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            if (!_music.IsPlaying && _music.Track is not null)
                SetMusic(isPlaying: true, _music.Track, _music.PositionSeconds);
        }
    }

    /// <param name="playbackId">
    /// Quando informado, só para se ainda for a mesma reprodução. O app do mestre usa isso ao
    /// chegar ao fim da música, para não derrubar outra que acabou de começar.
    /// </param>
    public void StopMusic(string connectionId, string? playbackId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            if (playbackId is null || playbackId == _music.PlaybackId)
                SetMusic(isPlaying: false, track: null, position: 0);
        }
    }

    public void SetMusicOptions(string connectionId, bool loop, double volume)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            _music = CurrentMusic() with { Loop = loop, Volume = CleanVolume(volume) };
            _musicSince = clock.GetUtcNow();
            Broadcast(RoomEvents.MusicChanged, _ => _music);
        }
    }

    public void PlaySfx(string connectionId, string trackId)
    {
        lock (_gate)
        {
            RequireMaster(connectionId);
            var track = FindTrack(trackId);
            Broadcast(RoomEvents.SfxPlayed, _ => track);
        }
    }

    private void SetMusic(bool isPlaying, AudioTrack? track, double position)
    {
        _music = _music with { PlaybackId = NewId(), Track = track, IsPlaying = isPlaying, PositionSeconds = position };
        _musicSince = clock.GetUtcNow();
        Broadcast(RoomEvents.MusicChanged, _ => _music);
    }

    private MusicState CurrentMusic()
    {
        if (!_music.IsPlaying)
            return _music;

        var position = _music.PositionSeconds + (clock.GetUtcNow() - _musicSince).TotalSeconds;
        // Em loop, conta só a volta atual: somadas, as voltas cairiam depois do fim da música
        // assim que o mestre desligasse a repetição.
        if (_music.Loop && _music.Track is { DurationSeconds: > 0 } track)
            position %= track.DurationSeconds;
        return _music with { PositionSeconds = position };
    }
}
