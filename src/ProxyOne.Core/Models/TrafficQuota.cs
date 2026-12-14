namespace ProxyOne.Core.Models;

/// <summary>
/// Upload and download allowances are stored as bytes.
/// Editors speak in megabytes. -1 means "no allowance at this level".
/// </summary>
public static class TrafficQuota
{
    public const long BytesPerMegabyte = 1024 * 1024;

    public static long FromMegabytes(long megabytes)
    {
        if (megabytes < 0)
        {
            return -1;
        }

        if (megabytes == 0)
        {
            return 0;
        }

        var maxMegabytes = long.MaxValue / BytesPerMegabyte;
        if (megabytes > maxMegabytes)
        {
            megabytes = maxMegabytes;
        }

        return megabytes * BytesPerMegabyte;
    }

    public static long ToMegabytes(long bytes)
    {
        if (bytes < 0)
        {
            return -1;
        }

        if (bytes == 0)
        {
            return 0;
        }

        var megabytes = (bytes + (BytesPerMegabyte / 2)) / BytesPerMegabyte;
        return megabytes < 1 ? 1 : megabytes;
    }

    /// <summary>
    /// A set account allowance wins. -1 on the account inherits the group.
    /// -1 on both is unlimited.
    /// </summary>
    public static long Effective(long accountBytes, long groupBytes)
    {
        if (accountBytes >= 0)
        {
            return accountBytes;
        }

        return groupBytes >= 0 ? groupBytes : -1;
    }

    public static bool IsExhausted(long usedBytes, long maxBytes) =>
        maxBytes >= 0 && usedBytes >= maxBytes;

    public static string FormatAllowance(long usedBytes, long accountBytes, long groupBytes)
    {
        var effective = Effective(accountBytes, groupBytes);
        var cap = effective < 0 ? "∞" : FormatBytes(effective);
        var inherited = accountBytes < 0 && effective >= 0 ? " group" : string.Empty;
        return FormatBytes(Math.Max(0, usedBytes)) + " / " + cap + inherited;
    }

    public static string FormatBytes(long value)
    {
        if (value < 0)
        {
            return "∞";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = value;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{size:0} B" : $"{size:0.#} {units[unit]}";
    }
}
