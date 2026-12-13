using ProxyOne.Core.Proxy;

namespace ProxyOne.Core.Tests;

public class ClientSessionManagerTests
{
    [Fact]
    public void SecondIpIsRejectedWhileFirstSlotIsHeld()
    {
        var manager = new ClientSessionManager();
        manager.Configure(60);

        Assert.True(manager.TryAcquire("alice", "10.0.0.1", 1, out _));
        Assert.True(manager.TryAcquire("alice", "10.0.0.1", 1, out _)); // same client, extra TCP
        Assert.False(manager.TryAcquire("alice", "10.0.0.2", 1, out var reason));
        Assert.Equal("Account already in use", reason);

        manager.Release("alice", "10.0.0.1");
        manager.Release("alice", "10.0.0.1");
        // Still held by idle grace
        Assert.False(manager.TryAcquire("alice", "10.0.0.2", 1, out _));

        manager.ForceRelease("alice", "10.0.0.1");
        Assert.True(manager.TryAcquire("alice", "10.0.0.2", 1, out _));
    }

    [Fact]
    public void IdleGraceExpiresAndFreesUsername()
    {
        var manager = new ClientSessionManager();
        manager.Configure(0);
        Assert.True(manager.TryAcquire("bob", "10.0.0.1", 1, out _));
        manager.Release("bob", "10.0.0.1");
        manager.Sweep();
        Assert.True(manager.TryAcquire("bob", "10.0.0.2", 1, out _));
    }
}
