using Madfire.App.Audio;
using NAudio.Wave;

namespace Madfire.Tests;

public sealed class AudioMixerTests : IDisposable
{
    private const int FramesPerSecond = 44100;
    private readonly TemporaryDirectory _directory = new();
    private readonly AudioMixer _mixer = new();

    public void Dispose()
    {
        _mixer.Dispose();
        _directory.Dispose();
    }

    /// <summary>Cria um WAV cujo valor cresce de 0 a 0,5, para dar para saber em que ponto está.</summary>
    private string CreateRamp(double seconds, int sampleRate = FramesPerSecond, int channels = 2)
    {
        var path = Path.Combine(_directory.Path, $"{Guid.NewGuid():N}.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels));
        var frames = (int)(seconds * sampleRate);
        for (var i = 0; i < frames; i++)
        {
            for (var channel = 0; channel < channels; channel++)
                writer.WriteSample(0.5f * i / frames);
        }
        return path;
    }

    private float[] Read(double seconds)
    {
        var buffer = new float[(int)(seconds * FramesPerSecond) * 2];
        Assert.Equal(buffer.Length, _mixer.Output.Read(buffer));
        return buffer;
    }

    [Fact]
    public void Silence_when_nothing_plays() => Assert.All(Read(0.1), s => Assert.Equal(0, s));

    [Fact]
    public void Music_ends_once_and_then_there_is_silence()
    {
        var ended = 0;
        _mixer.PlayMusic(CreateRamp(0.2), 0, loop: false, volume: 1, () => ended++);
        Assert.True(Read(0.15)[^1] > 0.3f);
        Read(0.2);
        Assert.Equal(1, ended);
        Assert.All(Read(0.1), s => Assert.Equal(0, s));
        Assert.Equal(1, ended);
    }

    [Fact]
    public void Loop_restarts_without_ending()
    {
        var ended = 0;
        _mixer.PlayMusic(CreateRamp(0.1), 0, loop: true, volume: 1, () => ended++);
        // 0,25 s em um arquivo de 0,1 s: está na metade da terceira volta.
        Assert.Equal(0.25f, Read(0.25)[^1], 0.01f);
        Assert.Equal(0, ended);
    }

    [Theory]
    [InlineData(true, 0.25)]
    [InlineData(false, 0.05)]
    public void Starts_at_the_given_position(bool loop, double position)
    {
        _mixer.PlayMusic(CreateRamp(0.1), position, loop, 1, () => { });
        Assert.Equal(0.25f, Read(0.001)[0], 0.02f);
    }

    [Fact]
    public void Room_and_local_volumes_multiply()
    {
        _mixer.SetLocalVolumes(0.5, 1);
        _mixer.PlayMusic(CreateRamp(0.1), 0.05, false, 0.5, () => { });
        Assert.Equal(0.25f * 0.25f, Read(0.001)[0], 0.01f);
    }

    [Fact]
    public void Effects_play_over_music()
    {
        _mixer.PlayMusic(CreateRamp(1), 0.5, false, 1, () => { });
        _mixer.PlayEffect(CreateRamp(1));
        _mixer.PlayEffect(CreateRamp(1));
        Assert.Equal(0.25f + 0.05f + 0.05f + 0.05f, Read(0.1)[^1], 0.01f);
    }

    [Fact]
    public void Converts_mono_and_other_sample_rates()
    {
        _mixer.PlayMusic(CreateRamp(1, sampleRate: 22050, channels: 1), 0, false, 1, () => { });
        var samples = Read(0.5);
        Assert.Equal(0.25f, samples[^2], 0.01f);
        Assert.Equal(samples[^2], samples[^1]);
    }

    [Fact]
    public void Empty_file_in_loop_does_not_hang()
    {
        var ended = 0;
        _mixer.PlayMusic(CreateRamp(0), 0, loop: true, volume: 1, () => ended++);
        Read(0.1);
        Assert.Equal(1, ended);
    }

    [Fact]
    public void Stopping_releases_the_file()
    {
        var path = CreateRamp(1);
        _mixer.PlayMusic(path, 0, true, 1, () => { });
        _mixer.PlayEffect(path);
        Read(0.1);
        _mixer.StopMusic();
        _mixer.StopEffects();
        File.Delete(path);
        Assert.False(File.Exists(path));
    }
}
