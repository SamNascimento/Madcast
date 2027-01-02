using System.Net;
using Madfire.App.Services;
using Madfire.Core.Contracts;
using Madfire.Core.Rooms;
using Madfire.Core.Sheets;
using Madfire.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Madfire.Tests;

public class RoomKeyTests
{
    [Fact]
    public void Code_is_stable_and_different_for_each_key()
    {
        var code = RoomKey.CodeFor("mesa do Caio"u8);
        Assert.Matches("^[A-HJKMNP-Z2-9]{4}(-[A-HJKMNP-Z2-9]{4}){3}$", code);
        Assert.Equal(code, RoomKey.CodeFor("mesa do Caio"u8));
        Assert.NotEqual(code, RoomKey.CodeFor("mesa do Beto"u8));
        Assert.Equal(code, RoomKey.NormalizeCode($" {code.Replace("-", "").ToLowerInvariant()} "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ABCD-EFGH-JKMN")]
    [InlineData("ABCD-EFGH-JKMN-PQR0")]
    [InlineData("ABCD-EFGH-JKMN-PQRS-T")]
    public void Malformed_code_is_rejected(string code) => Assert.Null(RoomKey.NormalizeCode(code));

    [Fact]
    public void Identity_changes_with_the_room_and_hides_the_secret()
    {
        var identity = RoomKey.DeriveIdentity("segredo", "mesa do Caio"u8);
        Assert.Equal(identity, RoomKey.DeriveIdentity("segredo", "mesa do Caio"u8));
        Assert.NotEqual(identity, RoomKey.DeriveIdentity("segredo", "mesa do Beto"u8));
        Assert.DoesNotContain("segredo", identity);
    }
}

/// <summary>Um servidor mal-intencionado entre o jogador e a mesa verdadeira.</summary>
[Collection(NetworkCollection.Name)]
public sealed class RoomTrustTests : IAsyncLifetime
{
    private const string AnaSecret = "segredo-do-computador-da-ana";
    private readonly TemporaryDirectory _directory = new();
    private RoomHost _caio = null!;

    public async Task InitializeAsync() => _caio = await RoomHost.StartAsync(new RoomHostOptions
    {
        DataDirectory = Path.Combine(_directory.Path, "caio"), Password = "senha", Port = 0,
    });

    public async Task DisposeAsync()
    {
        await _caio.DisposeAsync();
        _directory.Dispose();
    }

    private RoomClient NewClient(Uri address, string? code, string nick, string secret) =>
        new(new RoomEndpoint(address, code), new RoomCredentials(nick, "senha", secret, null), Path.Combine(_directory.Path, "cache"));

    [Fact]
    public async Task Room_owner_cannot_use_a_visitor_identity_in_another_room()
    {
        await using (var ana = NewClient(_caio.LocalAddress, _caio.Code, "Ana", AnaSecret))
        {
            await ana.ConnectAsync();
            await ana.RequestAsync<string>("CreateItem", new NewLibraryItem(LibraryItemKind.Note, "Diário", null, null));
        }

        // Beto roda um servidor modificado, que repassa ao Caio tudo o que o app de Ana manda.
        using var store = new RoomStore(Path.Combine(_directory.Path, "beto.db"));
        using var certificate = RoomCertificate.Load(store);
        var relay = new Relay(_caio);
        await using var beto = StartServer(certificate, relay);
        beto.MapHub<RelayHub>(RoomProtocol.HubPath);
        await beto.StartAsync();

        await using var visit = NewClient(new Uri(beto.Urls.First()), certificate.Code, "Ana", AnaSecret);
        await visit.ConnectAsync();
        var seen = await relay.Snapshot.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(seen.Library);
    }

    [Fact]
    public async Task Server_with_another_key_is_refused_before_receiving_anything()
    {
        using var store = new RoomStore(Path.Combine(_directory.Path, "beto.db"));
        using var certificate = RoomCertificate.Load(store);
        var requests = 0;
        await using var impostor = StartServer(certificate, null);
        impostor.Run(_ =>
        {
            Interlocked.Increment(ref requests);
            return Task.CompletedTask;
        });
        await impostor.StartAsync();

        await using var ana = NewClient(new Uri(impostor.Urls.First()), _caio.Code, "Ana", AnaSecret);
        var error = await Assert.ThrowsAsync<RoomException>(ana.ConnectAsync);
        Assert.Equal(ErrorCodes.UntrustedRoom, error.Code);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task Switching_rooms_on_the_same_port_is_recognized()
    {
        // O mesmo jogador, no mesmo processo, visita duas mesas que o mestre abre em seguida.
        var port = _caio.Port;
        await using (var first = NewClient(_caio.LocalAddress, _caio.Code, "Ana", AnaSecret))
            await first.ConnectAsync();
        await _caio.DisposeAsync();

        await using var other = await RoomHost.StartAsync(new RoomHostOptions
        {
            DataDirectory = Path.Combine(_directory.Path, "outra"), Password = "senha", Port = port,
        });
        await using var second = NewClient(other.LocalAddress, other.Code, "Ana", AnaSecret);
        await second.ConnectAsync();
    }

    [Fact]
    public async Task First_key_is_kept_even_without_a_code()
    {
        using var store = new RoomStore(Path.Combine(_directory.Path, "beto.db"));
        using var certificate = RoomCertificate.Load(store);
        await using var other = StartServer(certificate, null);
        other.Run(context => context.Response.WriteAsync("oi"));
        await other.StartAsync();

        var trust = new RoomTrust(null);
        using var http = new HttpClient(trust.CreateHandler());
        await http.GetAsync(_caio.LocalAddress);
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(other.Urls.First()));
        Assert.True(trust.WasRejected);
    }

    private static WebApplication StartServer(RoomCertificate certificate, Relay? relay)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate.Certificate)));
        builder.Services.AddSignalR();
        if (relay is not null)
            builder.Services.AddSingleton(relay);
        return builder.Build();
    }

    public sealed record Relay(RoomHost Target)
    {
        public TaskCompletionSource<RoomSnapshot> Snapshot { get; } = new();
    }

    public sealed class RelayHub(Relay relay) : Hub
    {
        public async Task<JoinResult> Join(JoinRequest request)
        {
            var hub = new HubConnectionBuilder()
                .WithUrl(new Uri(relay.Target.LocalAddress, RoomProtocol.HubPath), new RoomTrust(relay.Target.Code).Configure)
                .Build();
            hub.On<RoomSnapshot>(RoomEvents.Snapshot, s => relay.Snapshot.TrySetResult(s));
            await hub.StartAsync();
            return await hub.InvokeAsync<JoinResult>("Join", request);
        }
    }
}
