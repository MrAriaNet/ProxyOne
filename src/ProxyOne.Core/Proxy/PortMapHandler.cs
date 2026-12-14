using System.Net;
using System.Net.Sockets;
using ProxyOne.Core.Models;
using ProxyOne.Core.Networking;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class PortMapHandler
{
    private readonly Func<AppSettings> _settings;
    private readonly AccessGate _gate;
    private readonly ConnectionTracker _tracker;
    private readonly DataStore _store;
    private readonly AccessLog _log;
    private readonly PortMapRule _rule;

    public PortMapHandler(
        Func<AppSettings> settings,
        AccessGate gate,
        ConnectionTracker tracker,
        DataStore store,
        AccessLog log,
        PortMapRule rule)
    {
        _settings = settings;
        _gate = gate;
        _tracker = tracker;
        _store = store;
        _log = log;
        _rule = rule;
    }

    public async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        AccessContext? context = null;
        LiveConnection? live = null;

        try
        {
            context = _gate.Authorize(remoteIp, ProxyServices.PortMap, null, null, false);
            if (context.Decision != AccessDecision.Allow)
            {
                return;
            }

            live = _tracker.Register(new LiveConnection
            {
                UserName = context.UserName,
                ClientIp = context.ClientIp,
                Service = "PortMap",
                Client = client,
                Target = $"{_rule.RemoteHost}:{_rule.RemotePort}"
            });

            var remote = await ParentProxyConnector.ConnectAsync(
                _settings(), _rule.RemoteHost, _rule.RemotePort, cancellationToken).ConfigureAwait(false);
            live.Remote = remote;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, live.Cancellation.Token);
            await TcpRelay.PumpAsync(client.GetStream(), remote.GetStream(), context.BandwidthLimiter,
                n => context.AddUpload(live, n), n => context.AddDownload(live, n), linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (live?.Cancellation.IsCancellationRequested == true)
            {
                _log.Write($"quota-closed user={context?.UserName} rule={_rule.Name}");
            }
            else
            {
                _log.Write($"portmap-error rule={_rule.Name} err={ex.Message}");
            }
        }
        finally
        {
            if (live is not null)
            {
                if (context?.Account is not null)
                {
                    _store.AddTraffic(context.Account.Id, live.BytesUp, live.BytesDown);
                }

                _tracker.Unregister(live.Id);
            }

            if (context is not null)
            {
                _gate.Release(context);
            }
        }
    }
}
