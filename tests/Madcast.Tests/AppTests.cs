using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using Madcast.App.Services;
using Madcast.App.ViewModels;
using Madcast.Core.Contracts;
using Madcast.Core.Rooms;
using Madcast.Core.Sheets;
using Madcast.Server;
using NAudio.Wave;

namespace Madcast.Tests;

public class RoomAddressTests
{
    private const string Code = "ABCD-EFGH-JKMN-PQRS";

    [Theory]
    [InlineData("192.168.0.10#ABCD-EFGH-JKMN-PQRS", "https://192.168.0.10:7777/", Code)]
    [InlineData(" 192.168.0.10:9000 # abcdefghjkmnpqrs ", "https://192.168.0.10:9000/", Code)]
    [InlineData("https://mesa.example#ABCD-EFGH-JKMN-PQRS", "https://mesa.example/", Code)]
    [InlineData("[fe80::1]:9000#ABCD-EFGH-JKMN-PQRS", "https://[fe80::1]:9000/", Code)]
    [InlineData("127.0.0.1", "https://127.0.0.1:7777/", null)]
    [InlineData("localhost:9000", "https://localhost:9000/", null)]
    [InlineData("[::1]", "https://[::1]:7777/", null)]
    public void Parses(string text, string address, string? code)
    {
        var endpoint = RoomAddress.Parse(text);
        Assert.Equal((address, code), (endpoint.Address.AbsoluteUri, endpoint.Code));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://mesa")]
    [InlineData("http://127.0.0.1")]
    [InlineData("mesa:abc#ABCD-EFGH-JKMN-PQRS")]
    [InlineData("duas palavras")]
    [InlineData("192.168.0.10#ABCD")]
    [InlineData("192.168.0.10:7777")]
    public void Rejects(string text) => Assert.Throws<RoomException>(() => RoomAddress.Parse(text));

    [Fact]
    public void Shared_address_can_be_pasted_back() =>
        Assert.Equal(Code, RoomAddress.Parse(RoomAddress.Format("10.0.0.2", 7777, Code)).Code);
}

public class CollectionSyncTests
{
    [Fact]
    public void Reuses_items_and_follows_the_new_order()
    {
        var target = new ObservableCollection<string[]> { new[] { "a", "1" }, new[] { "b", "1" }, new[] { "c", "1" } };
        var kept = target[2];
        target.Sync(new[] { "c2", "d2", "a2" }, i => i[0], m => m[..1], m => [m[..1], ""], (i, m) => i[1] = m[1..]);
        Assert.Equal(["c2", "d2", "a2"], target.Select(i => i[0] + i[1]));
        Assert.Same(kept, target[0]);
    }
}

public sealed class AppSettingsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    public void Dispose() => _directory.Dispose();

    [Fact]
    public void Keeps_identity_between_runs_and_separates_profiles()
    {
        var first = AppSettings.Load(null, _directory.Path);
        Assert.Equal(first.ClientSecret, AppSettings.Load(null, _directory.Path).ClientSecret);
        Assert.NotEqual(first.ClientSecret, AppSettings.Load("jogador", _directory.Path).ClientSecret);
    }

    [Fact]
    public void Second_window_does_not_erase_rooms_created_in_the_first()
    {
        var first = AppSettings.Load(null, _directory.Path);
        var second = AppSettings.Load(null, _directory.Path);
        first.Rooms.Add(new SavedRoom("1", "Primeira", "", DateTimeOffset.Now));
        first.Save();
        second.Nick = "Ana";
        second.Save();
        Assert.Equal("Primeira", Assert.Single(AppSettings.Load(null, _directory.Path).Rooms).Name);
    }

    [Fact]
    public async Task Windows_saving_together_lose_nothing()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            var settings = AppSettings.Load(null, _directory.Path);
            settings.Rooms.Add(new SavedRoom($"{i}", $"Mesa {i}", "", DateTimeOffset.Now));
            settings.Save();
        })));
        Assert.Equal(8, AppSettings.Load(null, _directory.Path).Rooms.Count);
    }

    [Fact]
    public void Broken_file_is_kept_aside()
    {
        File.WriteAllText(Path.Combine(_directory.Path, "settings.json"), "{ quebrado");
        AppSettings.Load(null, _directory.Path);
        Assert.Equal("{ quebrado", File.ReadAllText(Path.Combine(_directory.Path, "settings.json.broken")));
    }
}

/// <summary>Dois apps completos, sem as janelas, conversando por um servidor de verdade.</summary>
[Collection(NetworkCollection.Name)]
public sealed class AppFlowTests : IAsyncLifetime
{
    internal sealed class FakeDialogs : IDialogs
    {
        public PromptResult? Answer { get; set; }
        public PromptResult? Prompt(PromptRequest request) => Answer;
        public bool IsConfirming { get; set; } = true;
        public List<string> Confirmations { get; } = [];
        public string[] AudioFiles { get; set; } = [];

        public bool Confirm(string message)
        {
            Confirmations.Add(message);
            return IsConfirming;
        }

        public IReadOnlyList<string> PickAudioFiles() => AudioFiles;
        public void ShowAbout() { }
    }

    private readonly TemporaryDirectory _directory = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly UiThread _ui = new();
    private RoomViewModel _master = null!;
    private RoomViewModel _player = null!;

    public async Task InitializeAsync()
    {
        await _ui;
        var host = await RoomHost.StartAsync(new RoomHostOptions
        {
            DataDirectory = Path.Combine(_directory.Path, "room"), Password = "senha", Port = 0, DiceRoller = new FixedDice(4),
        });
        _master = await OpenApp("Mestre", host, host);
        _player = await OpenApp("Ana", host, null);
    }

    public async Task DisposeAsync()
    {
        await _ui;
        await _player.DisposeAsync();
        await _master.DisposeAsync();
        _directory.Dispose();
        _ui.Dispose();
    }

    private async Task<RoomViewModel> OpenApp(string nick, RoomHost host, RoomHost? owned, Uri? address = null)
    {
        var settings = AppSettings.Load(nick, _directory.Path);
        var client = new RoomClient(new RoomEndpoint(address ?? host.LocalAddress, owned?.Code),
            new RoomCredentials(nick, "senha", settings.ClientSecret, owned?.MasterKey), settings.AudioCacheDirectory);
        var room = new RoomViewModel(client, settings, _dialogs, owned, "");
        await client.ConnectAsync();
        await Until(() => room.Participants.Any(p => p.Nick == nick));
        return room;
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
            await Task.Delay(25);
        Assert.True(condition(), "A condição esperada não aconteceu a tempo.");
    }

    [Fact]
    public async Task Player_creates_a_sheet_and_the_roll_reaches_the_master()
    {
        await _ui;
        _dialogs.Answer = new PromptResult("Lia", 0, SheetTemplates.D20.Id);
        await _player.Library.CreateCharacterCommand.ExecuteAsync(null);
        await Until(() => _player.Library.Roots.Count == 1 && _master.Library.Roots.Count == 1);

        _player.Library.Roots[0].OpenCommand.Execute(null);
        var sheet = Assert.IsType<SheetViewModel>(_player.SelectedTab);
        var strength = sheet.Sections.SelectMany(s => s.Fields).Single(f => f.Key == "str");
        strength.Value = "18";
        Assert.Equal("+4", strength.ModifierText);
        await strength.RollCommand.ExecuteAsync(null);

        await Until(() => _master.Chat.Messages.Any(m => m.RollTotal == "8" && m.RollLabel == "Força"));
        await Until(() => _master.Library.Roots[0].Item.Fields.GetValueOrDefault("str") == "18");
    }

    [Fact]
    public async Task A_player_who_left_is_shown_as_disconnected()
    {
        await _ui;
        await _player.Client.DisposeAsync();
        await Until(() => _master.Participants.Single(p => p.Nick == "Ana").Badges.EndsWith("desconectado"));
    }

    [Fact]
    public async Task Refused_message_goes_back_to_the_input()
    {
        await _ui;
        _player.Chat.Input = "/r abacaxi";
        await _player.Chat.SendCommand.ExecuteAsync(null);
        Assert.Equal("/r abacaxi", _player.Chat.Input);
        Assert.Contains("Rolagem inválida", _player.Error);
    }

    [Fact]
    public async Task Wrong_password_shows_a_clear_message()
    {
        await _ui;
        var home = new HomeViewModel(AppSettings.Load("Beto", _directory.Path), _dialogs)
        {
            Nick = "Beto", JoinAddress = $"127.0.0.1:{_master.Client.Address.Port}", JoinPassword = "errada",
        };
        await home.JoinRoomCommand.ExecuteAsync(null);
        Assert.Equal("Senha da mesa incorreta.", home.Error);
    }

    [Fact]
    public async Task Port_in_use_shows_a_clear_message()
    {
        await _ui;
        var home = new HomeViewModel(AppSettings.Load("Beto", _directory.Path), _dialogs)
        {
            Nick = "Beto", NewRoomName = "Outra", Port = _master.Client.Address.Port.ToString(),
        };
        await home.CreateRoomCommand.ExecuteAsync(null);
        Assert.Contains("já está em uso", home.Error);

        // A tentativa que falhou não pode deixar uma mesa vazia para trás.
        var settings = AppSettings.Load("Beto", _directory.Path);
        Assert.Empty(settings.Rooms);
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(settings.RoomDirectory("x"))!));
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public async Task Opening_without_password_by_mistake_asks_first()
    {
        await _ui;
        HomeViewModel Home(string password) => new(AppSettings.Load("Beto", _directory.Path), _dialogs)
        {
            Nick = "Beto", NewRoomName = "Outra", Port = FreePort().ToString(), HostPassword = password,
        };

        RoomViewModel? opened = null;
        var home = Home("senha");
        home.RoomOpened += room => opened = room;
        await home.CreateRoomCommand.ExecuteAsync(null);
        Assert.NotNull(opened);
        Assert.Empty(_dialogs.Confirmations);
        await opened.DisposeAsync();

        _dialogs.IsConfirming = false;
        home = Home("");
        home.RoomOpened += _ => Assert.Fail("Abriu sem confirmação.");
        await home.OpenRoomCommand.ExecuteAsync(Assert.Single(home.Rooms));
        Assert.Contains("tinha senha", Assert.Single(_dialogs.Confirmations));

        home.AcceptRemote = true;
        await home.CreateRoomCommand.ExecuteAsync(null);
        Assert.Contains("na sua rede", _dialogs.Confirmations[^1]);
    }

    private async Task<SheetViewModel> CreateAndOpenSheet()
    {
        _dialogs.Answer = new PromptResult("Lia", 0, SheetTemplates.D20.Id);
        await _player.Library.CreateCharacterCommand.ExecuteAsync(null);
        await Until(() => _player.Library.Roots.Count == 1);
        _player.Library.Roots[0].OpenCommand.Execute(null);
        return Assert.IsType<SheetViewModel>(_player.SelectedTab);
    }

    private static SheetFieldViewModel Field(SheetViewModel sheet, string key) =>
        sheet.Sections.SelectMany(s => s.Fields).Single(f => f.Key == key);

    private string? MasterSees(string key) =>
        _master.Library.Roots.FirstOrDefault()?.Item.Fields.GetValueOrDefault(key);

    [Fact]
    public async Task Text_typed_right_before_closing_is_saved()
    {
        await _ui;
        var sheet = await CreateAndOpenSheet();
        Field(sheet, "class").Value = "Maga";
        sheet.CloseCommand.Execute(null);
        _player.Library.Roots[0].OpenCommand.Execute(null);
        Assert.Equal("Maga", Field((SheetViewModel)_player.SelectedTab!, "class").Value);
        await Until(() => MasterSees("class") == "Maga");

        Field((SheetViewModel)_player.SelectedTab!, "class").Value = "Barda";
        await _player.DisposeAsync();
        await Until(() => MasterSees("class") == "Barda");
    }

    [Fact]
    public async Task Text_typed_while_offline_is_sent_when_the_connection_returns()
    {
        await _ui;
        await _player.DisposeAsync();
        await using var proxy = new FlakyProxy(_master.Client.Address.Port);
        _player = await OpenApp("Ana", null!, null, proxy.Address);
        var sheet = await CreateAndOpenSheet();

        proxy.GoDown();
        await Until(() => _player.IsReconnecting);
        Field(sheet, "notes").Value = "escrito sem internet";
        await Task.Delay(600);
        Assert.Equal("", _player.Error);

        proxy.ComeBack();
        await Until(() => MasterSees("notes") == "escrito sem internet");
        Assert.Equal("escrito sem internet", Field(sheet, "notes").Value);
        Assert.False(_player.IsReconnecting);
    }

    [Fact]
    public async Task Saving_the_status_does_not_undo_damage()
    {
        await _ui;
        await Until(() => _master.Participants.Count == 2);
        var mine = _player.Participants.Single(p => p.Nick == "Ana");
        mine.BeginEditCommand.Execute(null);

        var seenByMaster = _master.Participants.Single(p => p.Nick == "Ana");
        // Seis cliques rápidos precisam valer por seis, sem esperar a resposta de cada um.
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => seenByMaster.DecreaseCommand.ExecuteAsync(seenByMaster.Bars[0])));

        mine.StatusEditor = "Ferida";
        await mine.SaveEditCommand.ExecuteAsync(null);
        await Until(() => seenByMaster.StatusLine == "Ferida");
        Assert.Equal(4, seenByMaster.Bars[0].Current);

        mine.BeginEditCommand.Execute(null);
        mine.BarEditors[0].Max = 20;
        await mine.SaveEditCommand.ExecuteAsync(null);
        await Until(() => seenByMaster.Bars[0] == new StatusBar("Vida", 4, 20));
    }

    [Fact]
    public async Task Arrows_do_not_erase_the_draft()
    {
        await _ui;
        var chat = _player.Chat;
        chat.Input = "primeira";
        await chat.SendCommand.ExecuteAsync(null);
        chat.Input = "rascunho longo";
        chat.RecallSent(+1);
        Assert.Equal("rascunho longo", chat.Input);
        chat.RecallSent(-1);
        Assert.Equal("primeira", chat.Input);
        chat.RecallSent(-1);
        Assert.Equal("primeira", chat.Input);
        chat.RecallSent(+1);
        Assert.Equal("rascunho longo", chat.Input);
    }

    private string CreateWav(string name)
    {
        var path = Path.Combine(_directory.Path, name);
        using var writer = new WaveFileWriter(path, new WaveFormat(8000, 16, 1));
        for (var i = 0; i < 8000 * 2; i++)
            writer.WriteSample(0);
        return path;
    }

    [Fact]
    public async Task Upload_keeps_going_and_reports_what_failed()
    {
        await _ui;
        var broken = Path.Combine(_directory.Path, "quebrado.wav");
        File.WriteAllBytes(broken, [1, 2, 3, 4]);
        _dialogs.AudioFiles = [broken, CreateWav("Taverna.wav")];
        await _master.Sound.AddMusicCommand.ExecuteAsync(null);
        await Until(() => _master.Sound.Music.Count == 1);
        Assert.Equal(2, _master.Sound.Music[0].DurationSeconds, 0.01);
        Assert.Contains("quebrado.wav", _master.Error);
    }

    [Fact]
    public async Task Simultaneous_requests_share_one_download()
    {
        await _ui;
        await _master.Client.UploadAudioAsync(CreateWav("Trovão.wav"), AudioKind.Sfx);
        await Until(() => _master.Sound.Effects.Count == 1);
        var paths = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _player.Client.GetAudioAsync(_master.Sound.Effects[0])));
        Assert.Single(paths.Distinct());
    }

    [Fact]
    public async Task Master_edits_combat_and_player_follows()
    {
        await _ui;
        _master.Combat.NewActorName = "Goblin";
        await _master.Combat.AddActorCommand.ExecuteAsync(null);
        await Until(() => _master.Combat.Actors.Count == 1);
        _master.Combat.Actors[0].Initiative = "15";
        await _master.Combat.NextTurnCommand.ExecuteAsync(null);
        await Until(() => _player.Combat.Actors is [{ Initiative: "15", IsCurrent: true }]);
        _master.Combat.Actors[0].VisibilityIndex = 2;
        await Until(() => _player.Combat.IsEmpty);
    }

    [Fact]
    public async Task Kicked_player_is_told_why()
    {
        await _ui;
        string? reason = null;
        _player.Ended += text => reason = text;
        await Until(() => _master.Participants.Count == 2);
        await _master.Participants.Single(p => p.Nick == "Ana").KickCommand.ExecuteAsync(null);
        await Until(() => reason is not null);
        Assert.Contains("removido", reason);
    }

    [Fact]
    public async Task Closing_the_room_tells_the_players_instead_of_letting_them_retry()
    {
        await _ui;
        string? reason = null;
        _player.Ended += text => reason = text;
        await _master.DisposeAsync();
        await Until(() => reason is not null);
        Assert.Contains("encerrou", reason);
        Assert.False(_player.IsReconnecting);
    }

    [Fact]
    public async Task Audio_is_downloaded_once_and_verified()
    {
        await _ui;
        var file = CreateWav("Taverna.wav");
        await _master.Client.UploadAudioAsync(file, AudioKind.Music);
        await Until(() => _master.Sound.Music.Count == 1);
        var track = _master.Sound.Music[0];
        Assert.Equal("Taverna", track.Name);

        var path = await _player.Client.GetAudioAsync(track);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(path));
        Assert.Equal(path, await _player.Client.GetAudioAsync(track));
        await Assert.ThrowsAsync<RoomException>(() => _player.Client.GetAudioAsync(track with { Extension = ".exe" }));
        await Assert.ThrowsAsync<RoomException>(() => _player.Client.GetAudioAsync(track with { FileHash = @"..\..\x" }));
    }
}
