using NAudio.Wave;

namespace Madcast.App.Audio;

/// <summary>Liga o <see cref="AudioMixer"/> à saída de som padrão do Windows.</summary>
/// <remarks>Use sempre da mesma thread (a da interface).</remarks>
public sealed class AudioPlayer : IDisposable
{
    private const int LatencyMilliseconds = 100;
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    private readonly SynchronizationContext _context = SynchronizationContext.Current ?? new SynchronizationContext();
    private WasapiPlayer? _output;
    private Task? _starting;
    private bool _isDisposed;

    public AudioMixer Mixer { get; } = new();

    /// <summary>
    /// Abre a saída sob demanda. O Windows leva o som junto quando o dispositivo padrão muda,
    /// por exemplo ao desconectar o fone.
    /// </summary>
    public Task EnsureStartedAsync()
    {
        if (_isDisposed || _output?.PlaybackState == PlaybackState.Playing)
            return Task.CompletedTask;
        if (_starting is null or { IsCompleted: true })
            _starting = StartAsync();
        return _starting;
    }

    public void Dispose()
    {
        _isDisposed = true;
        CloseOutput();
        Mixer.Dispose();
    }

    private async Task StartAsync()
    {
        CloseOutput();
        var output = await new WasapiPlayerBuilder()
            .WithDefaultDeviceStreamRouting()
            .WithLatency(LatencyMilliseconds)
            .BuildAsync();
        try
        {
            if (_isDisposed)
            {
                output.Dispose();
                return;
            }
            output.Init(Mixer.Output.ToWaveProvider());
            output.PlaybackStopped += OnPlaybackStopped;
            output.Play();
            _output = output;
        }
        catch
        {
            output.PlaybackStopped -= OnPlaybackStopped;
            output.Dispose();
            throw;
        }
    }

    private void CloseOutput()
    {
        if (_output is null)
            return;
        _output.PlaybackStopped -= OnPlaybackStopped;
        _output.Dispose();
        _output = null;
    }

    /// <summary>
    /// O mixer nunca termina sozinho, então parar aqui é sinal de que a saída se perdeu, como ao
    /// remover o único dispositivo de som. Insiste enquanto houver música para ouvir.
    /// </summary>
    private void OnPlaybackStopped(object? sender, StoppedEventArgs e) => _context.Post(_ => Recover(), null);

    private async void Recover()
    {
        while (!_isDisposed && Mixer.HasMusic && _output?.PlaybackState != PlaybackState.Playing)
        {
            try
            {
                await EnsureStartedAsync();
            }
            catch (Exception)
            {
                // Ainda sem dispositivo. O erro já apareceu quando a pessoa tentou tocar.
            }
            await Task.Delay(RetryInterval);
        }
    }
}
