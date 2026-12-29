using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Madcast.Core.Dice;
using Madcast.Server;

namespace Madcast.Tests;

/// <summary>
/// Testes que abrem conexões de verdade, um por vez. Dezenas de conexões TLS simultâneas já
/// travaram a rede de um computador com antivírus que inspeciona o tráfego.
/// </summary>
[CollectionDefinition(Name)]
public sealed class NetworkCollection
{
    public const string Name = "Network";
}

/// <summary>Devolve os valores na ordem dada; quando acabam, repete o último.</summary>
internal sealed class FixedDice(params int[] values) : IDiceRoller
{
    private int _next;
    public int Roll(int sides) => values[Math.Min(_next++, values.Length - 1)];
}

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan time) => _now += time;
}

internal sealed class RecordingChannel : IClientChannel
{
    public List<(string Event, object Payload)> Events { get; } = [];
    public bool IsClosed { get; private set; }

    public void Post(string eventName, object payload)
    {
        // Na conexão de verdade, postar depois da despedida a derrubava antes da entrega.
        if (IsClosed)
            throw new InvalidOperationException("Posted after Close.");
        Events.Add((eventName, payload));
    }

    public void Close() => IsClosed = true;

    public T Last<T>(string eventName) => (T)Events.Last(e => e.Event == eventName).Payload;
    public IEnumerable<T> All<T>(string eventName) => Events.Where(e => e.Event == eventName).Select(e => (T)e.Payload);
}

internal sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("madcast-tests-").FullName;
    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>
/// Faz o papel da thread da interface: tudo o que é postado roda em uma única thread, em ordem.
/// Um <c>await</c> no próprio objeto leva o teste para ela.
/// </summary>
internal sealed class UiThread : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

    public UiThread() => new Thread(Run) { IsBackground = true, Name = "Test UI" }.Start();

    public override void Post(SendOrPostCallback callback, object? state)
    {
        try
        {
            _queue.Add((callback, state));
        }
        catch (InvalidOperationException)
        {
            // Evento atrasado de uma conexão, depois do fim do teste.
        }
    }

    public Awaiter GetAwaiter() => new(this);
    public void Dispose() => _queue.CompleteAdding();

    private void Run()
    {
        SetSynchronizationContext(this);
        foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            callback(state);
    }

    public readonly struct Awaiter(UiThread ui) : INotifyCompletion
    {
        public bool IsCompleted => Current == ui;
        public void OnCompleted(Action continuation) => ui.Post(_ => continuation(), null);
        public void GetResult() { }
    }
}
