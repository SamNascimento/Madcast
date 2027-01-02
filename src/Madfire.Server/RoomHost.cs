using System.Net;
using System.Security.Cryptography;
using Madfire.Core.Contracts;
using Madfire.Core.Dice;
using Madfire.Core.Rooms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Madfire.Server;

public sealed record RoomHostOptions
{
    /// <summary>Pasta com o banco e os áudios da mesa.</summary>
    public required string DataDirectory { get; init; }
    public string Password { get; init; } = "";

    /// <summary>Zero escolhe uma porta livre.</summary>
    public int Port { get; init; } = RoomProtocol.DefaultPort;

    /// <summary>Quando falso, só aceita conexões deste computador.</summary>
    public bool AcceptRemote { get; init; }
    public IDiceRoller? DiceRoller { get; init; }
    public TimeProvider? Clock { get; init; }
}

/// <summary>Servidor de uma mesa. Hoje roda dentro do app do mestre, mas não depende dele.</summary>
public sealed class RoomHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly RoomStore _store;
    private readonly RoomService _room;
    private readonly RoomCertificate _certificate;
    private bool _isDisposed;

    private RoomHost(WebApplication app, RoomStore store, RoomService room, RoomCertificate certificate, string masterKey, int port)
    {
        _app = app;
        _store = store;
        _room = room;
        _certificate = certificate;
        MasterKey = masterKey;
        Port = port;
    }

    /// <summary>Dá o papel de mestre a quem a apresentar ao entrar. Muda a cada abertura.</summary>
    public string MasterKey { get; }
    public int Port { get; }

    /// <summary>Código da mesa, que vai junto do endereço e não muda entre aberturas.</summary>
    public string Code => _certificate.Code;
    public Uri LocalAddress => new($"https://127.0.0.1:{Port}");

    /// <summary>Grava os dados da mesa sem abri-la.</summary>
    public static void SaveRoomInfo(string dataDirectory, RoomInfo info)
    {
        Directory.CreateDirectory(dataDirectory);
        using var store = new RoomStore(DatabasePath(dataDirectory));
        store.Save("room", "current", info);
    }

    public static async Task<RoomHost> StartAsync(RoomHostOptions options, CancellationToken cancellation = default)
    {
        Directory.CreateDirectory(options.DataDirectory);
        var masterKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var store = new RoomStore(DatabasePath(options.DataDirectory));
        WebApplication? app = null;
        RoomCertificate? certificate = null;
        try
        {
            var room = new RoomService(store, options.Password, masterKey,
                options.DiceRoller ?? new SecureDiceRoller(), options.Clock ?? TimeProvider.System);
            var audio = new AudioStorage(Path.Combine(options.DataDirectory, "audio"));

            certificate = RoomCertificate.Load(store);
            app = Build(options, room, certificate);
            MapAudio(app, room, audio);
            app.MapHub<RoomHub>(RoomProtocol.HubPath);
            await app.StartAsync(cancellation);

            var address = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.First();
            return new RoomHost(app, store, room, certificate, masterKey, new Uri(address.Replace("[::]", "localhost").Replace("0.0.0.0", "localhost")).Port);
        }
        catch
        {
            if (app is not null)
                await app.DisposeAsync();
            certificate?.Dispose();
            store.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;

        // Dá um instante para a despedida chegar; quem não responder é desconectado de qualquer jeito.
        _room.EndAllSessions();
        for (var attempt = 0; attempt < 20 && _room.HasSessions; attempt++)
            await Task.Delay(50);

        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
        {
            try
            {
                await _app.StopAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // Conexões que não encerram a tempo são derrubadas no descarte abaixo.
            }
        }
        await _app.DisposeAsync();
        _certificate.Dispose();
        _store.Dispose();
    }

    private static WebApplication Build(RoomHostOptions options, RoomService room, RoomCertificate certificate)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            // Evita que o app leia appsettings.json da pasta em que foi aberto.
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddDebug();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(options.AcceptRemote ? IPAddress.Any : IPAddress.Loopback, options.Port, listen =>
            {
                // WebSocket sobre HTTP/2 não traz ganho aqui e complicaria a conexão do app.
                listen.Protocols = HttpProtocols.Http1;
                listen.UseHttps(certificate.Certificate);
            });
            kestrel.Limits.MaxRequestBodySize = RoomProtocol.MaxAudioBytes;
        });
        builder.Services.AddSingleton(room);
        builder.Services.AddSingleton(new JoinGuard(options.Clock ?? TimeProvider.System));
        builder.Services.AddSignalR(signalR =>
        {
            signalR.AddFilter<RoomExceptionFilter>();
            signalR.MaximumReceiveMessageSize = 128 * 1024;
        });

        var app = builder.Build();
        // Só o app fala com a mesa. Navegadores sempre mandam Origin nesses casos, então
        // recusá-lo impede que um site aberto pelo mestre se conecte ao servidor local.
        app.Use((context, next) =>
        {
            if (!context.Request.Headers.ContainsKey("Origin"))
                return next(context);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        });
        return app;
    }

    private static void MapAudio(WebApplication app, RoomService room, AudioStorage audio)
    {
        app.MapGet(RoomProtocol.AudioPath + "/{hash}", (string hash, HttpContext context) =>
        {
            if (!IsAuthorized(context, room, requireMaster: false))
                return Results.Unauthorized();

            // O hash só vira caminho de arquivo se pertencer a uma faixa cadastrada.
            var extension = room.FindAudioExtension(hash);
            return extension is null
                ? Results.NotFound()
                : Results.File(audio.PathFor(hash, extension), "application/octet-stream", enableRangeProcessing: true);
        });

        app.MapPost(RoomProtocol.AudioPath, async (string name, AudioKind kind, string extension, double duration, HttpContext context) =>
        {
            if (!IsAuthorized(context, room, requireMaster: true))
                return Results.Unauthorized();
            if (!AudioStorage.IsSupported(extension) || !Enum.IsDefined(kind))
                return Results.BadRequest();

            var hash = await audio.SaveAsync(context.Request.Body, extension, context.RequestAborted);
            try
            {
                return Results.Ok(room.AddTrack(name, kind, hash, extension, duration));
            }
            catch (RoomException)
            {
                return Results.BadRequest();
            }
        });
    }

    private static bool IsAuthorized(HttpContext context, RoomService room, bool requireMaster) =>
        room.IsValidSession(context.Request.Headers[RoomProtocol.SessionHeader].ToString(), requireMaster);

    private static string DatabasePath(string directory) => Path.Combine(directory, "room.db");
}
