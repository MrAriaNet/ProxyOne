using ProxyOne.Core.Models;

namespace ProxyOne.Core.Networking;

public sealed class BandwidthLimiter
{
    private readonly object _sync = new();
    private readonly long _bytesPerSecond;
    private readonly BandwidthDirection _direction;
    private double _tokens;
    private DateTime _lastRefill = DateTime.UtcNow;

    public BandwidthLimiter(long bytesPerSecond, BandwidthDirection direction)
    {
        _bytesPerSecond = bytesPerSecond;
        _direction = direction;
        _tokens = bytesPerSecond > 0 ? bytesPerSecond : double.MaxValue;
    }

    public bool IsUnlimited => _bytesPerSecond <= 0;

    public async Task ThrottleAsync(int byteCount, bool isDownload, CancellationToken cancellationToken)
    {
        if (IsUnlimited || byteCount <= 0)
        {
            return;
        }

        if (_direction == BandwidthDirection.Download && !isDownload)
        {
            return;
        }

        if (_direction == BandwidthDirection.Upload && isDownload)
        {
            return;
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan delay;
            lock (_sync)
            {
                Refill();
                if (_tokens >= byteCount)
                {
                    _tokens -= byteCount;
                    return;
                }

                var missing = byteCount - _tokens;
                delay = TimeSpan.FromSeconds(missing / _bytesPerSecond);
                if (delay < TimeSpan.FromMilliseconds(1))
                {
                    delay = TimeSpan.FromMilliseconds(1);
                }
            }

            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Refill()
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _lastRefill).TotalSeconds;
        if (elapsed <= 0)
        {
            return;
        }

        _tokens = Math.Min(_bytesPerSecond, _tokens + elapsed * _bytesPerSecond);
        _lastRefill = now;
    }
}
