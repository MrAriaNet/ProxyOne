using System.Net;
using System.Net.Sockets;
using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Networking;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class MailProxyHandler
{
    private readonly Func<AppSettings> _settings;
    private readonly AccessGate _gate;
    private readonly ConnectionTracker _tracker;
    private readonly DataStore _store;
    private readonly AccessLog _log;
    private readonly bool _isSmtp;

    public MailProxyHandler(
        Func<AppSettings> settings,
        AccessGate gate,
        ConnectionTracker tracker,
        DataStore store,
        AccessLog log,
        bool isSmtp)
    {
        _settings = settings;
        _gate = gate;
        _tracker = tracker;
        _store = store;
        _log = log;
        _isSmtp = isSmtp;
    }

    public async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        var clientStream = client.GetStream();
        AccessContext? context = null;
        LiveConnection? live = null;

        try
        {
            context = _gate.Authorize(remoteIp, ProxyServices.Mail, null, null, false);
            if (context.Decision == AccessDecision.NeedAuth)
            {
                // Mail clients rarely do proxy auth; deny closed mode without IP match.
                await WriteLineAsync(clientStream, _isSmtp ? "421 Auth required" : "-ERR Auth required",
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            if (context.Decision != AccessDecision.Allow)
            {
                await WriteLineAsync(clientStream,
                    _isSmtp ? "421 " + context.Reason : "-ERR " + context.Reason,
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            var settings = _settings();
            var defaultHost = _isSmtp ? settings.DefaultSmtpHost : settings.DefaultPop3Host;
            var defaultPort = _isSmtp ? settings.DefaultSmtpPort : settings.DefaultPop3Port;

            // Peek first client command for user#host style on POP3 / SMTP AUTH identity.
            string host = defaultHost;
            int port = defaultPort;

            if (string.IsNullOrWhiteSpace(host))
            {
                await WriteLineAsync(clientStream,
                    _isSmtp ? "421 No upstream mail host configured" : "-ERR No upstream mail host configured",
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            live = _tracker.Register(new LiveConnection
            {
                UserName = context.UserName,
                ClientIp = context.ClientIp,
                Service = _isSmtp ? "SMTP" : "POP3",
                Client = client,
                Target = $"{host}:{port}"
            });

            var remote = await ParentProxyConnector.ConnectAsync(settings, host, port, cancellationToken)
                .ConfigureAwait(false);
            live.Remote = remote;
            var remoteStream = remote.GetStream();

            // Rewrite USER user#host for POP3 multi-server support.
            if (!_isSmtp)
            {
                var greeting = await ReadLineAsync(remoteStream, cancellationToken).ConfigureAwait(false);
                await WriteLineAsync(clientStream, greeting ?? "+OK", cancellationToken).ConfigureAwait(false);

                while (!cancellationToken.IsCancellationRequested)
                {
                    var line = await ReadLineAsync(clientStream, cancellationToken).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }

                    context.AddUpload(live, Encoding.ASCII.GetByteCount(line) + 2);
                    if (line.StartsWith("USER ", StringComparison.OrdinalIgnoreCase))
                    {
                        var identity = line[5..].Trim();
                        if (identity.Contains('#'))
                        {
                            var parts = identity.Split('#', 2);
                            identity = parts[0];
                            var hostPart = parts[1];
                            var hp = hostPart.Split(':');
                            host = hp[0];
                            if (hp.Length > 1)
                            {
                                int.TryParse(hp[1], out port);
                            }

                            // Reconnect to alternate host
                            remote.Close();
                            remote = await ParentProxyConnector.ConnectAsync(settings, host, port, cancellationToken)
                                .ConfigureAwait(false);
                            live.Remote = remote;
                            live.Target = $"{host}:{port}";
                            remoteStream = remote.GetStream();
                            _ = await ReadLineAsync(remoteStream, cancellationToken).ConfigureAwait(false);
                            line = "USER " + identity;
                        }
                    }

                    await WriteLineAsync(remoteStream, line, cancellationToken).ConfigureAwait(false);
                    var reply = await ReadPopReplyAsync(remoteStream, line, cancellationToken).ConfigureAwait(false);
                    context.AddDownload(live, Encoding.ASCII.GetByteCount(reply) + 2);
                    if (live.Cancellation.IsCancellationRequested)
                    {
                        break;
                    }
                    await TcpRelay.WriteAsciiAsync(clientStream, reply + "\r\n", cancellationToken)
                        .ConfigureAwait(false);
                    if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }
            }
            else
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, live.Cancellation.Token);
                await TcpRelay.PumpAsync(clientStream, remoteStream, context.BandwidthLimiter,
                    n => context.AddUpload(live, n), n => context.AddDownload(live, n), linked.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            if (live?.Cancellation.IsCancellationRequested == true)
            {
                _log.Write($"quota-closed user={context?.UserName} ip={remoteIp}");
            }
            else
            {
                _log.Write($"mail-error ip={remoteIp} err={ex.Message}");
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

    private static async Task<string> ReadPopReplyAsync(NetworkStream stream, string command, CancellationToken ct)
    {
        var first = await ReadLineAsync(stream, ct).ConfigureAwait(false) ?? string.Empty;
        if (!command.StartsWith("RETR", StringComparison.OrdinalIgnoreCase) &&
            !command.StartsWith("TOP", StringComparison.OrdinalIgnoreCase) &&
            !command.StartsWith("LIST", StringComparison.OrdinalIgnoreCase) &&
            !command.StartsWith("UIDL", StringComparison.OrdinalIgnoreCase))
        {
            return first;
        }

        if (!first.StartsWith("+OK", StringComparison.OrdinalIgnoreCase))
        {
            return first;
        }

        // For LIST without args and RETR/TOP/UIDL multi-line
        if (command.StartsWith("LIST", StringComparison.OrdinalIgnoreCase) && command.Trim().Contains(' '))
        {
            return first;
        }

        var sb = new StringBuilder(first);
        while (true)
        {
            var line = await ReadLineAsync(stream, ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            sb.Append("\r\n").Append(line);
            if (line == ".")
            {
                break;
            }
        }

        return sb.ToString();
    }

    private static Task WriteLineAsync(NetworkStream stream, string line, CancellationToken ct) =>
        TcpRelay.WriteAsciiAsync(stream, line + "\r\n", ct);

    private static async Task<string?> ReadLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var ms = new MemoryStream();
        var buffer = new byte[1];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                return ms.Length == 0 ? null : Encoding.ASCII.GetString(ms.ToArray());
            }

            if (buffer[0] == '\n')
            {
                break;
            }

            if (buffer[0] != '\r')
            {
                ms.WriteByte(buffer[0]);
            }
        }

        return Encoding.ASCII.GetString(ms.ToArray());
    }
}
