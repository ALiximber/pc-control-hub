using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace PcControlServer.Services;

public sealed class WebSocketConnectionManager
{
    private sealed class ClientSession : IDisposable
    {
        public WebSocket Socket { get; }
        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public ClientSession(WebSocket socket)
        {
            Socket = socket;
        }

        public void Dispose()
        {
            SendLock.Dispose();
        }
    }

    private readonly ConcurrentDictionary<string, ClientSession> _clients = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public bool HasConnectedClients => !_clients.IsEmpty;

    public int ConnectedCount => _clients.Count;

    public string Register(WebSocket socket)
    {
        string id = Guid.NewGuid().ToString("N");
        _clients[id] = new ClientSession(socket);
        return id;
    }

    public async Task UnregisterAsync(string id)
    {
        if (_clients.TryRemove(id, out ClientSession? session))
        {
            try
            {
                if (session.Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    await session.Socket.CloseAsync(
                        WebSocketCloseStatus.NormalClosure,
                        "Session closed",
                        CancellationToken.None);
                }
            }
            catch
            {
                // Socket may already be aborted
            }
            finally
            {
                session.Socket.Dispose();
                session.Dispose();
            }
        }
    }

    public async Task SendToClientAsync<T>(string connectionId, T payload, CancellationToken ct = default)
    {
        if (!_clients.TryGetValue(connectionId, out ClientSession? session))
        {
            return;
        }

        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        await SendRawAsync(connectionId, session, bytes, ct);
    }

    public async Task BroadcastAsync<T>(T payload, CancellationToken ct = default)
    {
        if (_clients.IsEmpty)
        {
            return;
        }

        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        List<Task> tasks = new(_clients.Count);
        foreach (var kvp in _clients)
        {
            tasks.Add(SendRawAsync(kvp.Key, kvp.Value, bytes, ct));
        }

        await Task.WhenAll(tasks);
    }

    public async Task CloseAllAsync()
    {
        string[] ids = _clients.Keys.ToArray();
        foreach (string id in ids)
        {
            await UnregisterAsync(id);
        }
    }

    private async Task SendRawAsync(string id, ClientSession session, byte[] bytes, CancellationToken ct)
    {
        if (session.Socket.State != WebSocketState.Open)
        {
            await UnregisterAsync(id);
            return;
        }

        bool lockTaken = false;
        try
        {
            await session.SendLock.WaitAsync(ct);
            lockTaken = true;

            if (session.Socket.State == WebSocketState.Open)
            {
                await session.Socket.SendAsync(
                    new ArraySegment<byte>(bytes),
                    WebSocketMessageType.Text,
                    endOfMessage: true,
                    ct);
            }
        }
        catch
        {
            if (lockTaken)
            {
                session.SendLock.Release();
                lockTaken = false;
            }
            await UnregisterAsync(id);
        }
        finally
        {
            if (lockTaken)
            {
                try
                {
                    session.SendLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Already disposed during unregister
                }
            }
        }
    }
}
