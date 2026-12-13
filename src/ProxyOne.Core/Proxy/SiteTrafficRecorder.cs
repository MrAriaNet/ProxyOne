using ProxyOne.Core.Models;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

/// <summary>
/// Collects per-user, per-site traffic in memory and writes it to the database in batches,
/// so a busy browser opening dozens of connections does not hit SQLite for each one.
/// </summary>
public sealed class SiteTrafficRecorder : IDisposable
{
    private readonly DataStore _store;
    private readonly AccessLog _log;
    private readonly Dictionary<(string User, string Host, DateTime Day), SiteTrafficEntry> _pending = new();
    private readonly object _pendingSync = new();
    private readonly object _flushSync = new();
    private readonly Timer _timer;

    public SiteTrafficRecorder(DataStore store, AccessLog log, TimeSpan? flushInterval = null)
    {
        _store = store;
        _log = log;
        var interval = flushInterval ?? TimeSpan.FromSeconds(10);
        _timer = new Timer(_ => Flush(), null, interval, interval);
    }

    public static string LogName(string userName, string clientIp) =>
        string.IsNullOrWhiteSpace(userName) ? clientIp : userName;

    public void Attach(ConnectionTracker tracker) => tracker.Closed += OnClosed;

    public void Detach(ConnectionTracker tracker) => tracker.Closed -= OnClosed;

    public void RecordBlocked(AccessContext context, string service, string target, string reason)
    {
        var user = LogName(context.UserName, context.ClientIp);
        var host = GroupPolicyEngine.NormalizeHost(target);
        Add(user, host, connections: 0, blocked: 1, up: 0, down: 0);
        _log.WriteUser(user, $"BLOCKED  {service,-7} {target}  ip={context.ClientIp}  reason={reason}");
    }

    private void OnClosed(LiveConnection connection)
    {
        // Zero-byte connections are failed connects or blocked requests, which are logged separately.
        if (connection.BytesUp == 0 && connection.BytesDown == 0)
        {
            return;
        }

        var user = LogName(connection.UserName, connection.ClientIp);
        var host = GroupPolicyEngine.NormalizeHost(connection.Target);
        Add(user, host, connections: 1, blocked: 0, connection.BytesUp, connection.BytesDown);
        var seconds = (int)(DateTime.UtcNow - connection.StartedAt).TotalSeconds;
        _log.WriteUser(user,
            $"OK       {connection.Service,-7} {connection.Target}  ip={connection.ClientIp}  " +
            $"up={FormatBytes(connection.BytesUp)}  down={FormatBytes(connection.BytesDown)}  time={seconds}s");
    }

    private void Add(string user, string host, long connections, long blocked, long up, long down)
    {
        if (host.Length == 0)
        {
            return;
        }

        var now = DateTime.Now;
        var key = (user.ToLowerInvariant(), host, now.Date);
        lock (_pendingSync)
        {
            if (!_pending.TryGetValue(key, out var entry))
            {
                entry = new SiteTrafficEntry { UserName = user, Host = host, Day = now.Date };
                _pending[key] = entry;
            }

            entry.Connections += connections;
            entry.Blocked += blocked;
            entry.BytesUp += up;
            entry.BytesDown += down;
            entry.LastSeen = now;
        }
    }

    public void Flush()
    {
        lock (_flushSync)
        {
            List<SiteTrafficEntry> batch;
            lock (_pendingSync)
            {
                batch = _pending.Values.ToList();
                _pending.Clear();
            }

            if (batch.Count == 0)
            {
                return;
            }

            try
            {
                _store.AddSiteTraffic(batch);
            }
            catch (Exception ex)
            {
                _log.Write($"site-traffic-error err={ex.Message}");
            }
        }
    }

    public static string FormatBytes(long value)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = value;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.#} {units[unit]}";
    }

    public void Dispose()
    {
        _timer.Dispose();
        Flush();
    }
}
