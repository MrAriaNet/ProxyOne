namespace ProxyOne.Core.Models;

public sealed class WebFilterRule
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public SiteFilterMode SiteMode { get; set; } = SiteFilterMode.ForbiddenSites;
    public string Sites { get; set; } = string.Empty;
    public string ForbiddenUrlExtensions { get; set; } = string.Empty;
    public string ForbiddenContent { get; set; } = string.Empty;
}
