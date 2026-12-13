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

        await Post(http, new()
        {
            ["action"] = "save",
            ["id"] = id.ToString(),
            ["username"] = "bobby",
            ["password"] = "",
            ["authtype"] = nameof(AuthType.UserPassword),
            ["maxclients"] = "3",
            ["maxconn"] = "-1",
            ["bandwidth"] = "-1",
            ["enabled"] = "1",
            ["svcHttp"] = "1"
        });
        var edited = store.GetAccountById(id)!;
        Assert.Equal("bobby", edited.UserName);
        Assert.Equal(3, edited.MaxConcurrentClients);
        Assert.Equal(ProxyServices.Http, edited.AllowedServices);
        Assert.Equal("pw", PasswordProtector.Unprotect(edited.PasswordProtected));
        Assert.True(edited.Enabled);

        await Post(http, new() { ["action"] = "toggle", ["id"] = id.ToString() });
        Assert.False(store.GetAccountById(id)!.Enabled);

        await Post(http, new() { ["action"] = "toggle", ["id"] = id.ToString() });
        Assert.True(store.GetAccountById(id)!.Enabled);
    }

    private static async Task Post(HttpClient http, Dictionary<string, string> fields)
    {
        using var response = await http.PostAsync("/", new FormUrlEncodedContent(fields));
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
