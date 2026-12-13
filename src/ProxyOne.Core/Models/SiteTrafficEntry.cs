namespace ProxyOne.Core.Models;

public sealed class SiteTrafficEntry
{
    public string UserName { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public DateTime Day { get; set; }
    public long Connections { get; set; }
    public long Blocked { get; set; }
    public long BytesUp { get; set; }
    public long BytesDown { get; set; }
    public DateTime LastSeen { get; set; }
    public long TotalBytes => BytesUp + BytesDown;
}
