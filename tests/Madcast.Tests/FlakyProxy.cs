using System.Net;
using System.Net.Sockets;

namespace Madcast.Tests;

/// <summary>Fica entre o app e a mesa e simula a internet caindo e voltando.</summary>
internal sealed class FlakyProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly int _targetPort;
    private readonly List<TcpClient> _connections = [];
    private readonly Task _accepting;
    private bool _isDown;

    public FlakyProxy(int targetPort)
    {
        _targetPort = targetPort;
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public Uri Address => new($"https://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");

    public void GoDown()
    {
        lock (_connections)
        {
            _isDown = true;
            CloseAll();
        }
    }

    public void ComeBack()
    {
        lock (_connections)
            _isDown = false;
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        lock (_connections)
            CloseAll();
        await _accepting;
    }

    private void CloseAll()
    {
        foreach (var connection in _connections)
            connection.Dispose();
        _connections.Clear();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var incoming = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                lock (_connections)
                {
                    if (_isDown)
                    {
                        incoming.Dispose();
                        continue;
                    }
                    _connections.Add(incoming);
                }
                _ = ForwardAsync(incoming);
            }
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException)
        {
            // O teste terminou.
        }
    }

    private async Task ForwardAsync(TcpClient incoming)
    {
        try
        {
            using var outgoing = new TcpClient();
            await outgoing.ConnectAsync(IPAddress.Loopback, _targetPort).ConfigureAwait(false);
            await Task.WhenAny(
                incoming.GetStream().CopyToAsync(outgoing.GetStream()),
                outgoing.GetStream().CopyToAsync(incoming.GetStream())).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Conexão derrubada de propósito.
        }
        incoming.Dispose();
    }
}
