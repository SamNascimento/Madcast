using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Madcast.Core.Rooms;
using Microsoft.AspNetCore.Http.Connections.Client;

namespace Madcast.App.Services;

/// <summary>
/// Decide se o servidor é a mesa esperada. A chave aceita primeiro vale para todas as conexões
/// seguintes, então ninguém troca de lugar com a mesa no meio do caminho.
/// </summary>
/// <param name="code">Código do endereço; nulo aceita a primeira chave, só para mesas deste computador.</param>
public sealed class RoomTrust(string? code)
{
    private readonly Lock _gate = new();
    private byte[]? _publicKey;

    /// <summary>O servidor respondeu, mas com a chave de outra mesa.</summary>
    public bool WasRejected { get; private set; }

    /// <summary>Chave que o servidor provou ter. Só existe depois da primeira conexão.</summary>
    public byte[] PublicKey
    {
        get
        {
            lock (_gate)
                return _publicKey ?? throw new InvalidOperationException("No TLS connection was made yet.");
        }
    }

    public SocketsHttpHandler CreateHandler() => new()
    {
        // Seguir um redirecionamento levaria a senha e a sessão para um servidor não conferido.
        AllowAutoRedirect = false,
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, certificate, _, _) => Accept(certificate),
        },
    };

    public void Configure(HttpConnectionOptions options)
    {
        options.HttpMessageHandlerFactory = _ => CreateHandler();
        options.WebSocketConfiguration = socket =>
            socket.RemoteCertificateValidationCallback = (_, certificate, _, _) => Accept(certificate);
    }

    private bool Accept(X509Certificate? certificate)
    {
        if (certificate is null)
            return false;
        using var copy = new X509Certificate2(certificate);
        var publicKey = copy.PublicKey.ExportSubjectPublicKeyInfo();
        lock (_gate)
        {
            // O TLS já garantiu que o servidor tem a chave privada; falta saber se é a chave certa.
            var isExpected = _publicKey is null
                ? code is null || RoomKey.CodeFor(publicKey) == code
                : _publicKey.AsSpan().SequenceEqual(publicKey);
            if (isExpected)
                _publicKey = publicKey;
            else
                WasRejected = true;
            return isExpected;
        }
    }
}
