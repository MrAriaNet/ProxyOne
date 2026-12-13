using System.Net;
using System.Net.Sockets;
using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Tests;

public class LocalSmokeTests
{
    [Fact]
    public async Task HttpSocksFilterScheduleAndBusyRejection()
    {
        var root = Path.Combine(Path.GetTempPath(), "proxyone-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var db = Path.Combine(root, "proxyone.db");
        var settingsPath = Path.Combine(root, "settings.json");
        var cachePath = Path.Combine(root, "cache");

        var store = new DataStore(db);
        var settingsStore = new SettingsStore(settingsPath, cachePath);
        var httpPort = GetFreePort();
        var socksPort = GetFreePort();
        settingsStore.Save(new AppSettings
        {
            PermitMode = PermitMode.PermitOnly,
            IdleGraceSeconds = 60,
            AccessLogEnabled = false,
            CachePath = cachePath,
            Http = new ServiceEndpoint { Enabled = true, BindAddress = "127.0.0.1", Port = httpPort },
            Socks = new ServiceEndpoint { Enabled = true, BindAddress = "127.0.0.1", Port = socksPort },
            Ftp = new ServiceEndpoint { Enabled = false, Port = GetFreePort() },
            Smtp = new ServiceEndpoint { Enabled = false, Port = GetFreePort() },
            Pop3 = new ServiceEndpoint { Enabled = false, Port = GetFreePort() },
            RemoteAdminEnabled = false
        });

        store.SaveWebFilter(new WebFilterRule
        {
            Name = "BlockEvil",
            SiteMode = SiteFilterMode.ForbiddenSites,
            Sites = "evil.example"
        });

        var closed = new TimeScheduleRule { Name = "ClosedNow" };
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            var range = new DayTimeRange { Enabled = false };
            switch (day)
            {
                case DayOfWeek.Sunday: closed.Sunday = range; break;
                case DayOfWeek.Monday: closed.Monday = range; break;
                case DayOfWeek.Tuesday: closed.Tuesday = range; break;
                case DayOfWeek.Wednesday: closed.Wednesday = range; break;
                case DayOfWeek.Thursday: closed.Thursday = range; break;
                case DayOfWeek.Friday: closed.Friday = range; break;
                case DayOfWeek.Saturday: closed.Saturday = range; break;
            }
        }

        store.SaveTimeSchedule(closed);
        store.SaveAccount(new Account
        {
            Enabled = true,
            UserName = "alice",
            PasswordProtected = PasswordProtector.Protect("secret"),
            AuthType = AuthType.UserPassword,
            MaxConcurrentClients = 1,
            MaxConnections = -1,
            AllowedServices = ProxyServices.All,
            WebFilterName = "BlockEvil"
        });
        store.SaveAccount(new Account
        {
            Enabled = true,
            UserName = "bob",
            PasswordProtected = PasswordProtector.Protect("secret"),
            AuthType = AuthType.UserPassword,
            MaxConcurrentClients = 1,
            MaxConnections = -1,
            AllowedServices = ProxyServices.All,
            TimeScheduleName = "ClosedNow"
        });
        store.SaveUserGroup(new UserGroup
        {
            Name = "Kids",
            Policy = GroupSitePolicy.BlockAllExceptAllowed,
            AllowedSites = "127.0.0.1"
        });
        store.SaveAccount(new Account
        {
            Enabled = true,
            UserName = "dave",
            PasswordProtected = PasswordProtector.Protect("secret"),
            AuthType = AuthType.UserPassword,
            MaxConcurrentClients = 1,
            MaxConnections = -1,
            AllowedServices = ProxyServices.All,
            GroupName = "Kids"
        });

        using var host = new ProxyHost(store, settingsStore);
        host.Start();
        Assert.True(host.IsRunning);

        var backend = new TcpListener(IPAddress.Loopback, 0);
        backend.Start();
        var backendPort = ((IPEndPoint)backend.LocalEndpoint).Port;
        using var backendCts = new CancellationTokenSource();
        var backendTask = Task.Run(() => RunHttpBackendAsync(backend, backendCts.Token));

        try
        {
            var httpOk = await SendHttpProxyAsync(httpPort, "alice", "secret",
                $"http://127.0.0.1:{backendPort}/ok");
            Assert.Contains("hello-from-backend", httpOk);

            var blocked = await SendHttpProxyAsync(httpPort, "alice", "secret",
                "http://evil.example/");
            Assert.Contains("403", blocked);

            var scheduleBlocked = await SendHttpProxyAsync(httpPort, "bob", "secret",
                $"http://127.0.0.1:{backendPort}/x");
            Assert.Contains("403", scheduleBlocked);

            var groupAllowed = await SendHttpProxyAsync(httpPort, "dave", "secret",
                $"http://127.0.0.1:{backendPort}/kids");
            Assert.Contains("hello-from-backend", groupAllowed);
            var groupBlocked = await SendHttpProxyAsync(httpPort, "dave", "secret", "http://games.example/");
            Assert.Contains("403", groupBlocked);

            var today = DateTime.Today;
            List<SiteTrafficEntry> daveSites = [];
            for (var i = 0; i < 40 && daveSites.Count < 2; i++)
            {
                await Task.Delay(50);
                host.SiteTraffic.Flush();
                daveSites = store.GetSiteTraffic("dave", today, today);
            }

            var visited = Assert.Single(daveSites, s => s.Host == "127.0.0.1");
            Assert.True(visited.BytesDown > 0);
            Assert.Equal(1, Assert.Single(daveSites, s => s.Host == "games.example").Blocked);
            Assert.Equal(1, Assert.Single(store.GetSiteTraffic("alice", today, today), s => s.Host == "evil.example").Blocked);

            var echo = new TcpListener(IPAddress.Loopback, 0);
            echo.Start();
            var echoPort = ((IPEndPoint)echo.LocalEndpoint).Port;
            var echoTask = Task.Run(async () =>
            {
                using var accepted = await echo.AcceptTcpClientAsync();
                await using var s = accepted.GetStream();
                var buf = new byte[64];
                var n = await s.ReadAsync(buf);
                await s.WriteAsync(buf.AsMemory(0, n));
            });

            await using (var socks = await Socks5ConnectAsync(socksPort, "alice", "secret", "127.0.0.1", echoPort))
            {
                var payload = Encoding.ASCII.GetBytes("ping");
                await socks.WriteAsync(payload);
                var reply = new byte[4];
                await ReadExact(socks, reply);
                Assert.Equal("ping", Encoding.ASCII.GetString(reply));
            }

            await echoTask.WaitAsync(TimeSpan.FromSeconds(5));
            echo.Stop();

            Assert.True(host.Sessions.TryAcquire("carol", "10.1.1.1", 1, out _));
            Assert.False(host.Sessions.TryAcquire("carol", "10.1.1.2", 1, out var reason));
            Assert.Equal("Account already in use", reason);
        }
        finally
        {
            backendCts.Cancel();
            try { backend.Stop(); } catch { /* ignore */ }
            try { await backendTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
            host.Stop();
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    private static async Task RunHttpBackendAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch
            {
                break;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await using var stream = client.GetStream();
                    var buffer = new byte[4096];
                    _ = await stream.ReadAsync(buffer, ct);
                    var body = "hello-from-backend";
                    var response =
                        $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
                }
                catch
                {
                    // closed
                }
                finally
                {
                    client.Dispose();
                }
            }, ct);
        }
    }

    private static async Task<string> SendHttpProxyAsync(int proxyPort, string user, string pass, string url)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort);
        await using var stream = client.GetStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{user}:{pass}"));
        var request =
            $"GET {url} HTTP/1.1\r\nHost: {new Uri(url).Authority}\r\nProxy-Authorization: Basic {token}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), timeout.Token);

        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), timeout.Token);
            if (read <= 0)
            {
                break;
            }

            ms.Write(buffer, 0, read);
            var text = Encoding.ASCII.GetString(ms.ToArray());
            if (text.Contains("\r\n\r\n") &&
                (text.Contains("403") || text.Contains("407") || text.Contains("hello-from-backend") ||
                 text.Contains("Content-Length: 0")))
            {
                // Enough for assertions; avoid waiting on half-closed sockets.
                break;
            }
        }

        return Encoding.ASCII.GetString(ms.ToArray());
    }

    private static async Task<NetworkStream> Socks5ConnectAsync(
        int proxyPort, string user, string pass, string host, int port)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x02 });
        var method = new byte[2];
        await ReadExact(stream, method);
        Assert.Equal(0x02, method[1]);

        var userBytes = Encoding.UTF8.GetBytes(user);
        var passBytes = Encoding.UTF8.GetBytes(pass);
        var auth = new byte[3 + userBytes.Length + passBytes.Length];
        auth[0] = 0x01;
        auth[1] = (byte)userBytes.Length;
        Buffer.BlockCopy(userBytes, 0, auth, 2, userBytes.Length);
        auth[2 + userBytes.Length] = (byte)passBytes.Length;
        Buffer.BlockCopy(passBytes, 0, auth, 3 + userBytes.Length, passBytes.Length);
        await stream.WriteAsync(auth);
        var authReply = new byte[2];
        await ReadExact(stream, authReply);
        Assert.Equal(0x00, authReply[1]);

        var hostBytes = Encoding.ASCII.GetBytes(host);
        var req = new byte[7 + hostBytes.Length];
        req[0] = 0x05; req[1] = 0x01; req[2] = 0x00; req[3] = 0x03;
        req[4] = (byte)hostBytes.Length;
        Buffer.BlockCopy(hostBytes, 0, req, 5, hostBytes.Length);
        req[5 + hostBytes.Length] = (byte)(port >> 8);
        req[6 + hostBytes.Length] = (byte)(port & 0xFF);
        await stream.WriteAsync(req);
        var reply = new byte[10];
        await ReadExact(stream, reply);
        Assert.Equal(0x00, reply[1]);
        return stream;
    }

    private static async Task ReadExact(NetworkStream stream, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset));
            if (read <= 0)
            {
                throw new IOException("closed");
            }

            offset += read;
        }
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
