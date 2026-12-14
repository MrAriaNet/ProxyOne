using ProxyOne.Core.Models;

namespace ProxyOne.Core.Proxy;

/// <summary>
/// In-process usage totals. Seeded once from the database so traffic
/// transferred before this process still counts, then updated as bytes move.
/// </summary>
public sealed class TrafficLedger
{
    private readonly object _sync = new();
    private readonly Dictionary<int, Usage> _byAccount = new();

    public void Seed(int accountId, long upload, long download)
    {
        if (accountId <= 0)
        {
            return;
        }

        lock (_sync)
        {
            if (_byAccount.ContainsKey(accountId))
            {
                return;
            }

            _byAccount[accountId] = new Usage
            {
                Upload = Math.Max(0, upload),
                Download = Math.Max(0, download)
            };
        }
    }

    public (long Upload, long Download) Read(int accountId)
    {
        lock (_sync)
        {
            if (!_byAccount.TryGetValue(accountId, out var usage))
            {
                return (0, 0);
            }

            return (usage.Upload, usage.Download);
        }
    }

    public long Add(int accountId, bool download, long bytes)
    {
        if (accountId <= 0 || bytes <= 0)
        {
            return download ? Read(accountId).Download : Read(accountId).Upload;
        }

        lock (_sync)
        {
            if (!_byAccount.TryGetValue(accountId, out var usage))
            {
                usage = new Usage();
                _byAccount[accountId] = usage;
            }

            if (download)
            {
                usage.Download += bytes;
                return usage.Download;
            }

            usage.Upload += bytes;
            return usage.Upload;
        }
    }

    private sealed class Usage
    {
        public long Upload;
        public long Download;
    }
}

/// <summary>
/// The allowance that applies to one connection. Charging past it closes that connection.
/// </summary>
public sealed class TrafficBudget
{
    private readonly TrafficLedger _ledger;

    public TrafficBudget(TrafficLedger ledger, int accountId, long maxUploadBytes, long maxDownloadBytes)
    {
        _ledger = ledger;
        AccountId = accountId;
        MaxUploadBytes = maxUploadBytes;
        MaxDownloadBytes = maxDownloadBytes;
    }

    public int AccountId { get; }
    public long MaxUploadBytes { get; }
    public long MaxDownloadBytes { get; }

    public bool Charge(bool download, long bytes, LiveConnection? live)
    {
        var total = _ledger.Add(AccountId, download, bytes);
        var max = download ? MaxDownloadBytes : MaxUploadBytes;
        if (!TrafficQuota.IsExhausted(total, max))
        {
            return true;
        }

        if (live is not null)
        {
            try { live.Cancellation.Cancel(); } catch { /* already closed */ }
            try { live.Remote?.Close(); } catch { /* already closed */ }
            try { live.Client?.Close(); } catch { /* already closed */ }
        }

        return false;
    }
}
