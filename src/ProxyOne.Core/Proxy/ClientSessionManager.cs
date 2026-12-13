using System.Collections.Concurrent;

namespace ProxyOne.Core.Proxy;

public sealed class ClientSlot
{
    public string UserName { get; init; } = string.Empty;
    public string ClientIp { get; init; } = string.Empty;
    public int OpenConnections { get; set; }
    public DateTime LastActivityUtc { get; set; } = DateTime.UtcNow;
    public DateTime? IdleDeadlineUtc { get; set; }
}

public sealed class ClientSessionManager
{
    private readonly ConcurrentDictionary<string, List<ClientSlot>> _slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private int _idleGraceSeconds = 60;

    public event Action? Changed;

    public void Configure(int idleGraceSeconds)
    {
        _idleGraceSeconds = Math.Max(0, idleGraceSeconds);
    }

    public IReadOnlyList<ClientSlot> Snapshot
    {
        get
        {
            Sweep();
            lock (_sync)
            {
                return _slots.Values.SelectMany(x => x).Select(Clone).ToArray();
            }
        }
    }

    public bool TryAcquire(string userName, string clientIp, int maxConcurrentClients, out string reason)
    {
        Sweep();
        reason = string.Empty;
        if (maxConcurrentClients < 0)
        {
            maxConcurrentClients = int.MaxValue;
        }

        if (maxConcurrentClients == 0)
        {
            reason = "Account already in use";
            return false;
        }

        lock (_sync)
        {
            var list = _slots.GetOrAdd(userName, _ => new List<ClientSlot>());
            var existing = list.FirstOrDefault(s =>
                string.Equals(s.ClientIp, clientIp, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.OpenConnections++;
                existing.LastActivityUtc = DateTime.UtcNow;
                existing.IdleDeadlineUtc = null;
                Changed?.Invoke();
                return true;
            }

            if (list.Count >= maxConcurrentClients)
            {
                reason = "Account already in use";
                return false;
            }

            list.Add(new ClientSlot
            {
                UserName = userName,
                ClientIp = clientIp,
                OpenConnections = 1,
                LastActivityUtc = DateTime.UtcNow
            });
            Changed?.Invoke();
            return true;
        }
    }

    public void Release(string userName, string clientIp)
    {
        lock (_sync)
        {
            if (!_slots.TryGetValue(userName, out var list))
            {
                return;
            }

            var existing = list.FirstOrDefault(s =>
                string.Equals(s.ClientIp, clientIp, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                return;
            }

            existing.OpenConnections = Math.Max(0, existing.OpenConnections - 1);
            existing.LastActivityUtc = DateTime.UtcNow;
            if (existing.OpenConnections == 0)
            {
                existing.IdleDeadlineUtc = DateTime.UtcNow.AddSeconds(_idleGraceSeconds);
            }

            Changed?.Invoke();
        }
    }

    public void ForceRelease(string userName, string? clientIp = null)
    {
        lock (_sync)
        {
            if (!_slots.TryGetValue(userName, out var list))
            {
                return;
            }

            if (clientIp is null)
            {
                list.Clear();
            }
            else
            {
                list.RemoveAll(s => string.Equals(s.ClientIp, clientIp, StringComparison.OrdinalIgnoreCase));
            }

            if (list.Count == 0)
            {
                _slots.TryRemove(userName, out _);
            }

            Changed?.Invoke();
        }
    }

    public void Sweep()
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            var changed = false;
            foreach (var pair in _slots.ToArray())
            {
                pair.Value.RemoveAll(s =>
                    s.OpenConnections <= 0 &&
                    s.IdleDeadlineUtc.HasValue &&
                    s.IdleDeadlineUtc.Value <= now);
                if (pair.Value.Count == 0)
                {
                    _slots.TryRemove(pair.Key, out _);
                    changed = true;
                }
            }

            if (changed)
            {
                Changed?.Invoke();
            }
        }
    }

    private static ClientSlot Clone(ClientSlot slot) => new()
    {
        UserName = slot.UserName,
        ClientIp = slot.ClientIp,
        OpenConnections = slot.OpenConnections,
        LastActivityUtc = slot.LastActivityUtc,
        IdleDeadlineUtc = slot.IdleDeadlineUtc
    };
}
