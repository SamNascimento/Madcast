using Madfire.Core.Chat;
using Madfire.Core.Combat;
using Madfire.Core.Contracts;
using Madfire.Core.Rooms;
using Madfire.Core.Sheets;
using Madfire.Server;

namespace Madfire.Tests;

public sealed class RoomServiceTests : IDisposable
{
    private const string Password = "senha";
    private const string MasterKey = "chave-do-mestre";

    private readonly TemporaryDirectory _directory = new();
    private readonly ManualClock _clock = new();
    private readonly RecordingChannel _master = new();
    private readonly RecordingChannel _ana = new();
    private readonly RecordingChannel _beto = new();
    private RoomStore _store;
    private RoomService _room;
    private readonly string _anaId;
    private readonly string _betoId;

    public RoomServiceTests()
    {
        (_store, _room) = Open();
        Join("m", "Mestre", _master, isMaster: true);
        _anaId = Join("a", "Ana", _ana).ParticipantId;
        _betoId = Join("b", "Beto", _beto).ParticipantId;
    }

    public void Dispose()
    {
        _store.Dispose();
        _directory.Dispose();
    }

    private (RoomStore, RoomService) Open()
    {
        var store = new RoomStore(Path.Combine(_directory.Path, "room.db"));
        return (store, new RoomService(store, Password, MasterKey, new FixedDice(4), _clock));
    }

    private JoinResult Join(string connection, string nick, IClientChannel channel, bool isMaster = false,
        string password = Password, string? secret = null) =>
        _room.Join(connection, new JoinRequest(RoomProtocol.Version, nick, password,
            IdentityOf(secret ?? $"segredo-do-computador-{nick}"), isMaster ? MasterKey : null), channel);

    private static string IdentityOf(string secret) => RoomKey.DeriveIdentity(secret, "chave da mesa"u8);

    private static void AssertFails(string code, Action action) =>
        Assert.Equal(code, Assert.Throws<RoomException>(action).Code);

    private static ChatMessage LastChat(RecordingChannel channel) => channel.Last<ChatMessage>(RoomEvents.ChatReceived);

    private static List<LibraryItem> Library(RecordingChannel channel) =>
        channel.Last<List<LibraryItem>>(RoomEvents.LibraryChanged);

    private string CreateSheet(string connection, string name = "Lia") =>
        _room.CreateItem(connection, new NewLibraryItem(LibraryItemKind.Character, name, null, "d20"));

    // ---------- Entrada ----------

    [Fact]
    public void Join_requires_the_password_and_a_valid_master_key()
    {
        AssertFails(ErrorCodes.WrongPassword, () => Join("x", "Caio", new RecordingChannel(), password: "errada"));
        AssertFails(ErrorCodes.Forbidden, () => _room.Join("x",
            new JoinRequest(RoomProtocol.Version, "Caio", Password, IdentityOf("x"), "chute"), new RecordingChannel()));
        AssertFails(ErrorCodes.ProtocolMismatch, () => _room.Join("x",
            new JoinRequest(99, "Caio", Password, IdentityOf("x"), null), new RecordingChannel()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("curta")]
    [InlineData("ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ")]
    public void Join_rejects_a_malformed_identity(string? identity) =>
        AssertFails(ErrorCodes.InvalidInput, () => _room.Join("x",
            new JoinRequest(RoomProtocol.Version, "Caio", Password, identity!, null), new RecordingChannel()));

    [Fact]
    public void Join_rejects_a_nick_already_online() =>
        AssertFails(ErrorCodes.NickInUse, () => Join("x", "ana", new RecordingChannel(), secret: "outro-computador-qualquer"));

    [Fact]
    public void Snapshot_is_the_first_event() =>
        Assert.All([_master, _ana, _beto], c => Assert.Equal(RoomEvents.Snapshot, c.Events[0].Event));

    [Fact]
    public void Same_computer_gets_different_identities_as_master_and_player()
    {
        var player = Join("x", "Solo", new RecordingChannel(), secret: "segredo-do-computador-Mestre");
        var participants = _master.Last<List<Participant>>(RoomEvents.ParticipantsChanged);
        Assert.Equal(ParticipantRole.Player, participants.Single(p => p.Id == player.ParticipantId).Role);
        Assert.Single(participants, p => p.IsMaster);
    }

    [Fact]
    public void Actions_require_joining_first() =>
        AssertFails(ErrorCodes.NotJoined, () => _room.SendChat("desconhecida", "oi", null));

    // ---------- Permissões ----------

    [Fact]
    public void Players_cannot_use_master_actions()
    {
        Action[] actions =
        [
            () => _room.SetModerated("a", true),
            () => _room.SetRole("a", _betoId, ParticipantRole.Spectator),
            () => _room.SetVoice("a", _anaId, true),
            () => _room.SetMuted("a", _betoId, true),
            () => _room.Kick("a", _betoId),
            () => _room.EditBars("a", _betoId, []),
            () => _room.AdjustBar("a", _betoId, "Vida", -1),
            () => _room.SetStatusLine("a", _betoId, "x"),
            () => _room.SetItemOwner("a", "x", null),
            () => _room.AddActor("a", new CombatActor { Id = "", Name = "Orc" }),
            () => _room.AddAllPlayers("a"),
            () => _room.NextTurn("a"),
            () => _room.ClearCombat("a"),
            () => _room.RollInitiatives("a"),
            () => _room.PlayMusic("a", "x"),
            () => _room.PauseMusic("a"),
            () => _room.ResumeMusic("a"),
            () => _room.StopMusic("a", null),
            () => _room.SetMusicOptions("a", true, 1),
            () => _room.PlaySfx("a", "x"),
            () => _room.RemoveTrack("a", "x"),
            () => _room.SendChat("a", "/n texto", null),
            () => _room.SendChat("a", "/npc Orc texto", null),
            () => _room.SendChat("a", "/turno", null),
            () => _room.SendChat("a", "oi", new Persona(PersonaKind.Narrator)),
            () => _room.SendChat("a", "oi", new Persona(PersonaKind.Npc, "Orc")),
        ];
        Assert.All(actions, action => AssertFails(ErrorCodes.Forbidden, action));
    }

    [Fact]
    public void Nobody_can_be_promoted_to_master() =>
        AssertFails(ErrorCodes.InvalidInput, () => _room.SetRole("m", _anaId, ParticipantRole.Master));

    [Fact]
    public void Moderated_chat_only_accepts_who_has_voice()
    {
        _room.SetModerated("m", true);
        AssertFails(ErrorCodes.Forbidden, () => _room.SendChat("a", "oi", null));
        _room.SetVoice("m", _anaId, true);
        _room.SendChat("a", "oi", null);
        Assert.Equal("oi", LastChat(_beto).Text);
    }

    [Fact]
    public void Muted_player_cannot_speak_nor_roll()
    {
        var sheet = CreateSheet("a");
        _room.SetMuted("m", _anaId, true);
        AssertFails(ErrorCodes.Forbidden, () => _room.SendChat("a", "/r 1d20", null));
        AssertFails(ErrorCodes.Forbidden, () => _room.RollSheetField("a", sheet, "str"));
    }

    [Fact]
    public void Kick_notifies_and_closes_only_the_target()
    {
        _room.Kick("m", _anaId);
        Assert.True(_ana.IsClosed);
        Assert.Equal(RoomEvents.SessionEnded, _ana.Events[^1].Event);
        Assert.False(_beto.IsClosed);
    }

    [Fact]
    public void Ending_session_receives_and_does_nothing_more()
    {
        _room.Kick("m", _anaId);
        // Estas chamadas geram eventos para todos; o canal falso falha se receber algo depois de fechado.
        _room.SendChat("b", "oi", null);
        _room.Leave("b");
        AssertFails(ErrorCodes.NotJoined, () => _room.SendChat("a", "ainda estou aqui", null));
        _room.Leave("a");
        Assert.Single(_master.All<ChatMessage>(RoomEvents.ChatReceived), m => m.Text == "Ana saiu da mesa.");
    }

    // ---------- Barras ----------

    private StatusBar BarOf(string id, int index = 0) =>
        _master.Last<List<Participant>>(RoomEvents.ParticipantsChanged).Single(p => p.Id == id).Bars[index];

    [Fact]
    public void Editing_a_bar_keeps_the_value_changed_meanwhile()
    {
        _room.AdjustBar("m", _anaId, "Vida", -6);
        // Ana só renomeou e aumentou o máximo; o valor dela na tela ainda era 10.
        _room.EditBars("a", _anaId, [new BarEdit("Vida", "PV", null, 12), new BarEdit("Energia", "Energia", 3, 10)]);
        Assert.Equal(new StatusBar("PV", 4, 12), BarOf(_anaId));
        Assert.Equal(new StatusBar("Energia", 3, 10), BarOf(_anaId, 1));
    }

    [Fact]
    public void Simultaneous_adjustments_add_up_within_limits()
    {
        _room.AdjustBar("m", _anaId, "Vida", -3);
        _room.AdjustBar("a", _anaId, "Vida", -1);
        Assert.Equal(6, BarOf(_anaId).Current);
        _room.AdjustBar("a", _anaId, "Vida", int.MaxValue);
        Assert.Equal(10, BarOf(_anaId).Current);
    }

    [Fact]
    public void Bars_need_distinct_names() =>
        AssertFails(ErrorCodes.InvalidInput, () => _room.EditBars("a", _anaId,
            [new BarEdit(null, "Mana", 1, 1), new BarEdit(null, "mana", 1, 1)]));

    // ---------- Chat ----------

    [Fact]
    public void Whisper_reaches_only_sender_and_target()
    {
        _room.SendChat("a", "/w Beto segredo", null);
        Assert.Equal("segredo", LastChat(_ana).Text);
        Assert.Equal("segredo", LastChat(_beto).Text);
        Assert.DoesNotContain(_master.All<ChatMessage>(RoomEvents.ChatReceived), m => m.Text == "segredo");
    }

    [Fact]
    public void Secret_roll_reaches_only_author_and_master()
    {
        _room.SendChat("a", "/rs 1d20+1", null);
        Assert.Equal(5, LastChat(_ana).Roll!.Total);
        Assert.Equal(5, LastChat(_master).Roll!.Total);
        Assert.DoesNotContain(_beto.All<ChatMessage>(RoomEvents.ChatReceived), m => m.Roll is not null);
    }

    [Fact]
    public void History_respects_message_privacy()
    {
        _room.SendChat("a", "/w Beto segredo", null);
        var late = new RecordingChannel();
        Join("x", "Caio", late);
        Assert.DoesNotContain(late.Last<RoomSnapshot>(RoomEvents.Snapshot).Messages, m => m.Text == "segredo");
    }

    [Fact]
    public void Master_speaks_as_npc_through_persona()
    {
        _room.SendChat("m", "Quem ousa?", new Persona(PersonaKind.Npc, "Dragão"));
        var message = LastChat(_ana);
        Assert.Equal((ChatKind.Npc, "Dragão", "Quem ousa?"), (message.Kind, message.Author, message.Text));
    }

    [Fact]
    public void Bar_command_changes_own_bar_within_limits()
    {
        _room.SendChat("a", "/barra vida -4", null);
        Assert.Equal(6, BarOfAna().Current);
        _room.SendChat("a", "/barra VIDA +100", null);
        Assert.Equal(10, BarOfAna().Current);
        _room.SendChat("a", "/barra vida -999", null);
        Assert.Equal(0, BarOfAna().Current);
        AssertFails(ErrorCodes.NotFound, () => _room.SendChat("a", "/barra mana -1", null));

        StatusBar BarOfAna() => _beto.Last<List<Participant>>(RoomEvents.ParticipantsChanged)
            .Single(p => p.Id == _anaId).Bars[0];
    }

    // ---------- Biblioteca ----------

    [Fact]
    public void Private_sheet_is_seen_only_by_owner_and_master()
    {
        var id = CreateSheet("a");
        Assert.Contains(Library(_ana), i => i.Id == id);
        Assert.Contains(Library(_master), i => i.Id == id);
        Assert.DoesNotContain(Library(_beto), i => i.Id == id);

        // Sem revelar que o item existe.
        AssertFails(ErrorCodes.NotFound, () => _room.SetSheetField("b", new SheetFieldChange(id, "str", "18")));
    }

    [Fact]
    public void Public_sheet_can_be_seen_but_not_edited_by_others()
    {
        var id = CreateSheet("a");
        _room.SetItemPublic("a", id, true);
        Assert.Contains(Library(_beto), i => i.Id == id);
        AssertFails(ErrorCodes.Forbidden, () => _room.SetSheetField("b", new SheetFieldChange(id, "str", "18")));
        AssertFails(ErrorCodes.Forbidden, () => _room.DeleteItem("b", id));
    }

    [Fact]
    public void Item_inside_a_hidden_folder_stays_hidden()
    {
        var folder = _room.CreateItem("m", new NewLibraryItem(LibraryItemKind.Folder, "Vilões", null, null));
        var note = _room.CreateItem("m", new NewLibraryItem(LibraryItemKind.Note, "Plano", folder, null));
        _room.SetItemPublic("m", note, true);
        Assert.Empty(Library(_ana));
        _room.SetItemPublic("m", folder, true);
        Assert.Equal(2, Library(_ana).Count);
    }

    [Fact]
    public void Sheet_change_is_sent_to_viewers_but_not_echoed()
    {
        var id = CreateSheet("a");
        _room.SetSheetField("a", new SheetFieldChange(id, "str", "18"));
        Assert.Equal("18", _master.Last<SheetFieldChange>(RoomEvents.SheetFieldChanged).Value);
        Assert.Empty(_ana.All<SheetFieldChange>(RoomEvents.SheetFieldChanged));
        Assert.Empty(_beto.All<SheetFieldChange>(RoomEvents.SheetFieldChanged));
        AssertFails(ErrorCodes.InvalidInput, () => _room.SetSheetField("a", new SheetFieldChange(id, "inexistente", "1")));
    }

    [Fact]
    public void Sheet_roll_uses_the_modifier_and_names_the_character()
    {
        var id = CreateSheet("a");
        _room.SetItemPublic("a", id, true);
        _room.SetSheetField("a", new SheetFieldChange(id, "str", "18"));
        _room.RollSheetField("a", id, "str");
        var roll = LastChat(_beto).Roll!;
        Assert.Equal((8, "Lia: Força"), (roll.Total, roll.Label));
    }

    [Fact]
    public void Master_roll_from_a_hidden_sheet_stays_between_master_and_owner()
    {
        var id = _room.CreateItem("m", new NewLibraryItem(LibraryItemKind.Character, "Conselheiro traidor", null, "d20"));
        _room.RollSheetField("m", id, "str");
        Assert.Equal("Conselheiro traidor: Força", LastChat(_master).Roll!.Label);
        Assert.DoesNotContain(_ana.All<ChatMessage>(RoomEvents.ChatReceived), m => m.Roll is not null);

        _room.SetItemOwner("m", id, _anaId);
        _room.RollSheetField("m", id, "str");
        Assert.NotNull(LastChat(_ana).Roll);
        Assert.DoesNotContain(_beto.All<ChatMessage>(RoomEvents.ChatReceived), m => m.Roll is not null);
    }

    [Fact]
    public void Player_roll_from_a_private_sheet_is_public_but_hides_the_name()
    {
        _room.RollSheetField("a", CreateSheet("a", "Identidade secreta"), "str");
        Assert.Equal("Força", LastChat(_beto).Roll!.Label);
    }

    [Fact]
    public void Folder_cannot_move_into_its_own_descendant_and_deletes_children()
    {
        var parent = _room.CreateItem("m", new NewLibraryItem(LibraryItemKind.Folder, "A", null, null));
        var child = _room.CreateItem("m", new NewLibraryItem(LibraryItemKind.Folder, "B", parent, null));
        AssertFails(ErrorCodes.InvalidInput, () => _room.MoveItem("m", parent, child));
        AssertFails(ErrorCodes.InvalidInput, () => _room.MoveItem("m", parent, parent));
        _room.DeleteItem("m", parent);
        Assert.Empty(Library(_master));
    }

    [Fact]
    public void Spectator_cannot_create_items()
    {
        _room.SetRole("m", _anaId, ParticipantRole.Spectator);
        AssertFails(ErrorCodes.Forbidden, () => CreateSheet("a"));
    }

    // ---------- Combate ----------

    [Fact]
    public void Hidden_actor_never_reaches_players()
    {
        _room.AddActor("m", new CombatActor { Id = "", Name = "Assassino", Visibility = ActorVisibility.Private });
        _room.RollInitiatives("m");
        _room.NextTurn("m");

        Assert.Single(_master.Last<CombatState>(RoomEvents.CombatChanged).Actors);
        Assert.Empty(_ana.Last<CombatState>(RoomEvents.CombatChanged).Actors);
        Assert.DoesNotContain(_ana.All<ChatMessage>(RoomEvents.ChatReceived), m => m.Text.Contains("Assassino"));
        Assert.Contains(_master.All<ChatMessage>(RoomEvents.ChatReceived), m => m.Text.Contains("Assassino"));
    }

    [Fact]
    public void Adding_all_players_does_not_duplicate()
    {
        _room.AddAllPlayers("m");
        _room.AddAllPlayers("m");
        Assert.Equal(["Ana", "Beto"], _ana.Last<CombatState>(RoomEvents.CombatChanged).Actors.Select(a => a.Name).Order());
    }

    // ---------- Som ----------

    [Fact]
    public void Late_player_joins_music_at_the_current_position()
    {
        var track = _room.AddTrack("Taverna", AudioKind.Music, "abc", ".mp3", 60);
        _room.PlayMusic("m", track.Id);
        _clock.Advance(TimeSpan.FromSeconds(42));
        var late = new RecordingChannel();
        Join("x", "Caio", late);
        Assert.Equal(42, late.Last<RoomSnapshot>(RoomEvents.Snapshot).Music.PositionSeconds);
    }

    [Fact]
    public void Pause_keeps_position_and_resume_continues_from_it()
    {
        _room.PlayMusic("m", _room.AddTrack("Taverna", AudioKind.Music, "abc", ".mp3", 60).Id);
        _clock.Advance(TimeSpan.FromSeconds(10));
        _room.PauseMusic("m");
        _clock.Advance(TimeSpan.FromSeconds(60));
        _room.ResumeMusic("m");
        var music = _ana.Last<MusicState>(RoomEvents.MusicChanged);
        Assert.True(music.IsPlaying);
        Assert.Equal(10, music.PositionSeconds);
    }

    [Fact]
    public void Turning_loop_off_keeps_only_the_current_lap()
    {
        _room.PlayMusic("m", _room.AddTrack("Taverna", AudioKind.Music, "abc", ".mp3", 60).Id);
        _clock.Advance(TimeSpan.FromSeconds(150));
        _room.SetMusicOptions("m", loop: false, volume: 1);
        Assert.Equal(30, _ana.Last<MusicState>(RoomEvents.MusicChanged).PositionSeconds);
        _clock.Advance(TimeSpan.FromSeconds(5));
        _room.PauseMusic("m");
        _room.ResumeMusic("m");
        Assert.Equal(35, _ana.Last<MusicState>(RoomEvents.MusicChanged).PositionSeconds);
    }

    [Fact]
    public void Late_stop_does_not_interrupt_the_next_song()
    {
        var track = _room.AddTrack("Taverna", AudioKind.Music, "abc", ".mp3", 60);
        _room.PlayMusic("m", track.Id);
        var finished = _master.Last<MusicState>(RoomEvents.MusicChanged).PlaybackId;
        _room.PlayMusic("m", track.Id);
        _room.StopMusic("m", finished);
        Assert.True(_ana.Last<MusicState>(RoomEvents.MusicChanged).IsPlaying);
    }

    [Fact]
    public void Track_list_is_only_sent_to_the_master()
    {
        _room.AddTrack("Emboscada", AudioKind.Sfx, "abc", ".mp3", 60);
        Assert.Single(_master.Last<List<AudioTrack>>(RoomEvents.TracksChanged));
        Assert.Empty(_ana.All<List<AudioTrack>>(RoomEvents.TracksChanged));
    }

    // ---------- Persistência ----------

    [Fact]
    public void Everything_survives_closing_the_room()
    {
        var sheet = CreateSheet("a");
        _room.SetSheetField("a", new SheetFieldChange(sheet, "str", "18"));
        _room.SendChat("a", "/barra vida -3", null);
        _room.SendChat("a", "até a próxima", null);
        _room.AddAllPlayers("m");
        _room.AddTrack("Taverna", AudioKind.Music, "abc", ".mp3", 60);
        _room.SetModerated("m", true);

        _store.Dispose();
        (_store, _room) = Open();
        var master = new RecordingChannel();
        Join("m", "Mestre", master, isMaster: true);

        var snapshot = master.Last<RoomSnapshot>(RoomEvents.Snapshot);
        Assert.Equal("18", snapshot.Library.Single().Fields["str"]);
        Assert.Equal(7, snapshot.Participants.Single(p => p.Id == _anaId).Bars[0].Current);
        Assert.False(snapshot.Participants.Single(p => p.Id == _anaId).IsOnline);
        Assert.Contains(snapshot.Messages, m => m.Text == "até a próxima");
        Assert.Equal(2, snapshot.Combat.Actors.Count);
        Assert.Single(snapshot.Tracks);
        Assert.True(snapshot.Room.IsModerated);
    }
}
