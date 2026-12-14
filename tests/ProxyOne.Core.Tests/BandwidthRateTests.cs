using ProxyOne.Core.Models;

namespace ProxyOne.Core.Tests;

public class BandwidthRateTests
{
    [Theory]
    [InlineData(-1, -1)]
    [InlineData(0, -1)]
    [InlineData(1, 1024)]
    [InlineData(128, 131072)]
    public void FromKilobytesPerSecond_ConvertsSpeed(long kilobytes, long expectedBytes)
    {
        Assert.Equal(expectedBytes, BandwidthRate.FromKilobytesPerSecond(kilobytes));
    }

    [Theory]
    [InlineData(-1, -1)]
    [InlineData(0, -1)]
    [InlineData(1024, 1)]
    [InlineData(131072, 128)]
    [InlineData(1500, 1)]
    public void ToKilobytesPerSecond_RoundsToNearestKilobyte(long bytes, long expectedKilobytes)
    {
        Assert.Equal(expectedKilobytes, BandwidthRate.ToKilobytesPerSecond(bytes));
    }

    [Fact]
    public void Patch_ChangesOnlyCheckedLimits()
    {
        var account = new Account
        {
            MaxConcurrentClients = 2,
            MaxConnections = 9,
            BandwidthBytesPerSecond = 2048,
            MaxUploadBytes = 4096,
            MaxDownloadBytes = 8192
        };

        new AccountLimitPatch
        {
            SetBandwidth = true,
            BandwidthKilobytesPerSecond = 64
        }.ApplyTo(account);

        Assert.Equal(2, account.MaxConcurrentClients);
        Assert.Equal(9, account.MaxConnections);
        Assert.Equal(64 * 1024, account.BandwidthBytesPerSecond);
        Assert.Equal(4096, account.MaxUploadBytes);
        Assert.Equal(8192, account.MaxDownloadBytes);

        new AccountLimitPatch
        {
            SetMaxUpload = true,
            MaxUploadMegabytes = 10,
            SetMaxDownload = true,
            MaxDownloadMegabytes = 0
        }.ApplyTo(account);

        Assert.Equal(64 * 1024, account.BandwidthBytesPerSecond);
        Assert.Equal(10 * 1024 * 1024, account.MaxUploadBytes);
        Assert.Equal(0, account.MaxDownloadBytes);

        new AccountLimitPatch
        {
            SetMaxClients = true,
            MaxClients = -4,
            SetMaxConnections = true,
            MaxConnections = 0,
            SetBandwidth = true,
            BandwidthKilobytesPerSecond = -1
        }.ApplyTo(account);

        Assert.Equal(-1, account.MaxConcurrentClients);
        Assert.Equal(0, account.MaxConnections);
        Assert.Equal(-1, account.BandwidthBytesPerSecond);
    }
}
