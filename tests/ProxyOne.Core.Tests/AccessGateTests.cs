using System.Net;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Tests;

public class AccessGateTests
{
    [Fact]
    public void PasswordAuthRejectsSecondClientIp()
    {
        var db = Path.Combine(Path.GetTempPath(), "proxyone-tests-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var store = new DataStore(db);
            store.SaveAccount(new Account
            {
                Enabled = true,
                UserName = "alice",
                PasswordProtected = PasswordProtector.Protect("secret"),
                AuthType = AuthType.UserPassword,
                MaxConcurrentClients = 1,
                MaxConnections = -1,
                AllowedServices = ProxyServices.All
            });

            var settings = new AppSettings { PermitMode = PermitMode.PermitOnly, IdleGraceSeconds = 60 };
            var sessions = new ClientSessionManager();
            sessions.Configure(60);
            var connections = new ConnectionTracker();
            var log = new AccessLog();
            var gate = new AccessGate(store, sessions, connections, log, settings);

            var first = gate.Authorize(IPAddress.Parse("10.0.0.1"), ProxyServices.Http, "alice", "secret", true);
            Assert.Equal(AccessDecision.Allow, first.Decision);

            var second = gate.Authorize(IPAddress.Parse("10.0.0.2"), ProxyServices.Http, "alice", "secret", true);
            Assert.Equal(AccessDecision.Busy, second.Decision);
            Assert.Equal("Account already in use", second.Reason);

            gate.Release(first);
            sessions.ForceRelease("alice", "10.0.0.1");
            var third = gate.Authorize(IPAddress.Parse("10.0.0.2"), ProxyServices.Http, "alice", "secret", true);
            Assert.Equal(AccessDecision.Allow, third.Decision);
            gate.Release(third);
        }
        finally
        {
            try { File.Delete(db); } catch { /* ignore */ }
        }
    }
}
