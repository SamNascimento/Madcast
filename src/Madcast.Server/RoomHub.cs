using System.Net;
using System.Threading.Channels;
using Madcast.Core.Combat;
using Madcast.Core.Contracts;
using Madcast.Core.Rooms;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Madcast.Server;

/// <summary>Porta de entrada da rede. Só repassa para o <see cref="RoomService"/>, que decide tudo.</summary>
public sealed class RoomHub(RoomService room, JoinGuard guard, IHubContext<RoomHub> hubContext, ILogger<RoomHub> logger) : Hub
{
    private const string VisitorKey = "visitor";
    private static readonly TimeSpan JoinDeadline = TimeSpan.FromSeconds(15);

    /// <summary>O que se sabe de uma conexão antes e depois de ela entrar na mesa.</summary>
    private sealed class Visitor(IPAddress address)
    {
        private int _isWaiting = 1;

        public IPAddress Address => address;
        public HubClientChannel? Channel { get; set; }
        public bool IsWaiting => Volatile.Read(ref _isWaiting) == 1;

        /// <summary>Verdadeiro só na primeira chamada, para a vaga ser devolvida uma única vez.</summary>
        public bool StopWaiting() => Interlocked.Exchange(ref _isWaiting, 0) == 1;
    }

    public override Task OnConnectedAsync()
    {
        var address = Context.GetHttpContext()?.Connection.RemoteIpAddress ?? IPAddress.None;
        if (!guard.TryWait(address))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        var visitor = new Visitor(address);
        Context.Items[VisitorKey] = visitor;
        _ = AbortIfNotJoinedAsync(visitor, Context.Abort, Context.ConnectionAborted);
        return Task.CompletedTask;
    }

    public JoinResult Join(JoinRequest request)
    {
        var visitor = CurrentVisitor;
        if (visitor.Channel is not null)
            throw new RoomException(ErrorCodes.InvalidInput, "Você já está na mesa.");

        // A chave de mestre é aleatória e longa demais para adivinhar. Sem esta exceção, um jogador
        // errando a senha neste mesmo computador impediria o mestre de voltar à própria mesa.
        if (request.MasterKey is null)
            guard.CheckPassword(visitor.Address, () => room.IsPasswordCorrect(request.Password));

        var channel = new HubClientChannel(hubContext.Clients.Client(Context.ConnectionId), Context.Abort, logger);
        try
        {
            var result = room.Join(Context.ConnectionId, request, channel);
            visitor.Channel = channel;
            if (visitor.StopWaiting())
                guard.StopWaiting(visitor.Address);
            return result;
        }
        catch
        {
            channel.Close(abort: false);
            throw;
        }
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue(VisitorKey, out var item) && item is Visitor visitor)
        {
            if (visitor.StopWaiting())
                guard.StopWaiting(visitor.Address);
            visitor.Channel?.Close(abort: false);
        }
        room.Leave(Context.ConnectionId);
        return Task.CompletedTask;
    }

    private Visitor CurrentVisitor =>
        Context.Items.TryGetValue(VisitorKey, out var item) && item is Visitor visitor
            ? visitor
            : throw new RoomException(ErrorCodes.NotJoined, "Conexão inválida.");

    private static async Task AbortIfNotJoinedAsync(Visitor visitor, Action abort, CancellationToken disconnected)
    {
        try
        {
            await Task.Delay(JoinDeadline, disconnected);
            if (visitor.IsWaiting)
                abort();
        }
        catch (OperationCanceledException)
        {
            // Saiu antes do prazo.
        }
    }

    public void SendChat(string text, Persona? persona) => room.SendChat(Id, text, persona);

    public void SetModerated(bool isModerated) => room.SetModerated(Id, isModerated);
    public void SetRole(string participantId, ParticipantRole role) => room.SetRole(Id, participantId, role);
    public void SetVoice(string participantId, bool hasVoice) => room.SetVoice(Id, participantId, hasVoice);
    public void SetMuted(string participantId, bool isMuted) => room.SetMuted(Id, participantId, isMuted);
    public void Kick(string participantId) => room.Kick(Id, participantId);
    public void EditBars(string participantId, List<BarEdit> edits) => room.EditBars(Id, participantId, edits);
    public void AdjustBar(string participantId, string barName, int amount) => room.AdjustBar(Id, participantId, barName, amount);
    public void SetStatusLine(string participantId, string text) => room.SetStatusLine(Id, participantId, text);

    public string CreateItem(NewLibraryItem request) => room.CreateItem(Id, request);
    public void RenameItem(string itemId, string name) => room.RenameItem(Id, itemId, name);
    public void SetItemPublic(string itemId, bool isPublic) => room.SetItemPublic(Id, itemId, isPublic);
    public void SetItemOwner(string itemId, string? ownerId) => room.SetItemOwner(Id, itemId, ownerId);
    public void MoveItem(string itemId, string? parentId) => room.MoveItem(Id, itemId, parentId);
    public void DeleteItem(string itemId) => room.DeleteItem(Id, itemId);
    public void SetSheetField(SheetFieldChange change) => room.SetSheetField(Id, change);
    public void RollSheetField(string itemId, string key) => room.RollSheetField(Id, itemId, key);

    public void AddActor(CombatActor actor) => room.AddActor(Id, actor);
    public void AddAllPlayers() => room.AddAllPlayers(Id);
    public void UpdateActor(CombatActor actor) => room.UpdateActor(Id, actor);
    public void RemoveActor(string actorId) => room.RemoveActor(Id, actorId);
    public void RollInitiatives() => room.RollInitiatives(Id);
    public void NextTurn() => room.NextTurn(Id);
    public void ClearCombat() => room.ClearCombat(Id);
    public void AddEffect(string actorId, string name, int rounds) => room.AddEffect(Id, actorId, name, rounds);
    public void RemoveEffect(string actorId, string effectId) => room.RemoveEffect(Id, actorId, effectId);

    public void RemoveTrack(string trackId) => room.RemoveTrack(Id, trackId);
    public void PlayMusic(string trackId) => room.PlayMusic(Id, trackId);
    public void PauseMusic() => room.PauseMusic(Id);
    public void ResumeMusic() => room.ResumeMusic(Id);
    public void StopMusic(string? playbackId) => room.StopMusic(Id, playbackId);
    public void SetMusicOptions(bool loop, double volume) => room.SetMusicOptions(Id, loop, volume);
    public void PlaySfx(string trackId) => room.PlaySfx(Id, trackId);

    private string Id => Context.ConnectionId;

    /// <summary>Uma fila por conexão: um jogador com internet ruim não atrasa os outros.</summary>
    private sealed class HubClientChannel : IClientChannel
    {
        private const int QueueLimit = 2000;

        // Abortar logo após enviar descartaria o que ainda não saiu pela rede. O app fecha a conexão
        // ao ler a despedida; o corte é só para quem não fizer isso.
        private static readonly TimeSpan FarewellTime = TimeSpan.FromMilliseconds(500);

        private readonly Channel<(string Event, object Payload)> _queue =
            Channel.CreateBounded<(string, object)>(QueueLimit);
        private readonly Action _abort;
        private volatile bool _abortWhenDone;
        private volatile bool _isClosed;

        public HubClientChannel(IClientProxy client, Action abort, ILogger logger)
        {
            _abort = abort;
            _ = PumpAsync(client, logger);
        }

        public void Post(string eventName, object payload)
        {
            if (_isClosed)
                return;

            // Fila cheia: a conexão parou de receber. O app reconecta e pega uma foto nova da mesa.
            if (!_queue.Writer.TryWrite((eventName, payload)) && !_isClosed)
                _abort();
        }

        public void Close() => Close(abort: true);

        public void Close(bool abort)
        {
            _abortWhenDone = abort;
            _isClosed = true;
            _queue.Writer.TryComplete();
        }

        private async Task PumpAsync(IClientProxy client, ILogger logger)
        {
            // Libera quem chamou o construtor antes de começar a enviar.
            await Task.Yield();
            try
            {
                await foreach (var (eventName, payload) in _queue.Reader.ReadAllAsync())
                    await client.SendAsync(eventName, payload);
                if (_abortWhenDone)
                    await Task.Delay(FarewellTime);
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Failed to deliver room events; closing connection");
                _abortWhenDone = true;
            }

            if (_abortWhenDone)
                _abort();
        }
    }
}

/// <summary>Leva o código e a mensagem dos erros esperados até o app; o resto continua genérico.</summary>
public sealed class RoomExceptionFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try
        {
            return await next(context);
        }
        catch (RoomException error)
        {
            throw new HubException($"{error.Code}|{error.Message}");
        }
    }
}
