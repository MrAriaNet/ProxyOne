using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;

namespace ProxyOne.Core.Tests;

public class WebFilterAndScheduleTests
{
    [Fact]
    public void ForbiddenSiteIsBlocked()
    {
        var rule = new WebFilterRule
        {
            SiteMode = SiteFilterMode.ForbiddenSites,
            Sites = "*.blocked.test;evil.com"
        };

        Assert.False(WebFilterEngine.IsHostAllowed(rule, "www.blocked.test"));
        Assert.True(WebFilterEngine.IsHostAllowed(rule, "allowed.test"));
    }

    [Fact]
    public void ExtensionFilterBlocksDownloads()
    {
        var rule = new WebFilterRule
        {
            SiteMode = SiteFilterMode.ForbiddenSites,
            ForbiddenUrlExtensions = "exe;zip"
        };

        Assert.False(WebFilterEngine.IsUrlAllowed(rule, "http://files.test/setup.exe"));
        Assert.True(WebFilterEngine.IsUrlAllowed(rule, "http://files.test/readme.txt"));
    }

    [Fact]
    public void ScheduleAllowsOnlyConfiguredWindow()
    {
        var rule = new TimeScheduleRule
        {
            Monday = new DayTimeRange
            {
                Enabled = true,
                Start = new TimeSpan(9, 0, 0),
                End = new TimeSpan(17, 0, 0)
            }
        };

        var mondayMorning = new DateTime(2026, 12, 14, 10, 0, 0); // Monday
        var mondayNight = new DateTime(2026, 12, 14, 20, 0, 0);
        Assert.True(TimeScheduleEngine.IsAllowed(rule, mondayMorning));
        Assert.False(TimeScheduleEngine.IsAllowed(rule, mondayNight));
    }
}
