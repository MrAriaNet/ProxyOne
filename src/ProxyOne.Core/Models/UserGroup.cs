namespace ProxyOne.Core.Models;

public sealed class UserGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public GroupSitePolicy Policy { get; set; } = GroupSitePolicy.AllowAllExceptBlocked;
    public string AllowedSites { get; set; } = string.Empty;
    public string BlockedSites { get; set; } = string.Empty;
    /// <summary>Bytes each member may upload when that member has no own allowance. -1 means unlimited. 0 blocks uploads.</summary>
    public long MaxUploadBytes { get; set; } = -1;
    /// <summary>Bytes each member may download when that member has no own allowance. -1 means unlimited. 0 blocks downloads.</summary>
    public long MaxDownloadBytes { get; set; } = -1;
}
