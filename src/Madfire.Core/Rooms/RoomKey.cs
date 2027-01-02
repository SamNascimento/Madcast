using System.Security.Cryptography;
using System.Text;

namespace Madfire.Core.Rooms;

/// <summary>
/// O que se deriva da chave pública de uma mesa. A chave é a do certificado TLS, então quem
/// atende a conexão precisa provar que é dono dela.
/// </summary>
public static class RoomKey
{
    // Sem I, L, O, 0 e 1 parecidos demais entre si para ditar ou copiar à mão.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int CodeLength = 16;

    /// <summary>
    /// Código que vai junto do endereço, para o app saber se chegou à mesa certa. São cerca de
    /// 79 bits: fabricar outra chave com o mesmo código não é viável.
    /// </summary>
    public static string CodeFor(ReadOnlySpan<byte> publicKey)
    {
        var value = new System.Numerics.BigInteger(SHA256.HashData(publicKey), isUnsigned: true, isBigEndian: true);
        var code = new StringBuilder();
        for (var i = 0; i < CodeLength; i++)
        {
            if (i > 0 && i % 4 == 0)
                code.Append('-');
            value = System.Numerics.BigInteger.DivRem(value, Alphabet.Length, out var digit);
            code.Append(Alphabet[(int)digit]);
        }
        return code.ToString();
    }

    /// <summary>Aceita o código em minúsculas e sem os traços. Nulo se não tiver o formato certo.</summary>
    public static string? NormalizeCode(string text)
    {
        var letters = text.ToUpperInvariant().Where(c => c != '-' && !char.IsWhiteSpace(c)).ToArray();
        if (letters.Length != CodeLength || !letters.All(Alphabet.Contains))
            return null;
        return string.Join('-', letters.Chunk(4).Select(group => new string(group)));
    }

    /// <summary>
    /// Identidade do jogador nesta mesa. Cada mesa recebe uma diferente, então o dono de uma não
    /// consegue se passar pelo jogador em outra. O segredo nunca sai do computador.
    /// </summary>
    public static string DeriveIdentity(string clientSecret, ReadOnlySpan<byte> publicKey) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(clientSecret), publicKey));
}
