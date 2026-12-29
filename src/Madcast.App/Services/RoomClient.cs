using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using Madcast.App.Audio;
using Madcast.Core.Chat;
using Madcast.Core.Combat;
using Madcast.Core.Contracts;
using Madcast.Core.Rooms;
using Madcast.Core.Sheets;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace Madcast.App.Services;

/// <param name="ClientSecret">Nunca sai deste computador; veja <see cref="RoomKey.DeriveIdentity"/>.</param>
/// <param name="MasterKey">Nulo para jogadores.</param>
public sealed record RoomCredentials(string Nick, string Password, string ClientSecret, string? MasterKey);

/// <summary>Conexão com uma mesa. Os eventos chegam na thread que criou o objeto (a da interface).</summary>
public sealed class RoomClient : IAsyncDisposable
{
    private static readonly TimeSpan[] ReconnectDelays =
        [TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)];

    private readonly HubConnection _hub;
    private readonly HttpClient _http;
    private readonly RoomTrust _trust;
    private readonly RoomCredentials _credentials;
    private readonly string _cacheDirectory;
    private readonly SynchronizationContext _context =
        SynchronizationContext.Current ?? new SynchronizationContext();
    private readonly Dictionary<string, Task<string>> _downloads = [];
    private bool _isClosing;

    public RoomClient(RoomEndpoint endpoint, RoomCredentials credentials, string cacheDirectory)
    {
        Address = endpoint.Address;
        _trust = new RoomTrust(endpoint.Code);
        _credentials = credentials;
        _cacheDirectory = cacheDirectory;
        _http = new HttpClient(_trust.CreateHandler()) { BaseAddress = Address, Timeout = TimeSpan.FromMinutes(5) };
        _hub = new HubConnectionBuilder()
            .WithUrl(new Uri(Address, RoomProtocol.HubPath), _trust.Configure)
            .WithAutomaticReconnect(ReconnectDelays)
            .Build();

        On<RoomSnapshot>(RoomEvents.Snapshot, s => SnapshotReceived?.Invoke(s));
        On<RoomInfo>(RoomEvents.RoomChanged, r => RoomChanged?.Invoke(r));
        On<ChatMessage>(RoomEvents.ChatReceived, m => ChatReceived?.Invoke(m));
        On<List<Participant>>(RoomEvents.ParticipantsChanged, p => ParticipantsChanged?.Invoke(p));
        On<List<LibraryItem>>(RoomEvents.LibraryChanged, l => LibraryChanged?.Invoke(l));
        On<SheetFieldChange>(RoomEvents.SheetFieldChanged, c => SheetFieldChanged?.Invoke(c));
        On<CombatState>(RoomEvents.CombatChanged, c => CombatChanged?.Invoke(c));
        On<List<AudioTrack>>(RoomEvents.TracksChanged, t => TracksChanged?.Invoke(t));
        On<MusicState>(RoomEvents.MusicChanged, m => MusicChanged?.Invoke(m));
        On<AudioTrack>(RoomEvents.SfxPlayed, t => EffectPlayed?.Invoke(t));
        On<string>(RoomEvents.SessionEnded, reason => Close(reason));

        _hub.Reconnecting += _ => Notify(() => IsReconnectingChanged?.Invoke(true));
        _hub.Reconnected += async _ =>
        {
            // Para o servidor é uma conexão nova; entrar de novo traz a foto atual da mesa.
            try
            {
                await JoinAsync();
                await Notify(() => IsReconnectingChanged?.Invoke(false));
            }
            catch (Exception error)
            {
                Close(Describe(error));
            }
        };
        _hub.Closed += _ => Notify(() => Close("A conexão com a mesa foi encerrada."));
    }

    public event Action<RoomSnapshot>? SnapshotReceived;
    public event Action<RoomInfo>? RoomChanged;
    public event Action<ChatMessage>? ChatReceived;
    public event Action<IReadOnlyList<Participant>>? ParticipantsChanged;
    public event Action<IReadOnlyList<LibraryItem>>? LibraryChanged;
    public event Action<SheetFieldChange>? SheetFieldChanged;
    public event Action<CombatState>? CombatChanged;
    public event Action<IReadOnlyList<AudioTrack>>? TracksChanged;
    public event Action<MusicState>? MusicChanged;
    public event Action<AudioTrack>? EffectPlayed;
    public event Action<bool>? IsReconnectingChanged;

    /// <summary>A mesa acabou sem o usuário pedir. Traz o motivo.</summary>
    public event Action<string>? Disconnected;

    public Uri Address { get; }
    public string ParticipantId { get; private set; } = "";

    public async Task ConnectAsync()
    {
        try
        {
            await _hub.StartAsync();
        }
        catch (Exception) when (_trust.WasRejected)
        {
            throw new RoomException(ErrorCodes.UntrustedRoom,
                "O código do endereço não é o desta mesa. Confira o endereço completo com o mestre; se estiver certo, alguém pode estar interceptando a conexão.");
        }
        await JoinAsync();
    }

    public async Task SendAsync(string method, params object?[] arguments)
    {
        try
        {
            await _hub.InvokeCoreAsync(method, arguments);
        }
        catch (HubException error)
        {
            throw Translate(error);
        }
    }

    public async Task<T> RequestAsync<T>(string method, params object?[] arguments)
    {
        try
        {
            return await _hub.InvokeCoreAsync<T>(method, arguments);
        }
        catch (HubException error)
        {
            throw Translate(error);
        }
    }

    public async Task UploadAudioAsync(string path, AudioKind kind)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (!RoomProtocol.AudioExtensions.Contains(extension))
            throw new RoomException(ErrorCodes.InvalidInput, "Use arquivos MP3, WAV ou M4A.");
        if (new FileInfo(path).Length > RoomProtocol.MaxAudioBytes)
            throw new RoomException(ErrorCodes.InvalidInput, "O áudio pode ter até 100 MB.");

        double duration;
        try
        {
            // Ler aqui também barra arquivos que ninguém conseguiria tocar.
            duration = await Task.Run(() => AudioMixer.ReadDuration(path));
        }
        catch (Exception error) when (error is EndOfStreamException or not (IOException or UnauthorizedAccessException))
        {
            throw new RoomException(ErrorCodes.InvalidInput, "Não consegui ler o arquivo como áudio.");
        }

        var name = Path.GetFileNameWithoutExtension(path);
        name = name.Length > 80 ? name[..80] : name;
        await using var file = File.OpenRead(path);
        using var response = await _http.PostAsync(
            $"{RoomProtocol.AudioPath}?name={Uri.EscapeDataString(name)}&kind={kind}&extension={extension}"
            + string.Create(CultureInfo.InvariantCulture, $"&duration={duration}"),
            new StreamContent(file));
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Devolve o caminho local do áudio, baixando só na primeira vez.</summary>
    public Task<string> GetAudioAsync(AudioTrack track)
    {
        // Hash e extensão vêm da rede e viram nome de arquivo: só passam no formato esperado.
        if (track.FileHash.Length != 64 || !track.FileHash.All(char.IsAsciiHexDigit)
            || !RoomProtocol.AudioExtensions.Contains(track.Extension))
            return Task.FromException<string>(new RoomException(ErrorCodes.InvalidInput, "A mesa enviou um áudio inválido."));

        var target = Path.Combine(_cacheDirectory, track.FileHash + track.Extension);
        lock (_downloads)
        {
            // Pedidos do mesmo áudio dividem um download: dois ao mesmo tempo disputariam o arquivo.
            if (_downloads.TryGetValue(target, out var current) && !current.IsCompleted)
                return current;
            if (File.Exists(target))
                return Task.FromResult(target);
            return _downloads[target] = DownloadAudioAsync(track, target);
        }
    }

    private async Task<string> DownloadAudioAsync(AudioTrack track, string target)
    {
        Directory.CreateDirectory(_cacheDirectory);
        var temporary = Path.Combine(_cacheDirectory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var response = await _http.GetAsync(
                $"{RoomProtocol.AudioPath}/{track.FileHash}", HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(temporary);
                await response.Content.CopyToAsync(file);
            }

            string hash;
            await using (var file = File.OpenRead(temporary))
                hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file));
            if (hash != track.FileHash)
                throw new RoomException(ErrorCodes.InvalidInput, "O áudio chegou corrompido.");

            try
            {
                File.Move(temporary, target);
            }
            catch (IOException) when (File.Exists(target))
            {
                // Outra janela do Madcast baixou antes. O nome é o hash, então o conteúdo é o mesmo.
            }
            return target;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _isClosing = true;
        await _hub.DisposeAsync();
        _http.Dispose();
    }

    /// <summary>Texto de erro para mostrar ao usuário.</summary>
    public static string Describe(Exception error) => error switch
    {
        RoomException => error.Message,
        HubException hub => Translate(hub).Message,
        HttpRequestException { StatusCode: null } => "Não consegui falar com a mesa. Confira o endereço e se ela está aberta.",
        HttpRequestException => "A mesa recusou o pedido.",
        OperationCanceledException or TimeoutException => "A mesa demorou demais para responder.",
        InvalidOperationException => "Sem conexão com a mesa no momento.",
        _ => $"Algo deu errado: {error.Message}",
    };

    private async Task JoinAsync()
    {
        JoinResult result;
        try
        {
            // Derivada da chave que este servidor provou ter: se ele repassar a outra mesa, não serve lá.
            var identity = RoomKey.DeriveIdentity(_credentials.ClientSecret, _trust.PublicKey);
            result = await _hub.InvokeAsync<JoinResult>("Join", new JoinRequest(
                RoomProtocol.Version, _credentials.Nick, _credentials.Password, identity, _credentials.MasterKey));
        }
        catch (HubException error)
        {
            throw Translate(error);
        }
        ParticipantId = result.ParticipantId;
        _http.DefaultRequestHeaders.Remove(RoomProtocol.SessionHeader);
        _http.DefaultRequestHeaders.Add(RoomProtocol.SessionHeader, result.SessionToken);
    }

    private void Close(string reason)
    {
        if (_isClosing)
            return;
        _isClosing = true;
        Notify(() => Disconnected?.Invoke(reason));
    }

    private void On<T>(string name, Action<T> handler) => _hub.On<T>(name, payload => Notify(() => handler(payload)));

    private Task Notify(Action action)
    {
        _context.Post(_ => action(), null);
        return Task.CompletedTask;
    }

    /// <summary>O servidor manda "CODIGO|mensagem", e o SignalR acrescenta um prefixo em inglês.</summary>
    private static RoomException Translate(HubException error)
    {
        const string marker = "HubException: ";
        var text = error.Message;
        var start = text.IndexOf(marker, StringComparison.Ordinal);
        if (start >= 0)
            text = text[(start + marker.Length)..];

        var separator = text.IndexOf('|');
        return separator > 0
            ? new RoomException(text[..separator], text[(separator + 1)..])
            : new RoomException("SERVER_ERROR", "A mesa não conseguiu concluir essa ação.");
    }
}
