using System.Net;
using System.Net.Sockets;
using ProxyOne.Core.Admin;
using ProxyOne.Core.Models;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class ProxyHost : IDisposable
{
    private readonly DataStore _store;
    private readonly SettingsStore _settingsStore;
    private readonly AccessLog _log = new();
    private readonly ConnectionTracker _connections = new();
    private readonly ClientSessionManager _sessions = new();
    private readonly List<TcpListener> _listeners = new();
    private readonly List<CancellationTokenSource> _listenerLoops = new();
    private CancellationTokenSource? _runCts;
    private AppSettings _settings;
    private AccessGate _gate;
    private HttpCache _cache;
    private WebAdminServer? _webAdmin;
    private readonly SiteTrafficRecorder _siteTraffic;
    private bool _running;

    public ProxyHost(DataStore? store = null, SettingsStore? settingsStore = null)
    {
        _store = store ?? new DataStore();
        _settingsStore = settingsStore ?? new SettingsStore();
        _settings = _settingsStore.Load();
        _sessions.Configure(_settings.IdleGraceSeconds);
        _log.SetEnabled(_settings.AccessLogEnabled);
        _gate = new AccessGate(_store, _sessions, _connections, _log, _settings);
        _cache = new HttpCache(_settings);
        _siteTraffic = new SiteTrafficRecorder(_store, _log);
        _siteTraffic.Attach(_connections);
    }

    public bool IsRunning => _running;
    public SiteTrafficRecorder SiteTraffic => _siteTraffic;
    public DataStore Store => _store;
    public SettingsStore SettingsStore => _settingsStore;
    public AppSettings Settings => _settings;
    public ConnectionTracker Connections => _connections;
    public ClientSessionManager Sessions => _sessions;
    public AccessLog Log => _log;

    public event Action? StateChanged;

    public void ReloadSettings()
    {
        _settings = _settingsStore.Load();
        _sessions.Configure(_settings.IdleGraceSeconds);
        _log.SetEnabled(_settings.AccessLogEnabled);
        _gate.UpdateSettings(_settings);
        _cache.UpdateSettings(_settings);
        if (_running)
        {
            Stop();
            Start();
        }

        StateChanged?.Invoke();
    }

    public void SaveSettings(AppSettings settings)
    {
        _settingsStore.Save(settings);
        ReloadSettings();
    }

    public void Start()
    {
        if (_running)
        {
            return;
        }

        _settings = _settingsStore.Load();
        _sessions.Configure(_settings.IdleGraceSeconds);
        _log.SetEnabled(_settings.AccessLogEnabled);
        _gate = new AccessGate(_store, _sessions, _connections, _log, _settings);
        _cache = new HttpCache(_settings);
        _runCts = new CancellationTokenSource();

        var httpHandler = new HttpProxyHandler(() => _settings, _gate, _connections, _store, _log, _cache, _siteTraffic);
        var socksHandler = new SocksProxyHandler(() => _settings, _gate, _connections, _store, _log, _siteTraffic);
        var ftpHandler = new FtpProxyHandler(() => _settings, _gate, _connections, _store, _log);
        var smtpHandler = new MailProxyHandler(() => _settings, _gate, _connections, _store, _log, true);
        var popHandler = new MailProxyHandler(() => _settings, _gate, _connections, _store, _log, false);

        StartService(_settings.Http, client => httpHandler.HandleAsync(client, _runCts.Token));
        StartService(_settings.Socks, client => socksHandler.HandleAsync(client, _runCts.Token));
        StartService(_settings.Ftp, client => ftpHandler.HandleAsync(client, _runCts.Token));
        StartService(_settings.Smtp, client => smtpHandler.HandleAsync(client, _runCts.Token));
        StartService(_settings.Pop3, client => popHandler.HandleAsync(client, _runCts.Token));

        foreach (var rule in _settings.PortMaps.Where(r => r.Enabled && r.LocalPort > 0 && !string.IsNullOrWhiteSpace(r.RemoteHost)))
        {
            var mapHandler = new PortMapHandler(() => _settings, _gate, _connections, _store, _log, rule);
            var endpoint = new ServiceEndpoint
            {
                Enabled = true,
                BindAddress = string.IsNullOrWhiteSpace(rule.BindAddress) ? "0.0.0.0" : rule.BindAddress,
                Port = rule.LocalPort
            };
            StartService(endpoint, client => mapHandler.HandleAsync(client, _runCts.Token));
        }

        if (_settings.RemoteAdminEnabled)
        {
            _webAdmin = new WebAdminServer(this);
            _webAdmin.Start();
        }

        _running = true;
        _log.Write("proxy-started");
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        try { _runCts?.Cancel(); } catch { /* ignore */ }
        foreach (var loop in _listenerLoops)
        {
            try { loop.Cancel(); } catch { /* ignore */ }
        }

        foreach (var listener in _listeners)
        {
            try { listener.Stop(); } catch { /* ignore */ }
        }

        _listeners.Clear();
        _listenerLoops.Clear();
        _connections.Clear();
        _siteTraffic.Flush();
        _webAdmin?.Dispose();
        _webAdmin = null;
        _running = false;
        _log.Write("proxy-stopped");
        StateChanged?.Invoke();
    }

    public void DisconnectSlot(string userName, string clientIp)
    {
        _connections.DisconnectUser(userName, clientIp);
        _sessions.ForceRelease(userName, clientIp);
    }

    public void DisconnectUser(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return;
        }

        _connections.DisconnectUser(userName);
        _sessions.ForceRelease(userName);
    }

    private void StartService(ServiceEndpoint endpoint, Func<TcpClient, Task> handler)
    {
        if (!endpoint.Enabled || endpoint.Port <= 0)
        {
            return;
        }

        if (!IPAddress.TryParse(endpoint.BindAddress, out var ip))
        {
            ip = IPAddress.Any;
        }

        var listener = new TcpListener(ip, endpoint.Port);
        listener.Start();
        _listeners.Add(listener);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_runCts!.Token);
        _listenerLoops.Add(cts);
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        using (client)
                        {
                            await handler(client).ConfigureAwait(false);
                        }
                    }
                    catch
                    {
                        // connection finished with error
                    }
                }, cts.Token);
            }
        }, cts.Token);
    }

    public void Dispose()
    {
        Stop();
        _siteTraffic.Detach(_connections);
        _siteTraffic.Dispose();
    }
}
