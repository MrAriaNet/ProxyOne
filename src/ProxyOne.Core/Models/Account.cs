namespace ProxyOne.Core.Models;

public sealed class Account
{
    public int Id { get; set; }
    public bool Enabled { get; set; } = true;
    public string UserName { get; set; } = string.Empty;
    public string PasswordProtected { get; set; } = string.Empty;
    public AuthType AuthType { get; set; } = AuthType.UserPassword;
    public string IpAddress { get; set; } = string.Empty;
    public string IpRangeStart { get; set; } = string.Empty;
    public string IpRangeEnd { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public bool IsGroup { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public int MaxConnections { get; set; } = -1;
    public int MaxConcurrentClients { get; set; } = 1;
    public long BandwidthBytesPerSecond { get; set; } = -1;
    /// <summary>Bytes. -1 inherits the group allowance, or is unlimited when the group has none. 0 blocks uploads.</summary>
    public long MaxUploadBytes { get; set; } = -1;
    /// <summary>Bytes. -1 inherits the group allowance, or is unlimited when the group has none. 0 blocks downloads.</summary>
    public long MaxDownloadBytes { get; set; } = -1;
    public ProxyServices AllowedServices { get; set; } = ProxyServices.All;
    public string WebFilterName { get; set; } = string.Empty;
    public string TimeScheduleName { get; set; } = string.Empty;
    public DateTime? AutoDisableAt { get; set; }
    public long BytesUploaded { get; set; }
    public long BytesDownloaded { get; set; }
}
