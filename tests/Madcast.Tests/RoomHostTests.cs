using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Madcast.App.Services;
using Madcast.Core.Chat;
using Madcast.Core.Contracts;
using Madcast.Core.Rooms;
using Madcast.Server;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace Madcast.Tests;

/// <summary>Sobe o servidor de verdade e conversa com ele pela rede local da máquina.</summary>
[Collection(NetworkCollection.Name)]
public sealed class RoomHostTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly TemporaryDirectory _directory = new();
    private RoomHost _host = null!;

    public async Task InitializeAsync() => _host = await RoomHost.StartAsync(new RoomHostOptions
    {
        DataDirectory = _directory.Path,
        Password = "senha",
        Port = 0,
        DiceRoller = new FixedDice(4),
    });

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _directory.Dispose();
    }

    private sealed class Client(HubConnection hub, RoomTrust trust) : IAsyncDisposable
    {
        private readonly Channel<ChatMessage> _chat = Channel.CreateUnbounded<ChatMessage>();

        public HubConnection Hub => hub;
        public JoinResult Session { get; private set; } = null!;
        public TaskCompletionSource<RoomSnapshot> Snapshot { get; } = new();
        public TaskCompletionSource Closed { get; } = new();
        public TaskCompletionSource<string> EndReason { get; } = new();

        public async Task JoinAsync(string nick, string password, string? masterKey)
        {
            hub.On<RoomSnapshot>(RoomEvents.Snapshot, s => Snapshot.TrySetResult(s));
            hub.On<ChatMessage>(RoomEvents.ChatReceived, m => _chat.Writer.TryWrite(m));
            hub.Closed += _ => { Closed.TrySetResult(); return Task.CompletedTask; };
            hub.On<string>(RoomEvents.SessionEnded, r => EndReason.TrySetResult(r));
            await hub.StartAsync();
            Session = await hub.InvokeAsync<JoinResult>("Join", new JoinRequest(RoomProtocol.Version, nick, password,
                RoomKey.DeriveIdentity($"segredo-do-computador-{nick}", trust.PublicKey), masterKey));
        }

        public async Task<ChatMessage> WaitForChat(Func<ChatMessage, bool> predicate)
        {
            using var timeout = new CancellationTokenSource(Timeout);
            await foreach (var message in _chat.Reader.ReadAllAsync(timeout.Token))
            {
                if (predicate(message))
                    return message;
            }
            throw new InvalidOperationException("Chat closed.");
        }

        public ValueTask DisposeAsync() => hub.DisposeAsync();
    }

    private Client NewClient()
    {
        var trust = new RoomTrust(_host.Code);
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_host.LocalAddress, RoomProtocol.HubPath), trust.Configure)
            .Build();
        return new Client(hub, trust);
    }

    private HttpClient AnonymousHttp() => new(new RoomTrust(_host.Code).CreateHandler()) { BaseAddress = _host.LocalAddress };

    private async Task<Client> Join(string nick, bool isMaster = false)
    {
        var client = NewClient();
        await client.JoinAsync(nick, "senha", isMaster ? _host.MasterKey : null);
        return client;
    }

    private HttpClient HttpFor(Client client)
    {
        var http = AnonymousHttp();
        http.DefaultRequestHeaders.Add(RoomProtocol.SessionHeader, client.Session.SessionToken);
        return http;
    }

    [Fact]
    public async Task Two_apps_share_chat_and_rolls()
    {
        await using var master = await Join("Mestre", isMaster: true);
        await using var player = await Join("Ana");
        var snapshot = await player.Snapshot.Task.WaitAsync(Timeout);
        Assert.Equal(2, snapshot.Participants.Count);

        await player.Hub.InvokeAsync("SendChat", "/r 2d6+3 ataque", Persona.Self);
        var roll = await master.WaitForChat(m => m.Kind == ChatKind.Roll);
        Assert.Equal((11, "ataque", "Ana"), (roll.Roll!.Total, roll.Roll.Label, roll.Author));
    }

    [Fact]
    public async Task Expected_errors_carry_their_code()
    {
        await using var intruder = NewClient();
        var error = await Assert.ThrowsAsync<HubException>(() => intruder.JoinAsync("Ana", "errada", null));
        Assert.Contains(ErrorCodes.WrongPassword + "|", error.Message);
    }

    [Fact]
    public async Task Leaving_marks_the_player_as_gone()
    {
        await using var master = await Join("Mestre", isMaster: true);
        await using (await Join("Ana"))
        {
            await master.WaitForChat(m => m.Text.Contains("Ana entrou"));
        }
        await master.WaitForChat(m => m.Text.Contains("Ana saiu"));
    }

    [Fact]
    public async Task Kicked_player_is_disconnected()
    {
        await using var master = await Join("Mestre", isMaster: true);
        await using var player = await Join("Ana");
        await master.Hub.InvokeAsync("Kick", player.Session.ParticipantId);
        await player.Closed.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Everyone_gets_the_farewell_when_the_room_closes()
    {
        await using var master = await Join("Mestre", isMaster: true);
        var players = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => Join($"Jogador {i}")));
        await _host.DisposeAsync();
        foreach (var player in players)
            Assert.Contains("encerrou", await player.EndReason.Task.WaitAsync(Timeout));
    }

    [Fact]
    public async Task Parallel_password_guesses_are_limited_by_address()
    {
        var clients = Enumerable.Range(0, 15).Select(_ => NewClient()).ToList();
        var errors = await Task.WhenAll(clients.Select(async (client, i) =>
            (await Assert.ThrowsAsync<HubException>(() => client.JoinAsync($"Intruso {i}", "chute", null))).Message));

        Assert.Equal(JoinGuard.FreeAttempts, errors.Count(e => e.Contains(ErrorCodes.WrongPassword + "|")));
        Assert.Equal(15 - JoinGuard.FreeAttempts, errors.Count(e => e.Contains(ErrorCodes.TooManyAttempts + "|")));

        // O mestre está no mesmo endereço e não pode ficar trancado para fora da própria mesa.
        await using var master = await Join("Mestre", isMaster: true);
        foreach (var client in clients)
            await client.DisposeAsync();
    }

    [Fact]
    public async Task Audio_goes_from_master_to_player_and_requires_a_session()
    {
        await using var master = await Join("Mestre", isMaster: true);
        await using var player = await Join("Ana");
        var content = Enumerable.Range(0, 200_000).Select(i => (byte)i).ToArray();
        const string upload = RoomProtocol.AudioPath + "?name=Taverna&kind=Music&extension=.mp3&duration=12.5";

        using var masterHttp = HttpFor(master);
        using var playerHttp = HttpFor(player);
        using var anonymous = AnonymousHttp();

        var response = await masterHttp.PostAsync(upload, new ByteArrayContent(content));
        var track = (await response.Content.ReadFromJsonAsync<AudioTrack>())!;
        var path = $"{RoomProtocol.AudioPath}/{track.FileHash}";
        Assert.Equal(12.5, track.DurationSeconds);

        Assert.Equal(content, await playerHttp.GetByteArrayAsync(path));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await playerHttp.PostAsync(upload, new ByteArrayContent(content))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await playerHttp.GetAsync(RoomProtocol.AudioPath + "/..%2F..%2Froom.db")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await masterHttp.PostAsync(RoomProtocol.AudioPath + "?name=x&kind=Music&duration=1&extension=.exe", new ByteArrayContent(content))).StatusCode);
    }

    [Fact]
    public async Task Browser_origins_are_refused()
    {
        using var http = AnonymousHttp();
        http.DefaultRequestHeaders.Add("Origin", "https://site.example");
        var response = await http.PostAsync(RoomProtocol.HubPath + "/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Room_reopens_after_closing()
    {
        await _host.DisposeAsync();
        RoomHost.SaveRoomInfo(_directory.Path, new RoomInfo { Name = "Mesa da Ana" });
        await InitializeAsync();
        await using var master = await Join("Mestre", isMaster: true);
        Assert.Equal("Mesa da Ana", (await master.Snapshot.Task.WaitAsync(Timeout)).Room.Name);
    }

    [Fact]
    public async Task Address_code_survives_reopening_and_plain_http_is_refused()
    {
        var code = _host.Code;
        using (var http = new HttpClient())
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync($"http://127.0.0.1:{_host.Port}/audio/x"));
        await _host.DisposeAsync();
        await InitializeAsync();
        Assert.Equal(code, _host.Code);
    }

    [Fact]
    public async Task Player_keeps_the_same_identity_after_the_room_reopens()
    {
        string first;
        await using (var player = await Join("Ana"))
            first = player.Session.ParticipantId;
        await _host.DisposeAsync();
        await InitializeAsync();
        await using var again = await Join("Ana");
        Assert.Equal(first, again.Session.ParticipantId);
    }
}
