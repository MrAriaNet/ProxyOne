using System.Collections.Concurrent;
using System.Net.Sockets;

namespace ProxyOne.Core.Proxy;

public sealed class LiveConnection
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string UserName { get; init; } = string.Empty;
    public string ClientIp { get; init; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Service { get; init; } = string.Empty;
    public long BytesUp { get; set; }
    public long BytesDown { get; set; }
    public DateTime StartedAt { get; init; } = DateTime.UtcNow;
    public TcpClient? Client { get; init; }
    public TcpClient? Remote { get; set; }
    public CancellationTokenSource Cancellation { get; init; } = new();
}

public sealed class ConnectionTracker
{
    private readonly ConcurrentDictionary<Guid, LiveConnection> _connections = new();

    public event Action? Changed;
    public event Action<LiveConnection>? Closed;

    public IReadOnlyCollection<LiveConnection> Snapshot => _connections.Values.ToArray();

    public int Count => _connections.Count;

    public LiveConnection Register(LiveConnection connection)
    {
        _connections[connection.Id] = connection;
        Changed?.Invoke();
        return connection;
    }

    public void Unregister(Guid id)
    {
        if (_connections.TryRemove(id, out var connection))
        {
            try { connection.Cancellation.Cancel(); } catch { /* ignore */ }
            try { connection.Client?.Close(); } catch { /* ignore */ }
            try { connection.Remote?.Close(); } catch { /* ignore */ }
            try { Closed?.Invoke(connection); } catch { /* ignore */ }
            Changed?.Invoke();
        }
    }

    public void Disconnect(Guid id) => Unregister(id);

    public void DisconnectUser(string userName, string? clientIp = null)
    {
        foreach (var connection in _connections.Values)
        {
            if (!string.Equals(connection.UserName, userName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (clientIp is not null &&
                !string.Equals(connection.ClientIp, clientIp, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Unregister(connection.Id);
        }
    }

    public int CountForAccount(string userName) =>
        _connections.Values.Count(c =>
            string.Equals(c.UserName, userName, StringComparison.OrdinalIgnoreCase));

    public void Clear()
    {
        foreach (var id in _connections.Keys.ToArray())
        {
            Unregister(id);
        }
    }
}
