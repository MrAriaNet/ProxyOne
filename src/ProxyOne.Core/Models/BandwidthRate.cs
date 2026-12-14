namespace ProxyOne.Core.Models;

/// <summary>
/// Account speed caps are stored as bytes per second.
/// The editors speak in kilobytes per second, and -1 means unlimited.
/// </summary>
public static class BandwidthRate
{
    public const long BytesPerKilobyte = 1024;

    public static long FromKilobytesPerSecond(long kilobytesPerSecond)
    {
        if (kilobytesPerSecond <= 0)
        {
            return -1;
        }

        var maxKilobytes = long.MaxValue / BytesPerKilobyte;
        if (kilobytesPerSecond > maxKilobytes)
        {
            kilobytesPerSecond = maxKilobytes;
        }

        return kilobytesPerSecond * BytesPerKilobyte;
    }

    public static long ToKilobytesPerSecond(long bytesPerSecond)
    {
        if (bytesPerSecond <= 0)
        {
            return -1;
        }

        var kilobytes = (bytesPerSecond + (BytesPerKilobyte / 2)) / BytesPerKilobyte;
        return kilobytes < 1 ? 1 : kilobytes;
    }
}

/// <summary>
/// Writes only the limits the operator chose to change.
/// </summary>
public sealed class AccountLimitPatch
{
    public bool SetMaxClients { get; init; }
    public int MaxClients { get; init; } = -1;
    public bool SetMaxConnections { get; init; }
    public int MaxConnections { get; init; } = -1;
    public bool SetBandwidth { get; init; }
    public long BandwidthKilobytesPerSecond { get; init; } = -1;
    public bool SetMaxUpload { get; init; }
    public long MaxUploadMegabytes { get; init; } = -1;
    public bool SetMaxDownload { get; init; }
    public long MaxDownloadMegabytes { get; init; } = -1;

    public bool HasChanges =>
        SetMaxClients || SetMaxConnections || SetBandwidth || SetMaxUpload || SetMaxDownload;

    public void ApplyTo(Account account)
    {
        if (SetMaxClients)
        {
            account.MaxConcurrentClients = MaxClients < 0 ? -1 : MaxClients;
        }

        if (SetMaxConnections)
        {
            account.MaxConnections = MaxConnections < 0 ? -1 : MaxConnections;
        }

        if (SetBandwidth)
        {
            account.BandwidthBytesPerSecond = BandwidthRate.FromKilobytesPerSecond(BandwidthKilobytesPerSecond);
        }

        if (SetMaxUpload)
        {
            account.MaxUploadBytes = TrafficQuota.FromMegabytes(MaxUploadMegabytes);
        }

        if (SetMaxDownload)
        {
            account.MaxDownloadBytes = TrafficQuota.FromMegabytes(MaxDownloadMegabytes);
        }
    }
}
