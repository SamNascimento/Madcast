using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madcast.App.Audio;
using Madcast.App.Services;
using Madcast.Core.Contracts;

namespace Madcast.App.ViewModels;

public sealed partial class SoundViewModel : ObservableObject, IDisposable
{
    private readonly RoomViewModel _room;
    private readonly AppSettings _settings;
    private readonly AudioPlayer _player = new();
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private MusicState _music = MusicState.Stopped;
    private bool _isDisposed;

    [ObservableProperty] private double _musicVolume;
    [ObservableProperty] private double _effectVolume;
    [ObservableProperty] private string _nowPlaying = "Nada tocando";
    [ObservableProperty] private bool _hasMusic;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isUploading;

    public SoundViewModel(RoomViewModel room, AppSettings settings)
    {
        _room = room;
        _settings = settings;
        _musicVolume = settings.MusicVolume;
        _effectVolume = settings.EffectVolume;
        _player.Mixer.SetLocalVolumes(_musicVolume, _effectVolume);
    }

    public RoomViewModel Room => _room;
    public ObservableCollection<AudioTrack> Music { get; } = [];
    public ObservableCollection<AudioTrack> Effects { get; } = [];

    /// <summary>Volume e repetição definidos pelo mestre, iguais para todos.</summary>
    public double RoomVolume
    {
        get => _music.Volume;
        set => SendOptions(_music.Loop, value);
    }

    public bool Loop
    {
        get => _music.Loop;
        set => SendOptions(value, _music.Volume);
    }

    partial void OnMusicVolumeChanged(double value) => SaveVolumes();
    partial void OnEffectVolumeChanged(double value) => SaveVolumes();

    public void ApplyTracks(IReadOnlyList<AudioTrack> tracks)
    {
        Fill(Music, AudioKind.Music);
        Fill(Effects, AudioKind.Sfx);

        void Fill(ObservableCollection<AudioTrack> target, AudioKind kind) =>
            target.Sync(tracks.Where(t => t.Kind == kind).ToList(), t => t.Id, t => t.Id, t => t, (_, _) => { });
    }

    public async void ApplyMusic(MusicState state)
    {
        var received = Stopwatch.GetTimestamp();
        var isSamePlayback = state.PlaybackId == _music.PlaybackId;
        _music = state;
        HasMusic = state.Track is not null;
        IsPlaying = state.IsPlaying;
        NowPlaying = state.Track is null ? "Nada tocando" : state.IsPlaying ? state.Track.Name : $"{state.Track.Name} (pausada)";
        OnPropertyChanged(nameof(RoomVolume));
        OnPropertyChanged(nameof(Loop));

        if (isSamePlayback)
        {
            _player.Mixer.SetMusicOptions(state.Loop, state.Volume);
            return;
        }

        _player.Mixer.StopMusic();
        if (!state.IsPlaying || state.Track is null)
            return;

        try
        {
            var path = await _room.Client.GetAudioAsync(state.Track);
            await _player.EnsureStartedAsync();
            // Nesse meio-tempo, o mestre pode ter trocado de música ou o usuário saído da mesa.
            if (_isDisposed || _music.PlaybackId != state.PlaybackId)
                return;

            // Desconta o tempo de preparo para acompanhar os outros jogadores.
            var position = state.PositionSeconds + Stopwatch.GetElapsedTime(received).TotalSeconds;
            _player.Mixer.PlayMusic(path, position, _music.Loop, _music.Volume,
                onEnded: () => _context?.Post(_ => MusicEnded(state.PlaybackId), null));
        }
        catch (Exception error)
        {
            _room.ShowError($"Não consegui tocar {state.Track.Name}. {RoomClient.Describe(error)}");
        }
    }

    public async void PlayEffect(AudioTrack track)
    {
        try
        {
            var path = await _room.Client.GetAudioAsync(track);
            await _player.EnsureStartedAsync();
            if (_isDisposed)
                return;
            _player.Mixer.PlayEffect(path);
        }
        catch (Exception error)
        {
            _room.ShowError($"Não consegui tocar {track.Name}. {RoomClient.Describe(error)}");
        }
    }

    public void Dispose()
    {
        _isDisposed = true;
        _player.Dispose();
        _settings.Save();
    }

    /// <summary>O servidor não sabe a duração dos arquivos; quem avisa do fim é o app do mestre.</summary>
    private void MusicEnded(string playbackId)
    {
        // O aviso vem da thread de áudio e pode chegar depois de outra música já ter começado.
        if (_isDisposed || playbackId != _music.PlaybackId)
            return;
        _player.Mixer.StopMusic();
        if (_room.IsMaster)
            _ = Send("StopMusic", playbackId);
    }

    [RelayCommand] private Task AddMusic() => UploadAsync(AudioKind.Music);
    [RelayCommand] private Task AddEffect() => UploadAsync(AudioKind.Sfx);
    [RelayCommand] private Task PlayTrack(AudioTrack track) =>
        track.Kind == AudioKind.Music ? Send("PlayMusic", track.Id) : Send("PlaySfx", track.Id);
    [RelayCommand] private Task TogglePause() => Send(IsPlaying ? "PauseMusic" : "ResumeMusic");
    [RelayCommand] private Task Stop() => Send("StopMusic", (string?)null);

    [RelayCommand]
    private async Task RemoveTrack(AudioTrack track)
    {
        if (_room.Dialogs.Confirm($"Tirar {track.Name} da lista?"))
            await Send("RemoveTrack", track.Id);
    }

    private async Task UploadAsync(AudioKind kind)
    {
        var files = _room.Dialogs.PickAudioFiles();
        if (files.Count == 0)
            return;
        IsUploading = true;
        var failures = new List<string>();
        foreach (var file in files)
        {
            try
            {
                await _room.Client.UploadAudioAsync(file, kind);
            }
            catch (Exception error)
            {
                failures.Add($"{Path.GetFileName(file)}: {RoomClient.Describe(error)}");
            }
        }
        IsUploading = false;

        // Só no fim, para o sucesso de um arquivo não apagar o erro de outro.
        if (failures.Count > 0)
            _room.ShowError("Não enviei " + string.Join(" · ", failures));
    }

    private void SendOptions(bool loop, double volume)
    {
        if (_room.IsMaster && (loop != _music.Loop || Math.Abs(volume - _music.Volume) > 0.001))
            _ = Send("SetMusicOptions", loop, volume);
    }

    private Task Send(string method, params object?[] arguments) =>
        _room.TryAsync(client => client.SendAsync(method, arguments));

    private void SaveVolumes()
    {
        _player.Mixer.SetLocalVolumes(MusicVolume, EffectVolume);
        // Só em memória: arrastar o controle gravaria o arquivo dezenas de vezes por segundo.
        _settings.MusicVolume = MusicVolume;
        _settings.EffectVolume = EffectVolume;
    }
}
