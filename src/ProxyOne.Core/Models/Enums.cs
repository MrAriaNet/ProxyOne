namespace ProxyOne.Core.Models;

[Flags]
public enum ProxyServices
{
    None = 0,
    Http = 1,
    Socks = 2,
    Ftp = 4,
    Mail = 8,
    PortMap = 16,
    All = Http | Socks | Ftp | Mail | PortMap
}

public enum AuthType
{
    IpAddress = 0,
    IpRange = 1,
    MacAddress = 2,
    UserPassword = 3,
    IpAndUserPassword = 4,
    MacAndUserPassword = 5,
    IpAndMac = 6
}

public enum PermitMode
{
    PermitAll = 0,
    PermitOnly = 1
}

public enum SiteFilterMode
{
    ForbiddenSites = 0,
    PermittedSites = 1
}

public enum GroupSitePolicy
{
    AllowAllExceptBlocked = 0,
    BlockAllExceptAllowed = 1
}

public enum BandwidthDirection
{
    Both = 0,
    Download = 1,
    Upload = 2
}

public enum ParentProxyType
{
    None = 0,
    Http = 1,
    Socks5 = 2
}

public enum AccessDecision
{
    Allow = 0,
    Deny = 1,
    NeedAuth = 2,
    Busy = 3,
    ScheduleBlocked = 4,
    FilterBlocked = 5,
    ConnectionLimit = 6,
    Disabled = 7,
    QuotaExceeded = 8
}
