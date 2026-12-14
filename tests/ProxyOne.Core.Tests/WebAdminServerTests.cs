using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using ProxyOne.Core.Admin;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Tests;

public class WebAdminServerTests
{
    [Fact]
    public async Task AdminCanEditAndDisableAccount()
    {
        var root = Path.Combine(Path.GetTempPath(), "proxyone-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var store = new DataStore(Path.Combine(root, "proxyone.db"));
        var settingsStore = new SettingsStore(Path.Combine(root, "settings.json"), Path.Combine(root, "cache"));
        var port = GetFreePort();
        settingsStore.Save(new AppSettings { AdminPort = port, AccessLogEnabled = false });
        var id = store.SaveAccount(new Account
        {
            Enabled = true,
            UserName = "bob",
            PasswordProtected = PasswordProtector.Protect("pw"),
            MaxConcurrentClients = 2,
            BandwidthBytesPerSecond = 2048,
            AllowedServices = ProxyServices.All
        });

        using var host = new ProxyHost(store, settingsStore);
        using var server = new WebAdminServer(host);
        server.Start();

        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}/");
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("admin:admin")));

        var list = await http.GetStringAsync("/");
        Assert.Contains($"href=\"/?edit={id}#editor\"", list);
        Assert.Contains("value=\"toggle\"", list);

        var editor = await http.GetStringAsync($"/?edit={id}");
        Assert.Contains("Edit account", editor);
        Assert.Contains("value=\"bob\"", editor);
        Assert.Contains("Bandwidth KB/s", editor);
        Assert.Contains("Upload MB", editor);
        Assert.Contains("name=\"bandwidth\" type=\"text\" value=\"2\"", editor);
        Assert.Contains("name=\"uploadmb\" type=\"text\" value=\"-1\"", editor);

        await Post(http, new()
        {
            ["action"] = "save",
            ["id"] = id.ToString(),
            ["username"] = "bobby",
            ["password"] = "",
            ["authtype"] = nameof(AuthType.UserPassword),
            ["maxclients"] = "3",
            ["maxconn"] = "-1",
            ["bandwidth"] = "128",
            ["uploadmb"] = "10",
            ["downloadmb"] = "25",
            ["enabled"] = "1",
            ["svcHttp"] = "1"
        });
        var edited = store.GetAccountById(id)!;
        Assert.Equal("bobby", edited.UserName);
        Assert.Equal(3, edited.MaxConcurrentClients);
        Assert.Equal(128 * 1024, edited.BandwidthBytesPerSecond);
        Assert.Equal(10 * 1024 * 1024, edited.MaxUploadBytes);
        Assert.Equal(25 * 1024 * 1024, edited.MaxDownloadBytes);
        Assert.Equal(ProxyServices.Http, edited.AllowedServices);
        Assert.Equal("pw", PasswordProtector.Unprotect(edited.PasswordProtected));
        Assert.True(edited.Enabled);

        await Post(http, new() { ["action"] = "toggle", ["id"] = id.ToString() });
        Assert.False(store.GetAccountById(id)!.Enabled);

        await Post(http, new() { ["action"] = "toggle", ["id"] = id.ToString() });
        Assert.True(store.GetAccountById(id)!.Enabled);
    }

    [Fact]
    public async Task AdminCanBulkUpdateLimits()
    {
        var root = Path.Combine(Path.GetTempPath(), "proxyone-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var store = new DataStore(Path.Combine(root, "proxyone.db"));
        var settingsStore = new SettingsStore(Path.Combine(root, "settings.json"), Path.Combine(root, "cache"));
        var port = GetFreePort();
        settingsStore.Save(new AppSettings { AdminPort = port, AccessLogEnabled = false });
        var staffA = store.SaveAccount(new Account
        {
            Enabled = true,
            UserName = "staff-a",
            GroupName = "staff",
            MaxConcurrentClients = 1,
            MaxConnections = 4,
            BandwidthBytesPerSecond = -1,
            AllowedServices = ProxyServices.All
        });
        var staffB = store.SaveAccount(new Account
        {
            Enabled = true,
            UserName = "staff-b",
            GroupName = "staff",
            MaxConcurrentClients = 1,
            MaxConnections = 4,
            BandwidthBytesPerSecond = -1,
            AllowedServices = ProxyServices.All
        });
        var other = store.SaveAccount(new Account
        {
            Enabled = true,
            UserName = "outsider",
            MaxConcurrentClients = 1,
            MaxConnections = 8,
            BandwidthBytesPerSecond = 1024,
            AllowedServices = ProxyServices.All
        });

        using var host = new ProxyHost(store, settingsStore);
        using var server = new WebAdminServer(host);
        server.Start();

        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}/");
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("admin:admin")));

        var page = await http.GetStringAsync("/");
        Assert.Contains("id=\"bulk-limits\"", page);
        Assert.Contains("1 KB/s", page);
        Assert.Contains($"form=\"bulk-limits\" aria-label=\"Select staff-a\"", page);

        await PostRaw(http, "action=bulk-limits&scope=group&group=staff&setclients=1&maxclients=3&setbandwidth=1&bandwidth=64");
        Assert.Equal(3, store.GetAccountById(staffA)!.MaxConcurrentClients);
        Assert.Equal(4, store.GetAccountById(staffA)!.MaxConnections);
        Assert.Equal(64 * 1024, store.GetAccountById(staffA)!.BandwidthBytesPerSecond);
        Assert.Equal(64 * 1024, store.GetAccountById(staffB)!.BandwidthBytesPerSecond);
        Assert.Equal(1, store.GetAccountById(other)!.MaxConcurrentClients);
        Assert.Equal(1024, store.GetAccountById(other)!.BandwidthBytesPerSecond);

        await PostRaw(http, $"action=bulk-limits&scope=checked&ids={staffA}&ids={other}&setconn=1&maxconn=6");
        Assert.Equal(6, store.GetAccountById(staffA)!.MaxConnections);
        Assert.Equal(4, store.GetAccountById(staffB)!.MaxConnections);
        Assert.Equal(6, store.GetAccountById(other)!.MaxConnections);
        Assert.Equal(3, store.GetAccountById(staffA)!.MaxConcurrentClients);
        Assert.Equal(1024, store.GetAccountById(other)!.BandwidthBytesPerSecond);

        await PostRaw(http, "action=bulk-limits&scope=group&group=staff&setupload=1&uploadmb=8&setdownload=1&downloadmb=0");
        Assert.Equal(8 * 1024 * 1024, store.GetAccountById(staffA)!.MaxUploadBytes);
        Assert.Equal(0, store.GetAccountById(staffA)!.MaxDownloadBytes);
        Assert.Equal(8 * 1024 * 1024, store.GetAccountById(staffB)!.MaxUploadBytes);
        Assert.Equal(-1, store.GetAccountById(other)!.MaxUploadBytes);
        Assert.Equal(6, store.GetAccountById(staffA)!.MaxConnections);
    }

    private static async Task Post(HttpClient http, Dictionary<string, string> fields)
    {
        using var response = await http.PostAsync("/", new FormUrlEncodedContent(fields));
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.OK,
            $"Unexpected status {response.StatusCode}");
    }

    private static async Task PostRaw(HttpClient http, string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await http.PostAsync("/", content);
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.OK,
            $"Unexpected status {response.StatusCode}");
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
