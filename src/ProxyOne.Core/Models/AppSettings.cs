namespace ProxyOne.Core.Models;

public sealed class ServiceEndpoint
{
    public bool Enabled { get; set; } = true;
    public string BindAddress { get; set; } = "0.0.0.0";
    public int Port { get; set; }
}

public sealed class AppSettings
{
    public PermitMode PermitMode { get; set; } = PermitMode.PermitAll;
    public ServiceEndpoint Http { get; set; } = new() { Port = 808 };
    public ServiceEndpoint Socks { get; set; } = new() { Port = 1080 };
    public ServiceEndpoint Ftp { get; set; } = new() { Port = 2121 };
    public ServiceEndpoint Smtp { get; set; } = new() { Port = 25 };
    public ServiceEndpoint Pop3 { get; set; } = new() { Port = 110 };
    public bool EnableSocks4 { get; set; } = true;
    public string DefaultSmtpHost { get; set; } = string.Empty;
    public int DefaultSmtpPort { get; set; } = 25;
    public string DefaultPop3Host { get; set; } = string.Empty;
    public int DefaultPop3Port { get; set; } = 110;
    public ParentProxyType ParentProxyType { get; set; } = ParentProxyType.None;
    public string ParentProxyHost { get; set; } = string.Empty;
    public int ParentProxyPort { get; set; } = 808;
    public string ParentProxyUser { get; set; } = string.Empty;
    public string ParentProxyPasswordProtected { get; set; } = string.Empty;
    public bool CacheEnabled { get; set; }
    public string CachePath { get; set; } = string.Empty;
    public long CacheMaxBytes { get; set; } = 200L * 1024 * 1024;
    public int CacheTtlMinutes { get; set; } = 60;
    public BandwidthDirection BandwidthDirection { get; set; } = BandwidthDirection.Both;
    public bool RemoteAdminEnabled { get; set; }
    public int AdminPort { get; set; } = 88;
    public string AdminPasswordProtected { get; set; } = string.Empty;
    public bool ProtectAccountManager { get; set; }
    public string AccountManagerPasswordProtected { get; set; } = string.Empty;
    public bool RequirePasswordOnStartup { get; set; }
    public string StartupPasswordProtected { get; set; } = string.Empty;
    public int IdleGraceSeconds { get; set; } = 60;
    public bool StartWithWindows { get; set; }
    public bool AccessLogEnabled { get; set; } = true;
    public List<PortMapRule> PortMaps { get; set; } = new();
}
