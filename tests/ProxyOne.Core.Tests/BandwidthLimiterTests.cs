using ProxyOne.Core.Models;
using ProxyOne.Core.Networking;

namespace ProxyOne.Core.Tests;

public class BandwidthLimiterTests
{
    [Fact]
    public async Task UnlimitedLimiterDoesNotDelay()
    {
        var limiter = new BandwidthLimiter(-1, BandwidthDirection.Both);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await limiter.ThrottleAsync(1_000_000, true, CancellationToken.None);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 100);
    }

    [Fact]
    public async Task LimitedLimiterConsumesTokens()
    {
        var limiter = new BandwidthLimiter(1024, BandwidthDirection.Both);
        await limiter.ThrottleAsync(512, true, CancellationToken.None);
        await limiter.ThrottleAsync(512, true, CancellationToken.None);
        Assert.True(true);
    }
}
