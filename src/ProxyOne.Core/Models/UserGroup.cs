namespace ProxyOne.Core.Models;

public sealed class UserGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public GroupSitePolicy Policy { get; set; } = GroupSitePolicy.AllowAllExceptBlocked;
    public string AllowedSites { get; set; } = string.Empty;
    public string BlockedSites { get; set; } = string.Empty;
}
