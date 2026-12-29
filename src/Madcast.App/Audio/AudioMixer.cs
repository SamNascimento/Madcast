using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Madcast.App.Audio;

/// <summary>
/// Mistura uma música e vários efeitos em uma única saída. Não conhece a placa de som, o que
/// permite testar loop, volume e fim de faixa sem reproduzir nada.
/// </summary>
public sealed class AudioMixer : IDisposable
{
    public static WaveFormat Format { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

    // ReadFully devolve silêncio quando não há faixas, para a saída nunca parar sozinha.
    private readonly MixingSampleProvider _mixer = new(Format) { ReadFully = true };
    private readonly Lock _gate = new();
    private readonly List<Voice> _effects = [];
    private Voice? _music;
    private float _trackVolume = 1;
    private float _musicVolume = 1;
    private float _effectVolume = 1;

    public ISampleProvider Output => _mixer;

    public bool HasMusic
    {
        get
        {
            lock (_gate)
                return _music is not null;
        }
    }

    public static double ReadDuration(string path)
    {
        using var reader = new AudioFileReader(path);
        return reader.TotalTime.TotalSeconds;
    }

    public void PlayMusic(string path, double positionSeconds, bool loop, double volume, Action onEnded)
    {
        StopMusic();
        var voice = Voice.Open(path, loop);
        voice.Seek(positionSeconds);
        lock (_gate)
        {
            _trackVolume = (float)volume;
            voice.Volume = _trackVolume * _musicVolume;
            voice.Ended = onEnded;
            _music = voice;
        }
        _mixer.AddMixerInput(voice);
    }

    public void SetMusicOptions(bool loop, double volume)
    {
        lock (_gate)
        {
            _trackVolume = (float)volume;
            if (_music is null)
                return;
            _music.Loop = loop;
            _music.Volume = _trackVolume * _musicVolume;
        }
    }

    public void StopMusic()
    {
        Voice? voice;
        lock (_gate)
        {
            voice = _music;
            _music = null;
        }
        Remove(voice);
    }

    public void PlayEffect(string path)
    {
        var voice = Voice.Open(path, loop: false);
        lock (_gate)
        {
            voice.Volume = _effectVolume;
            voice.Ended = () =>
            {
                lock (_gate)
                    _effects.Remove(voice);
                voice.Dispose();
            };
            _effects.Add(voice);
        }
        _mixer.AddMixerInput(voice);
    }

    public void StopEffects()
    {
        Voice[] voices;
        lock (_gate)
        {
            voices = [.. _effects];
            _effects.Clear();
        }
        foreach (var voice in voices)
            Remove(voice);
    }

    /// <summary>Volumes escolhidos por este jogador, de 0 a 1. Não afetam os outros.</summary>
    public void SetLocalVolumes(double music, double effects)
    {
        lock (_gate)
        {
            _musicVolume = (float)music;
            _effectVolume = (float)effects;
            if (_music is not null)
                _music.Volume = _trackVolume * _musicVolume;
            foreach (var effect in _effects)
                effect.Volume = _effectVolume;
        }
    }

    public void Dispose()
    {
        StopMusic();
        StopEffects();
    }

    private void Remove(Voice? voice)
    {
        if (voice is null)
            return;
        voice.Ended = null;
        _mixer.RemoveMixerInput(voice);
        voice.Dispose();
    }

    /// <summary>Um arquivo tocando, já convertido para o formato do mixer.</summary>
    private sealed class Voice : ISampleProvider, IDisposable
    {
        private readonly Lock _readLock = new();
        private readonly AudioFileReader _reader;
        private readonly ISampleProvider _pipeline;
        private bool _finished;

        private Voice(AudioFileReader reader, bool loop)
        {
            _reader = reader;
            Loop = loop;
            ISampleProvider pipeline = new LoopingProvider(this);
            pipeline = pipeline.WaveFormat.Channels switch
            {
                1 => new MonoToStereoSampleProvider(pipeline),
                2 => pipeline,
                _ => FirstTwoChannels(pipeline),
            };
            if (pipeline.WaveFormat.SampleRate != Format.SampleRate)
                pipeline = new WdlResamplingSampleProvider(pipeline, Format.SampleRate);
            _pipeline = pipeline;
        }

        public WaveFormat WaveFormat => Format;
        public bool Loop { get; set; }
        public float Volume { get; set; } = 1;

        /// <summary>Chamado na thread de áudio, uma única vez, quando o arquivo termina.</summary>
        public Action? Ended { get; set; }

        public static Voice Open(string path, bool loop)
        {
            var reader = new AudioFileReader(path);
            try
            {
                return new Voice(reader, loop);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }

        public void Seek(double seconds)
        {
            var length = _reader.TotalTime.TotalSeconds;
            if (seconds <= 0 || length <= 0)
                return;
            // Quem entra atrasado em uma música em loop precisa cair no ponto certo da volta atual.
            var target = Loop ? seconds % length : Math.Min(seconds, length);
            _reader.CurrentTime = TimeSpan.FromSeconds(target);
        }

        public int Read(Span<float> buffer)
        {
            int read;
            lock (_readLock)
            {
                if (_finished)
                    return 0;
                read = _pipeline.Read(buffer);
                if (read < buffer.Length)
                    _finished = true;
            }

            var volume = Volume;
            foreach (ref var sample in buffer[..read])
                sample *= volume;
            if (read < buffer.Length)
                Ended?.Invoke();
            return read;
        }

        public void Dispose()
        {
            // O lock espera a thread de áudio sair da leitura antes de fechar o arquivo.
            lock (_readLock)
            {
                _finished = true;
                _reader.Dispose();
            }
        }

        private static MultiplexingSampleProvider FirstTwoChannels(ISampleProvider source)
        {
            var stereo = new MultiplexingSampleProvider([source], 2);
            stereo.ConnectInputToOutput(0, 0);
            stereo.ConnectInputToOutput(1, 1);
            return stereo;
        }

        private sealed class LoopingProvider(Voice voice) : ISampleProvider
        {
            public WaveFormat WaveFormat => voice._reader.WaveFormat;

            public int Read(Span<float> buffer)
            {
                var total = 0;
                var justRewound = false;
                while (total < buffer.Length)
                {
                    var read = voice._reader.Read(buffer[total..]);
                    if (read == 0)
                    {
                        // Dois fins seguidos significam arquivo sem áudio: insistir travaria aqui.
                        if (!voice.Loop || justRewound)
                            break;
                        voice._reader.Position = 0;
                        justRewound = true;
                        continue;
                    }
                    justRewound = false;
                    total += read;
                }
                return total;
            }
        }
    }
}
