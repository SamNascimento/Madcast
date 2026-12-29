using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Madcast.App.Services;

public sealed record SavedRoom(string Id, string Name, string System, DateTimeOffset LastOpened, bool HasPassword = false);

/// <summary>Preferências e mesas deste computador.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private string _directory = "";

    public string Nick { get; set; } = "";
    public string LastAddress { get; set; } = "";
    public double MusicVolume { get; set; } = 0.8;
    public double EffectVolume { get; set; } = 0.8;

    /// <summary>Identifica este computador nas mesas. Quem copiar isto pode se passar por você nelas.</summary>
    public string ClientSecret { get; set; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public List<SavedRoom> Rooms { get; set; } = [];

    /// <param name="profile">
    /// Separa os dados de outra instância no mesmo computador, útil para testar com dois jogadores.
    /// </param>
    public static AppSettings Load(string? profile, string? rootDirectory = null)
    {
        var root = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Madcast");
        var directory = string.IsNullOrWhiteSpace(profile)
            ? root
            : Path.Combine(root, "profiles", string.Concat(profile.Where(char.IsLetterOrDigit)));

        // Duas janelas abertas juntas pela primeira vez precisam sair com a mesma identidade.
        using var fileLock = LockFile(directory);
        var file = Path.Combine(directory, "settings.json");
        AppSettings? settings = null;
        try
        {
            if (File.Exists(file))
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file));
        }
        catch (JsonException)
        {
            // Mantém o arquivo ilegível para recuperação manual em vez de sobrescrevê-lo.
            File.Copy(file, file + ".broken", overwrite: true);
        }

        settings ??= new AppSettings();
        settings._directory = directory;
        settings.Save();
        return settings;
    }

    public string RoomDirectory(string roomId) => Path.Combine(_directory, "rooms", roomId);
    public string AudioCacheDirectory => Path.Combine(_directory, "audio-cache");

    public void Save()
    {
        using var fileLock = LockFile(_directory);
        Directory.CreateDirectory(_directory);
        MergeRoomsFromDisk();

        // Grava ao lado e troca, para uma queda no meio não deixar o arquivo pela metade.
        var file = Path.Combine(_directory, "settings.json");
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, file, overwrite: true);
    }

    /// <summary>
    /// Outra janela pode ter criado mesas depois que esta leu o arquivo. Gravar só a lista daqui
    /// faria essas mesas sumirem do app.
    /// </summary>
    private void MergeRoomsFromDisk()
    {
        var file = Path.Combine(_directory, "settings.json");
        if (!File.Exists(file))
            return;
        try
        {
            var saved = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file))?.Rooms ?? [];
            Rooms = [.. Rooms.Concat(saved).GroupBy(r => r.Id).Select(g => g.MaxBy(r => r.LastOpened)!)];
        }
        catch (JsonException)
        {
            // Ilegível: Load já guardou uma cópia, e não há o que aproveitar.
        }
    }

    /// <summary>Trava entre processos, porque cada janela do Madcast é um processo separado.</summary>
    private static FileLock LockFile(string directory)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(directory).ToUpperInvariant())));
        return new FileLock(new Mutex(false, $@"Local\Madcast-{id[..32]}"));
    }

    private sealed class FileLock : IDisposable
    {
        private readonly Mutex _mutex;

        public FileLock(Mutex mutex)
        {
            _mutex = mutex;
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
                    throw new IOException("As preferências estão em uso por outra janela do Madcast.");
            }
            catch (AbandonedMutexException)
            {
                // A outra janela caiu com a trava na mão; ela passa a ser nossa.
            }
            catch
            {
                mutex.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }
}
