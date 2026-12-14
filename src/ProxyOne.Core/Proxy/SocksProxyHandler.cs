using System.Net;
using System.Net.Sockets;
using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Networking;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class SocksProxyHandler
{
    private readonly Func<AppSettings> _settings;
    private readonly AccessGate _gate;
    private readonly ConnectionTracker _tracker;
    private readonly DataStore _store;
    private readonly AccessLog _log;
    private readonly SiteTrafficRecorder? _recorder;

    public SocksProxyHandler(
        Func<AppSettings> settings,
        AccessGate gate,
        ConnectionTracker tracker,
        DataStore store,
        AccessLog log,
        SiteTrafficRecorder? recorder = null)
    {
        _settings = settings;
        _gate = gate;
        _tracker = tracker;
        _store = store;
        _log = log;
        _recorder = recorder;
    }

    public async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        var stream = client.GetStream();
        AccessContext? context = null;
        LiveConnection? live = null;

        try
        {
            var version = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            if (version == 0x04)
            {
                await HandleSocks4Async(client, stream, remoteIp, version, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (version != 0x05)
            {
                return;
            }

            var nMethods = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            var methods = await ReadExactAsync(stream, nMethods, cancellationToken).ConfigureAwait(false);
            var needUserPass = methods.Contains((byte)0x02);
            if (needUserPass)
            {
                await TcpRelay.WriteAllAsync(stream, new byte[] { 0x05, 0x02 }, cancellationToken)
                    .ConfigureAwait(false);
                var authVer = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                if (authVer != 0x01)
                {
                    return;
                }

                var userLen = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                var userBytes = await ReadExactAsync(stream, userLen, cancellationToken).ConfigureAwait(false);
                var passLen = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                var passBytes = await ReadExactAsync(stream, passLen, cancellationToken).ConfigureAwait(false);
                var user = Encoding.UTF8.GetString(userBytes);
                var pass = Encoding.UTF8.GetString(passBytes);
                context = _gate.Authorize(remoteIp, ProxyServices.Socks, user, pass, true);
                if (context.Decision != AccessDecision.Allow)
                {
                    await TcpRelay.WriteAllAsync(stream, new byte[] { 0x01, 0x01 }, cancellationToken)
                        .ConfigureAwait(false);
                    if (context.Decision == AccessDecision.Busy)
                    {
                        _log.Write($"rejected-busy user={user} ip={context.ClientIp} proto=socks");
                    }

                    return;
                }

                await TcpRelay.WriteAllAsync(stream, new byte[] { 0x01, 0x00 }, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await TcpRelay.WriteAllAsync(stream, new byte[] { 0x05, 0x00 }, cancellationToken)
                    .ConfigureAwait(false);
                context = _gate.Authorize(remoteIp, ProxyServices.Socks, null, null, false);
                if (context.Decision is AccessDecision.NeedAuth or AccessDecision.Deny or AccessDecision.Busy
                    or AccessDecision.ScheduleBlocked or AccessDecision.Disabled or AccessDecision.ConnectionLimit)
                {
                    // No way to request auth after method selection without user/pass method.
                    return;
                }
            }

            var header = await ReadExactAsync(stream, 4, cancellationToken).ConfigureAwait(false);
            if (header[0] != 0x05 || header[1] != 0x01)
            {
                // Only CONNECT supported.
                await WriteSocks5ReplyAsync(stream, 0x07, cancellationToken).ConfigureAwait(false);
                return;
            }

            string host;
            int port;
            switch (header[3])
            {
                case 0x01:
                    var ipBytes = await ReadExactAsync(stream, 4, cancellationToken).ConfigureAwait(false);
                    host = new IPAddress(ipBytes).ToString();
                    break;
                case 0x03:
                    var len = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                    host = Encoding.ASCII.GetString(await ReadExactAsync(stream, len, cancellationToken)
                        .ConfigureAwait(false));
                    break;
                case 0x04:
                    var ip6 = await ReadExactAsync(stream, 16, cancellationToken).ConfigureAwait(false);
                    host = new IPAddress(ip6).ToString();
                    break;
                default:
                    await WriteSocks5ReplyAsync(stream, 0x08, cancellationToken).ConfigureAwait(false);
                    return;
            }

            var portBytes = await ReadExactAsync(stream, 2, cancellationToken).ConfigureAwait(false);
            port = (portBytes[0] << 8) | portBytes[1];

            if (!context.IsHostAllowed(host, out var blockReason))
            {
                await WriteSocks5ReplyAsync(stream, 0x02, cancellationToken).ConfigureAwait(false);
                _log.Write($"filter-blocked user={context.UserName} host={host} by={blockReason} proto=socks5");
                _recorder?.RecordBlocked(context, "SOCKS5", $"{host}:{port}", blockReason);
                return;
            }

            live = _tracker.Register(new LiveConnection
            {
                UserName = context.UserName,
                ClientIp = context.ClientIp,
                Service = "SOCKS5",
                Client = client,
                Target = $"{host}:{port}"
            });

            TcpClient remote;
            try
            {
                remote = await ParentProxyConnector.ConnectAsync(_settings(), host, port, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                await WriteSocks5ReplyAsync(stream, 0x05, cancellationToken).ConfigureAwait(false);
                return;
            }

            live.Remote = remote;
            await WriteSocks5ReplyAsync(stream, 0x00, cancellationToken).ConfigureAwait(false);
            _log.Write($"socks5 user={context.UserName} ip={context.ClientIp} target={host}:{port}");

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, live.Cancellation.Token);
            await TcpRelay.PumpAsync(
                stream,
                remote.GetStream(),
                context.BandwidthLimiter,
                n => context.AddUpload(live, n),
                n => context.AddDownload(live, n),
                linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (live?.Cancellation.IsCancellationRequested == true)
            {
                _log.Write($"quota-closed user={context?.UserName} ip={remoteIp}");
            }
            else
            {
                _log.Write($"socks-error ip={remoteIp} err={ex.Message}");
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

    private async Task HandleSocks4Async(
        TcpClient client,
        NetworkStream stream,
        IPAddress remoteIp,
        byte alreadyReadVersion,
        CancellationToken cancellationToken)
    {
        _ = alreadyReadVersion;
        AccessContext? context = null;
        LiveConnection? live = null;
        try
        {
            if (!_settings().EnableSocks4)
            {
                return;
            }

            var command = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            var portBytes = await ReadExactAsync(stream, 2, cancellationToken).ConfigureAwait(false);
            var ipBytes = await ReadExactAsync(stream, 4, cancellationToken).ConfigureAwait(false);
            var userId = await ReadNullTerminatedAsync(stream, cancellationToken).ConfigureAwait(false);
            string host;
            if (ipBytes[0] == 0 && ipBytes[1] == 0 && ipBytes[2] == 0 && ipBytes[3] != 0)
            {
                // SOCKS4a
                host = await ReadNullTerminatedAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                host = new IPAddress(ipBytes).ToString();
            }

            var port = (portBytes[0] << 8) | portBytes[1];
            if (command != 0x01)
            {
                await WriteSocks4ReplyAsync(stream, 0x5B, cancellationToken).ConfigureAwait(false);
                return;
            }

            context = _gate.Authorize(remoteIp, ProxyServices.Socks, string.IsNullOrEmpty(userId) ? null : userId,
                null, !string.IsNullOrEmpty(userId));
            if (context.Decision != AccessDecision.Allow)
            {
                await WriteSocks4ReplyAsync(stream, 0x5B, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!context.IsHostAllowed(host, out var blockReason))
            {
                await WriteSocks4ReplyAsync(stream, 0x5B, cancellationToken).ConfigureAwait(false);
                _log.Write($"filter-blocked user={context.UserName} host={host} by={blockReason} proto=socks4");
                _recorder?.RecordBlocked(context, "SOCKS4", $"{host}:{port}", blockReason);
                return;
            }

            live = _tracker.Register(new LiveConnection
            {
                UserName = context.UserName,
                ClientIp = context.ClientIp,
                Service = "SOCKS4",
                Client = client,
                Target = $"{host}:{port}"
            });

            TcpClient remote;
            try
            {
                remote = await ParentProxyConnector.ConnectAsync(_settings(), host, port, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                await WriteSocks4ReplyAsync(stream, 0x5B, cancellationToken).ConfigureAwait(false);
                return;
            }

            live.Remote = remote;
            await WriteSocks4ReplyAsync(stream, 0x5A, cancellationToken).ConfigureAwait(false);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, live.Cancellation.Token);
            await TcpRelay.PumpAsync(stream, remote.GetStream(), context.BandwidthLimiter,
                n => context.AddUpload(live, n), n => context.AddDownload(live, n), linked.Token).ConfigureAwait(false);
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

    private static async Task WriteSocks5ReplyAsync(NetworkStream stream, byte status, CancellationToken ct)
    {
        var reply = new byte[] { 0x05, status, 0x00, 0x01, 0, 0, 0, 0, 0, 0 };
        await TcpRelay.WriteAllAsync(stream, reply, ct).ConfigureAwait(false);
    }

    private static async Task WriteSocks4ReplyAsync(NetworkStream stream, byte status, CancellationToken ct)
    {
        var reply = new byte[] { 0x00, status, 0, 0, 0, 0, 0, 0 };
        await TcpRelay.WriteAllAsync(stream, reply, ct).ConfigureAwait(false);
    }

    private static async Task<byte> ReadByteAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[1];
        var read = await stream.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false);
        if (read <= 0)
        {
            throw new IOException("Closed");
        }

        return buffer[0];
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                throw new IOException("Closed");
            }

            offset += read;
        }

        return buffer;
    }

    private static async Task<string> ReadNullTerminatedAsync(NetworkStream stream, CancellationToken ct)
    {
        var ms = new MemoryStream();
        while (true)
        {
            var b = await ReadByteAsync(stream, ct).ConfigureAwait(false);
            if (b == 0)
            {
                break;
            }

            ms.WriteByte(b);
        }

        return Encoding.ASCII.GetString(ms.ToArray());
    }
}
