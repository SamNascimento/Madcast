using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Madcast.Core.Contracts;
using Madcast.Core.Rooms;

namespace Madcast.App.Services;

/// <param name="Code">Código que identifica a mesa; veja <see cref="RoomKey.CodeFor"/>.</param>
public sealed record RoomEndpoint(Uri Address, string? Code);

public static class RoomAddress
{
    private const string Example = "192.168.0.10:7777#ABCD-EFGH-JKMN-PQRS";

    public static string Format(string host, int port, string code) => $"{host}:{port}#{code}";

    /// <summary>
    /// Aceita "192.168.0.10:7777#CODIGO". A porta pode faltar, e o código só pode faltar em mesas
    /// deste computador: sem ele não há como saber quem respondeu do outro lado.
    /// </summary>
    public static RoomEndpoint Parse(string text)
    {
        var parts = text.Trim().Split('#', 2);
        var address = ParseAddress(parts[0].Trim());
        if (parts.Length == 2)
        {
            var code = RoomKey.NormalizeCode(parts[1])
                ?? throw new RoomException(ErrorCodes.InvalidInput, $"O código depois do # está incompleto. Exemplo: {Example}");
            return new RoomEndpoint(address, code);
        }
        if (!address.IsLoopback)
            throw new RoomException(ErrorCodes.InvalidInput, $"Falta o código da mesa. Peça ao mestre o endereço completo, como {Example}");
        return new RoomEndpoint(address, null);
    }

    private static Uri ParseAddress(string text)
    {
        var hasScheme = text.Contains("://", StringComparison.Ordinal);
        if (text.Length == 0
            || !Uri.TryCreate(hasScheme ? text : "https://" + text, UriKind.Absolute, out var uri)
            || uri.Scheme != "https"
            || uri.Host.Length == 0)
            throw new RoomException(ErrorCodes.InvalidInput, $"Endereço inválido. Exemplo: {Example}");

        // Sem porta explícita, cairia na 443, que só faz sentido para quem digitou uma URL completa.
        var hasPort = text[(hasScheme ? text.IndexOf("://", StringComparison.Ordinal) + 3 : 0)..]
            .Split('/')[0].Split(']')[^1].Contains(':');
        return new UriBuilder(uri.Scheme, uri.Host, hasPort || hasScheme ? uri.Port : RoomProtocol.DefaultPort).Uri;
    }

    /// <summary>Endereço IPv4 deste computador na rede, para o mestre passar aos jogadores.</summary>
    public static string? FindLocalNetworkAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            // Adaptadores virtuais (WSL, Docker) não têm gateway; o da rede de verdade tem.
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
}
