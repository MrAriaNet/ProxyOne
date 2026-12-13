using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Tests;

public class CcProxyAccInfoReaderTests
{
    private const string SampleIni =
        """
        [System]
        UserCount=8
        AuthModel=1
        AuthType=2
        WebFilterCount=0
        TimeScheduleCount=0
        [User001]
        UserName=afkar1
        Password=950949948951
        MACAddress=
        IPAddressLow=255.255.255.255
        IPAddressHigh=255.255.255.255
        ServiceMask=254
        MaxConn=-1
        BandWidth=131072
        BandWidth2=131072
        WebFilter=-1
        TimeSchedule=-1
        EnableUserPassword=1
        EnableIPAddress=0
        EnableMACAddress=0
        Enable=1
        BelongsGroup=0
        BelongsGroupName=
        IsGroup=0
        AutoDisable=0
        DisableDateTime=2026-05-26 12:35:11
        [User002]
        UserName=unlimited
        Password=secret
        MACAddress=
        IPAddressLow=0.0.0.0
        IPAddressHigh=0.0.0.0
        ServiceMask=254
        MaxConn=-1
        BandWidth=-1
        BandWidth2=-1
        EnableUserPassword=1
        EnableIPAddress=0
        EnableMACAddress=0
        Enable=1
        AutoDisable=0
        DisableDateTime=2026-05-26 12:35:11
        [User003]
        UserName=ipuser
        Password=
        MACAddress=
        IPAddressLow=192.168.1.10
        IPAddressHigh=192.168.1.10
        ServiceMask=254
        EnableUserPassword=0
        EnableIPAddress=1
        EnableMACAddress=0
        Enable=1
        [User004]
        UserName=rangeuser
        Password=
        IPAddressLow=10.0.0.1
        IPAddressHigh=10.0.0.50
        EnableUserPassword=0
        EnableIPAddress=1
        EnableMACAddress=0
        Enable=1
        [User005]
        UserName=macuser
        Password=
        MACAddress=AABBCCDDEEFF
        EnableUserPassword=0
        EnableIPAddress=0
        EnableMACAddress=1
        Enable=1
        [User006]
        UserName=disabled
        Password=x
        EnableUserPassword=1
        Enable=0
        AutoDisable=1
        DisableDateTime=2026-12-07 20:56:12
        BandWidth=262144
        BandWidth2=131072
        ServiceMask=38
        BelongsGroupName=staff
        [User007]
        UserName=
        Password=ignored
        EnableUserPassword=1
        [User008]
        UserName=mixed
        Password=pass
        MACAddress=00-11-22-33-44-55
        IPAddressLow=192.168.0.5
        IPAddressHigh=192.168.0.5
        EnableUserPassword=1
        EnableIPAddress=1
        EnableMACAddress=1
        Enable=1
        """;

    [Fact]
    public void LooksLikeAccInfo_DetectsUserSections()
    {
        Assert.True(CcProxyAccInfoReader.LooksLikeAccInfo(SampleIni));
        Assert.False(CcProxyAccInfoReader.LooksLikeAccInfo("[{\"UserName\":\"a\"}]"));
        Assert.False(CcProxyAccInfoReader.LooksLikeAccInfo(""));
    }

    [Fact]
    public void Parse_MapsSampleShapedAccounts()
    {
        var accounts = CcProxyAccInfoReader.Parse(SampleIni);
        Assert.Equal(7, accounts.Count);

        var passwordUser = accounts.Single(a => a.UserName == "afkar1");
        Assert.True(passwordUser.Enabled);
        Assert.Equal(AuthType.UserPassword, passwordUser.AuthType);
        Assert.Equal("1230", PasswordProtector.Unprotect(passwordUser.PasswordProtected));
        Assert.Equal(string.Empty, passwordUser.IpAddress);
        Assert.Equal(131072, passwordUser.BandwidthBytesPerSecond);
        Assert.Equal(-1, passwordUser.MaxConnections);
        Assert.Equal(-1, passwordUser.MaxConcurrentClients);
        Assert.Equal(ProxyServices.All, passwordUser.AllowedServices);
        Assert.Null(passwordUser.AutoDisableAt);

        var unlimited = accounts.Single(a => a.UserName == "unlimited");
        Assert.Equal(-1, unlimited.BandwidthBytesPerSecond);

        var ipUser = accounts.Single(a => a.UserName == "ipuser");
        Assert.Equal(AuthType.IpAddress, ipUser.AuthType);
        Assert.Equal("192.168.1.10", ipUser.IpAddress);

        var rangeUser = accounts.Single(a => a.UserName == "rangeuser");
        Assert.Equal(AuthType.IpRange, rangeUser.AuthType);
        Assert.Equal("10.0.0.1", rangeUser.IpRangeStart);
        Assert.Equal("10.0.0.50", rangeUser.IpRangeEnd);

        var macUser = accounts.Single(a => a.UserName == "macuser");
        Assert.Equal(AuthType.MacAddress, macUser.AuthType);
        Assert.Equal("AABBCCDDEEFF", macUser.MacAddress);

        var disabled = accounts.Single(a => a.UserName == "disabled");
        Assert.False(disabled.Enabled);
        Assert.Equal(new DateTime(2026, 12, 7, 20, 56, 12), disabled.AutoDisableAt);
        Assert.Equal(131072, disabled.BandwidthBytesPerSecond);
        Assert.Equal("staff", disabled.GroupName);
        Assert.Equal(ProxyServices.Http | ProxyServices.Socks, disabled.AllowedServices);

        var mixed = accounts.Single(a => a.UserName == "mixed");
        Assert.Equal(AuthType.IpAndUserPassword, mixed.AuthType);
        Assert.Equal("192.168.0.5", mixed.IpAddress);
        Assert.Equal("pass", PasswordProtector.Unprotect(mixed.PasswordProtected));

        Assert.Equal(new[] { "staff" }, CcProxyAccInfoReader.DistinctGroupNames(accounts).ToArray());
    }

    [Fact]
    public void DecodeBytes_FallsBackFromInvalidUtf8()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = "[User001]\r\nUserName=caf"u8.ToArray().Concat(new byte[] { 0xE9, (byte)'\r', (byte)'\n' }).ToArray();
        var text = CcProxyAccInfoReader.DecodeBytes(bytes);
        Assert.Equal(Encoding.GetEncoding(0).GetString(bytes), text);
        Assert.False(text.Contains('\uFFFD'));
    }

    [Fact]
    public void Parse_RealDesktopBackup_WhenPresent()
    {
        const string path = @"C:\Users\Administrator\Desktop\ariaws\AccInfo.ini";
        if (!File.Exists(path))
        {
            return;
        }

        var accounts = CcProxyAccInfoReader.Parse(CcProxyAccInfoReader.DecodeBytes(File.ReadAllBytes(path)));
        Assert.Equal(111, accounts.Count);
        Assert.Contains(accounts, a => a.UserName == "afkar1");
        Assert.All(accounts, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.UserName));
            Assert.Equal(AuthType.UserPassword, a.AuthType);
            Assert.Equal(-1, a.MaxConcurrentClients);
            Assert.Equal(ProxyServices.All, a.AllowedServices);
        });
        var first = accounts.Single(a => a.UserName == "afkar1");
        Assert.Equal("1230", PasswordProtector.Unprotect(first.PasswordProtected));
        Assert.Equal(131072, first.BandwidthBytesPerSecond);
    }

    [Theory]
    [InlineData("898884883", "est")]
    [InlineData("901902901901891898", "babble")]
    [InlineData("902889882884", "anus")]
    [InlineData("950949948951", "1230")]
    [InlineData("secret", "secret")]
    [InlineData("", "")]
    public void DecodePassword_UsesCcProxy999MinusCode(string encoded, string expected)
    {
        Assert.Equal(expected, CcProxyAccInfoReader.DecodePassword(encoded));
    }
}
