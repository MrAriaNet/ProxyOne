using System.Net;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Tests;

public class UserGroupAndSiteTrafficTests
{
    [Fact]
    public void BlockedSiteCoversSubdomainsAndUrls()
    {
        var group = new UserGroup
        {
            Policy = GroupSitePolicy.AllowAllExceptBlocked,
            BlockedSites = "https://www.instagram.com/explore\nyoutube.com"
        };

        Assert.False(GroupPolicyEngine.IsHostAllowed(group, "instagram.com"));
        Assert.False(GroupPolicyEngine.IsHostAllowed(group, "i.instagram.com"));
        Assert.False(GroupPolicyEngine.IsHostAllowed(group, "www.youtube.com:443"));
        Assert.True(GroupPolicyEngine.IsHostAllowed(group, "notinstagram.com"));
        Assert.True(GroupPolicyEngine.IsHostAllowed(group, "example.org"));
    }

    [Fact]
    public void WhitelistOnlyOpensAllowedSites()
    {
        var group = new UserGroup
        {
            Policy = GroupSitePolicy.BlockAllExceptAllowed,
            AllowedSites = "google.com; *.gov.ir",
            BlockedSites = "ads.google.com"
        };

        Assert.True(GroupPolicyEngine.IsHostAllowed(group, "www.google.com"));
        Assert.True(GroupPolicyEngine.IsHostAllowed(group, "my.gov.ir"));
        Assert.False(GroupPolicyEngine.IsHostAllowed(group, "ads.google.com"));
        Assert.False(GroupPolicyEngine.IsHostAllowed(group, "facebook.com"));
        Assert.False(GroupPolicyEngine.IsHostAllowed(group, "8.8.8.8"));
    }

    [Fact]
    public void MoreSpecificAllowOverridesBroaderBlock()
    {
        var group = new UserGroup
        {
            Policy = GroupSitePolicy.AllowAllExceptBlocked,
            AllowedSites = "mail.google.com",
            BlockedSites = "google.com"
        };

        Assert.True(GroupPolicyEngine.IsHostAllowed(group, "mail.google.com"));
        Assert.False(GroupPolicyEngine.IsHostAllowed(group, "www.google.com"));
    }

    [Theory]
    [InlineData("www.example.com:443", "www.example.com")]
    [InlineData("http://user@Example.com:8080/path?q=1", "example.com")]
    [InlineData("[2001:db8::1]:443", "2001:db8::1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("example.com.", "example.com")]
    public void NormalizeHostStripsSchemePortAndPath(string input, string expected)
    {
        Assert.Equal(expected, GroupPolicyEngine.NormalizeHost(input));
    }

    [Fact]
    public void GateAppliesGroupOfAccountAndRenameKeepsMembers()
    {
        WithStore(store =>
        {
            var group = new UserGroup
            {
                Name = "Students",
                Policy = GroupSitePolicy.AllowAllExceptBlocked,
                BlockedSites = "instagram.com"
            };
            store.SaveUserGroup(group);
            store.SaveAccount(new Account
            {
                UserName = "bob",
                PasswordProtected = PasswordProtector.Protect("pw"),
                AuthType = AuthType.UserPassword,
                GroupName = "Students",
                MaxConcurrentClients = -1
            });

            var gate = NewGate(store);
            var context = gate.Authorize(IPAddress.Loopback, ProxyServices.Http, "bob", "pw", true);
            Assert.Equal(AccessDecision.Allow, context.Decision);
            Assert.False(context.IsHostAllowed("www.instagram.com", out var reason));
            Assert.Contains("Students", reason);
            Assert.True(context.IsHostAllowed("example.com", out _));
            gate.Release(context);

            group.Name = "Pupils";
            store.SaveUserGroup(group);
            Assert.Equal("Pupils", store.GetAccountByUserName("bob")!.GroupName);

            store.DeleteUserGroup(group.Id);
            Assert.Equal(string.Empty, store.GetAccountByUserName("bob")!.GroupName);
            Assert.Empty(store.GetUserGroups());
        });
    }

    [Fact]
    public void RecorderAggregatesTrafficPerUserAndSite()
    {
        WithStore(store =>
        {
            var log = new AccessLog();
            log.SetEnabled(false);
            var tracker = new ConnectionTracker();
            using var recorder = new SiteTrafficRecorder(store, log, TimeSpan.FromHours(1));
            recorder.Attach(tracker);

            void Connection(string user, string target, long up, long down)
            {
                var live = tracker.Register(new LiveConnection
                {
                    UserName = user,
                    ClientIp = "10.0.0.5",
                    Service = "HTTPS",
                    Target = target
                });
                live.BytesUp = up;
                live.BytesDown = down;
                tracker.Unregister(live.Id);
            }

            Connection("alice", "www.example.com:443", 100, 1000);
            Connection("alice", "www.example.com:443", 50, 500);
            Connection("alice", "other.test:80", 1, 2);
            Connection("alice", "failed.test:443", 0, 0);
            Connection("", "anon.test:443", 10, 10);
            recorder.RecordBlocked(
                new AccessContext { UserName = "alice", ClientIp = "10.0.0.5" }, "HTTPS", "instagram.com:443", "group 'x'");
            recorder.Flush();
            Connection("alice", "www.example.com:443", 1, 1);
            recorder.Flush();

            var today = DateTime.Today;
            var alice = store.GetSiteTraffic("alice", today, today);
            var example = Assert.Single(alice, r => r.Host == "www.example.com");
            Assert.Equal(3, example.Connections);
            Assert.Equal(151, example.BytesUp);
            Assert.Equal(1501, example.BytesDown);
            Assert.Equal(1, Assert.Single(alice, r => r.Host == "instagram.com").Blocked);
            Assert.DoesNotContain(alice, r => r.Host == "failed.test");
            Assert.Equal("www.example.com", alice[0].Host);

            Assert.Single(store.GetSiteTraffic("10.0.0.5", today, today));
            Assert.Contains("10.0.0.5", store.GetSiteTrafficUsers());
            Assert.Empty(store.GetSiteTraffic("alice", today.AddDays(-3), today.AddDays(-1)));

            store.DeleteSiteTraffic("alice");
            Assert.Empty(store.GetSiteTraffic("alice", today, today));
            Assert.Single(store.GetSiteTraffic(null, today, today));
        });
    }

    private static AccessGate NewGate(DataStore store)
    {
        var sessions = new ClientSessionManager();
        sessions.Configure(60);
        var settings = new AppSettings { PermitMode = PermitMode.PermitOnly, IdleGraceSeconds = 60 };
        return new AccessGate(store, sessions, new ConnectionTracker(), new AccessLog(), settings);
    }

    private static void WithStore(Action<DataStore> test)
    {
        var db = Path.Combine(Path.GetTempPath(), "proxyone-tests-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            test(new DataStore(db));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(db); } catch { /* ignore */ }
        }
    }
}
