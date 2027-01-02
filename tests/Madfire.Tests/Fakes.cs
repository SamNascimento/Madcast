using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Madfire.Core.Dice;
using Madfire.Server;

namespace Madfire.Tests;

/// <summary>
/// Testes que abrem conexões de verdade, um por vez. Dezenas de conexões TLS simultâneas já
/// travaram a rede de um computador com antivírus que inspeciona o tráfego.
/// </summary>
[CollectionDefinition(Name)]
public sealed class NetworkCollection
{
    public const string Name = "Network";
}

/// <summary>
/// Testes que carregam o tema do WPF. Rodam sozinhos porque isso pesa na CPU, e os testes de rede
/// têm limite de tempo.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfCollection
{
    public const string Name = "Wpf";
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
    public string Path { get; } = Directory.CreateTempSubdirectory("madfire-tests-").FullName;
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

/// <summary>
/// Dono do único <see cref="Application"/> que o WPF aceita por processo; nenhum teste deve criar
/// outro. Ele nunca é encerrado, porque depois disso o WPF não deixaria abrir um novo.
/// </summary>
internal static class WpfHost
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    /// <summary>Roda na thread do WPF e devolve ao teste o erro que acontecer lá.</summary>
    public static void Run(Action action)
    {
        var operation = Ui.Value.InvokeAsync(action);
        if (operation.Wait(Limit) != DispatcherOperationStatus.Completed)
            throw new TimeoutException($"The WPF thread did not finish in {Limit.TotalSeconds} s.");
        operation.Task.GetAwaiter().GetResult();
    }

    private static Dispatcher Start()
    {
        var started = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                // O App do Madfire abriria a janela e leria as preferências reais de quem roda o teste.
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                started.SetResult(application.Dispatcher);
            }
            catch (Exception error)
            {
                started.SetException(error);
                return;
            }
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Test WPF" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!started.Task.Wait(Limit))
            throw new TimeoutException($"The WPF thread did not start in {Limit.TotalSeconds} s.");
        return started.Task.Result;
    }
}
