using System.Security.Cryptography;
using Madfire.Core.Contracts;

namespace Madfire.Server;

/// <summary>
/// Guarda os áudios pelo hash do conteúdo: o mesmo arquivo não ocupa espaço duas vezes e o
/// nome no disco nunca vem do usuário.
/// </summary>
public sealed class AudioStorage(string directory)
{
    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellation)
    {
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            string hash;
            await using (var file = File.Create(temporary))
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellation)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellation);
                }
                hash = Convert.ToHexStringLower(sha.GetHashAndReset());
            }

            var target = PathFor(hash, extension);
            if (!File.Exists(target))
                File.Move(temporary, target);
            return hash;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public string PathFor(string hash, string extension) => Path.Combine(directory, hash + extension);

    public static bool IsSupported(string? extension) =>
        extension is not null && RoomProtocol.AudioExtensions.Contains(extension);
}
