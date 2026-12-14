using System.Net;
using Microsoft.Data.Sqlite;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Tests;

public class TrafficQuotaTests
{
    [Theory]
    [InlineData(-5, -1)]
    [InlineData(0, 0)]
    [InlineData(2, 2 * 1024 * 1024)]
    public void FromMegabytes_KeepsZeroAndUnlimited(long megabytes, long expectedBytes)
    {
        Assert.Equal(expectedBytes, TrafficQuota.FromMegabytes(megabytes));
    }

    [Theory]
    [InlineData(-1, -1)]
    [InlineData(0, 0)]
    [InlineData(2 * 1024 * 1024, 2)]
    [InlineData(1500, 1)]
    public void ToMegabytes_RoundsPositiveBytes(long bytes, long expectedMegabytes)
    {
        Assert.Equal(expectedMegabytes, TrafficQuota.ToMegabytes(bytes));
    }

    [Fact]
    public void Effective_UsesAccountWhenSetOtherwiseGroup()
    {
        Assert.Equal(-1, TrafficQuota.Effective(-1, -1));
        Assert.Equal(100, TrafficQuota.Effective(-1, 100));
        Assert.Equal(0, TrafficQuota.Effective(0, 100));
        Assert.Equal(250, TrafficQuota.Effective(250, 100));
        Assert.Contains("group", TrafficQuota.FormatAllowance(0, -1, 1024 * 1024));
        Assert.DoesNotContain("group", TrafficQuota.FormatAllowance(0, 1024 * 1024, 2048));
    }

    [Fact]
    public void Charge_StopsTheConnectionWhenTheAllowanceIsReached()
    {
        var ledger = new TrafficLedger();
        ledger.Seed(4, 0, 0);
        var budget = new TrafficBudget(ledger, 4, maxUploadBytes: 10, maxDownloadBytes: -1);
        var live = new LiveConnection();

        Assert.True(budget.Charge(download: false, 9, live));
        Assert.False(live.Cancellation.IsCancellationRequested);
        Assert.False(budget.Charge(download: false, 1, live));
        Assert.True(live.Cancellation.IsCancellationRequested);
        Assert.Equal(10, ledger.Read(4).Upload);

        var download = new LiveConnection();
        Assert.True(budget.Charge(download: true, 500, download));
        Assert.False(download.Cancellation.IsCancellationRequested);
    }

    [Fact]
    public void Gate_BlocksUploadAndInheritsGroupDownload()
    {
        WithStore(store =>
        {
            store.SaveUserGroup(new UserGroup
            {
                Name = "Students",
                MaxUploadBytes = -1,
                MaxDownloadBytes = 100
            });
            store.SaveAccount(Account("ann", maxUpload: 50, maxDownload: -1, uploaded: 50, downloaded: 0));
            var uploadBlocked = NewGate(store).Authorize(IPAddress.Loopback, ProxyServices.Http, "ann", "pw", true);
            Assert.Equal(AccessDecision.QuotaExceeded, uploadBlocked.Decision);
            Assert.Equal("Upload allowance reached", uploadBlocked.Reason);

            store.SaveAccount(Account("reader", maxUpload: -1, maxDownload: -1, uploaded: 0, downloaded: 40));
            var gate = NewGate(store);
            var allowed = gate.Authorize(IPAddress.Loopback, ProxyServices.Http, "reader", "pw", true);
            Assert.Equal(AccessDecision.Allow, allowed.Decision);
            Assert.Equal(100, allowed.TrafficBudget!.MaxDownloadBytes);
            Assert.Equal(-1, allowed.TrafficBudget.MaxUploadBytes);
            allowed.AddDownload(new LiveConnection(), 60);
            gate.Release(allowed);

            var blocked = gate.Authorize(IPAddress.Loopback, ProxyServices.Http, "reader", "pw", true);
            Assert.Equal(AccessDecision.QuotaExceeded, blocked.Decision);
            Assert.Equal("Download allowance reached", blocked.Reason);
        });
    }

    [Fact]
    public void Gate_AccountAllowanceOverridesALowerGroupAllowance()
    {
        WithStore(store =>
        {
            store.SaveUserGroup(new UserGroup { Name = "Students", MaxDownloadBytes = 50, MaxUploadBytes = 50 });
            store.SaveAccount(Account("ann", maxUpload: -1, maxDownload: 200, uploaded: 0, downloaded: 80));
            var gate = NewGate(store);
            var context = gate.Authorize(IPAddress.Loopback, ProxyServices.Http, "ann", "pw", true);
            Assert.Equal(AccessDecision.Allow, context.Decision);
            Assert.Equal(200, context.TrafficBudget!.MaxDownloadBytes);
            Assert.Equal(50, context.TrafficBudget.MaxUploadBytes);
            context.AddUpload(new LiveConnection(), 50);
            gate.Release(context);

            var blocked = gate.Authorize(IPAddress.Loopback, ProxyServices.Http, "ann", "pw", true);
            Assert.Equal(AccessDecision.QuotaExceeded, blocked.Decision);
            Assert.Equal("Upload allowance reached", blocked.Reason);
        });
    }

    [Fact]
    public void Store_MigratesOldDatabaseAndKeepsUsageWhenLimitsChange()
    {
        var root = Path.Combine(Path.GetTempPath(), "proxyone-quota-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "proxyone.db");
        try
        {
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    CREATE TABLE Accounts (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Enabled INTEGER NOT NULL,
                        UserName TEXT NOT NULL,
                        PasswordProtected TEXT NOT NULL,
                        AuthType INTEGER NOT NULL,
                        IpAddress TEXT NOT NULL,
                        IpRangeStart TEXT NOT NULL,
                        IpRangeEnd TEXT NOT NULL,
                        MacAddress TEXT NOT NULL,
                        IsGroup INTEGER NOT NULL,
                        GroupName TEXT NOT NULL,
                        MaxConnections INTEGER NOT NULL,
                        MaxConcurrentClients INTEGER NOT NULL,
                        BandwidthBytesPerSecond INTEGER NOT NULL,
                        AllowedServices INTEGER NOT NULL,
                        WebFilterName TEXT NOT NULL,
                        TimeScheduleName TEXT NOT NULL,
                        AutoDisableAt TEXT NULL,
                        BytesUploaded INTEGER NOT NULL,
                        BytesDownloaded INTEGER NOT NULL
                    );
                    INSERT INTO Accounts (
                        Enabled, UserName, PasswordProtected, AuthType, IpAddress, IpRangeStart, IpRangeEnd,
                        MacAddress, IsGroup, GroupName, MaxConnections, MaxConcurrentClients, BandwidthBytesPerSecond,
                        AllowedServices, WebFilterName, TimeScheduleName, AutoDisableAt, BytesUploaded, BytesDownloaded)
                    VALUES (
                        1, 'old', '', 3, '', '', '', '', 0, 'staff', -1, 1, -1, 31, '', '', NULL, 40, 80);
                    CREATE TABLE UserGroups (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                        Description TEXT NOT NULL,
                        Policy INTEGER NOT NULL,
                        AllowedSites TEXT NOT NULL,
                        BlockedSites TEXT NOT NULL
                    );
                    INSERT INTO UserGroups (Name, Description, Policy, AllowedSites, BlockedSites)
                    VALUES ('staff', '', 0, '', '');
                    """;
                command.ExecuteNonQuery();
            }

            var store = new DataStore(path);
            var loaded = store.GetAccountByUserName("old")!;
            Assert.Equal(40, loaded.BytesUploaded);
            Assert.Equal(80, loaded.BytesDownloaded);
            Assert.Equal(-1, loaded.MaxUploadBytes);
            Assert.Equal(-1, loaded.MaxDownloadBytes);
            var group = Assert.Single(store.GetUserGroups());
            Assert.Equal(-1, group.MaxUploadBytes);

            loaded.MaxConnections = 4;
            loaded.MaxUploadBytes = 5 * 1024 * 1024;
            store.SaveAccount(loaded);
            group.MaxDownloadBytes = 9 * 1024 * 1024;
            store.SaveUserGroup(group);
            store.AddTraffic(loaded.Id, 10, 0);

            var again = new DataStore(path);
            var saved = again.GetAccountByUserName("old")!;
            Assert.Equal(50, saved.BytesUploaded);
            Assert.Equal(80, saved.BytesDownloaded);
            Assert.Equal(4, saved.MaxConnections);
            Assert.Equal(5 * 1024 * 1024, saved.MaxUploadBytes);
            Assert.Equal(9 * 1024 * 1024, Assert.Single(again.GetUserGroups()).MaxDownloadBytes);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    private static Account Account(string name, long maxUpload, long maxDownload, long uploaded, long downloaded) => new()
    {
        Enabled = true,
        UserName = name,
        PasswordProtected = PasswordProtector.Protect("pw"),
        AuthType = AuthType.UserPassword,
        GroupName = "Students",
        MaxConcurrentClients = -1,
        MaxConnections = -1,
        MaxUploadBytes = maxUpload,
        MaxDownloadBytes = maxDownload,
        BytesUploaded = uploaded,
        BytesDownloaded = downloaded,
        AllowedServices = ProxyServices.All
    };

    private static AccessGate NewGate(DataStore store)
    {
        var settings = new AppSettings { PermitMode = PermitMode.PermitOnly, AccessLogEnabled = false };
        var log = new AccessLog();
        log.SetEnabled(false);
        return new AccessGate(store, new ClientSessionManager(), new ConnectionTracker(), log, settings);
    }

    private static void WithStore(Action<DataStore> action)
    {
        var path = Path.Combine(Path.GetTempPath(), "proxyone-quota-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            action(new DataStore(path));
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
        }
    }
}
