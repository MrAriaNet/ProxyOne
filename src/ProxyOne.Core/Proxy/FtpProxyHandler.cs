using System.Net;
using System.Net.Sockets;
using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Networking;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class FtpProxyHandler
{
    private readonly Func<AppSettings> _settings;
    private readonly AccessGate _gate;
    private readonly ConnectionTracker _tracker;
    private readonly DataStore _store;
    private readonly AccessLog _log;

    public FtpProxyHandler(
        Func<AppSettings> settings,
        AccessGate gate,
        ConnectionTracker tracker,
        DataStore store,
        AccessLog log)
    {
        _settings = settings;
        _gate = gate;
        _tracker = tracker;
        _store = store;
        _log = log;
    }

    public async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        var clientStream = client.GetStream();
        AccessContext? context = null;
        LiveConnection? live = null;
        TcpClient? remote = null;

        try
        {
            await WriteLineAsync(clientStream, "220 ProxyOne FTP proxy ready.", cancellationToken)
                .ConfigureAwait(false);

            string? userLine = null;
            string? pass = null;
            while (true)
            {
                var line = await ReadLineAsync(clientStream, cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    return;
                }

                if (line.StartsWith("USER ", StringComparison.OrdinalIgnoreCase))
                {
                    userLine = line[5..].Trim();
                    await WriteLineAsync(clientStream, "331 Password required.", cancellationToken)
                        .ConfigureAwait(false);
                    continue;
                }

                if (line.StartsWith("PASS ", StringComparison.OrdinalIgnoreCase))
                {
                    pass = line[5..];
                    break;
                }

                if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteLineAsync(clientStream, "221 Bye.", cancellationToken).ConfigureAwait(false);
                    return;
                }

                await WriteLineAsync(clientStream, "530 Please login with USER and PASS.", cancellationToken)
                    .ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(userLine) || !userLine.Contains('@'))
            {
                await WriteLineAsync(clientStream, "530 Login format must be user@host.", cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            var at = userLine.LastIndexOf('@');
            var ftpUser = userLine[..at];
            var hostPart = userLine[(at + 1)..];
            var host = hostPart;
            var port = 21;
            var colon = hostPart.LastIndexOf(':');
            if (colon > 0 && int.TryParse(hostPart[(colon + 1)..], out var parsedPort))
            {
                host = hostPart[..colon];
                port = parsedPort;
            }

            // Proxy auth: username before first '#' if present: proxyUser#ftpUser@host
            string? proxyUser = null;
            string? proxyPass = pass;
            var hash = ftpUser.IndexOf('#');
            if (hash >= 0)
            {
                proxyUser = ftpUser[..hash];
                ftpUser = ftpUser[(hash + 1)..];
            }

            context = _gate.Authorize(remoteIp, ProxyServices.Ftp, proxyUser, proxyPass, proxyUser is not null);
            if (context.Decision != AccessDecision.Allow)
            {
                await WriteLineAsync(clientStream, "530 " + (context.Reason.Length == 0 ? "Access denied" : context.Reason),
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            live = _tracker.Register(new LiveConnection
            {
                UserName = context.UserName,
                ClientIp = context.ClientIp,
                Service = "FTP",
                Client = client,
                Target = $"{host}:{port}"
            });

            remote = await ParentProxyConnector.ConnectAsync(_settings(), host, port, cancellationToken)
                .ConfigureAwait(false);
            live.Remote = remote;
            var remoteStream = remote.GetStream();
            var greeting = await ReadLineAsync(remoteStream, cancellationToken).ConfigureAwait(false);
            await WriteLineAsync(clientStream, greeting ?? "220 OK", cancellationToken).ConfigureAwait(false);

            await WriteLineAsync(remoteStream, $"USER {ftpUser}", cancellationToken).ConfigureAwait(false);
            var userReply = await ReadLineAsync(remoteStream, cancellationToken).ConfigureAwait(false);
            await WriteLineAsync(clientStream, userReply ?? "331", cancellationToken).ConfigureAwait(false);

            await WriteLineAsync(remoteStream, $"PASS {pass}", cancellationToken).ConfigureAwait(false);
            var passReply = await ReadMultilineAsync(remoteStream, cancellationToken).ConfigureAwait(false);
            await WriteLineAsync(clientStream, passReply, cancellationToken).ConfigureAwait(false);

            TcpListener? pasvListener = null;
            TcpClient? dataClient = null;
            TcpClient? dataRemote = null;

            while (!cancellationToken.IsCancellationRequested)
            {
                var cmd = await ReadLineAsync(clientStream, cancellationToken).ConfigureAwait(false);
                if (cmd is null)
                {
                    break;
                }

                context.AddUpload(live, Encoding.ASCII.GetByteCount(cmd) + 2);
                if (live.Cancellation.IsCancellationRequested)
                {
                    break;
                }

                if (cmd.StartsWith("PASV", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteLineAsync(remoteStream, cmd, cancellationToken).ConfigureAwait(false);
                    var reply = await ReadLineAsync(remoteStream, cancellationToken).ConfigureAwait(false);
                    if (reply is null || !TryParsePasv(reply, out var dataHost, out var dataPort))
                    {
                        await WriteLineAsync(clientStream, reply ?? "425 Failed", cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }

                    pasvListener?.Stop();
                    pasvListener = new TcpListener(IPAddress.Loopback, 0);
                    pasvListener.Start();
                    var localPort = ((IPEndPoint)pasvListener.LocalEndpoint).Port;
                    var localIp = ((IPEndPoint)client.Client.LocalEndPoint!).Address.MapToIPv4().GetAddressBytes();
                    var p1 = localPort / 256;
                    var p2 = localPort % 256;
                    var pasvReply =
                        $"227 Entering Passive Mode ({localIp[0]},{localIp[1]},{localIp[2]},{localIp[3]},{p1},{p2}).";
                    await WriteLineAsync(clientStream, pasvReply, cancellationToken).ConfigureAwait(false);

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            dataClient = await pasvListener.AcceptTcpClientAsync(cancellationToken)
                                .ConfigureAwait(false);
                            dataRemote = new TcpClient();
                            await dataRemote.ConnectAsync(dataHost, dataPort, cancellationToken)
                                .ConfigureAwait(false);
                            using var dataStop = CancellationTokenSource.CreateLinkedTokenSource(
                                cancellationToken, live.Cancellation.Token);
                            await TcpRelay.PumpAsync(
                                dataClient.GetStream(),
                                dataRemote.GetStream(),
                                context.BandwidthLimiter,
                                n => context.AddUpload(live, n),
                                n => context.AddDownload(live, n),
                                dataStop.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            // data channel closed
                        }
                    }, cancellationToken);
                    continue;
                }

                await WriteLineAsync(remoteStream, cmd, cancellationToken).ConfigureAwait(false);
                var response = await ReadMultilineAsync(remoteStream, cancellationToken).ConfigureAwait(false);
                context.AddDownload(live, Encoding.ASCII.GetByteCount(response) + 2);
                await WriteRawAsync(clientStream, response + "\r\n", cancellationToken).ConfigureAwait(false);

                if (cmd.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }

            pasvListener?.Stop();
            dataClient?.Close();
            dataRemote?.Close();
        }
        catch (Exception ex)
        {
            if (live?.Cancellation.IsCancellationRequested == true)
            {
                _log.Write($"quota-closed user={context?.UserName} ip={remoteIp}");
            }
            else
            {
                _log.Write($"ftp-error ip={remoteIp} err={ex.Message}");
            }
        }
        finally
        {
            remote?.Close();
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

    private static bool TryParsePasv(string reply, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var start = reply.IndexOf('(');
        var end = reply.IndexOf(')');
        if (start < 0 || end <= start)
        {
            return false;
        }

        var parts = reply[(start + 1)..end].Split(',');
        if (parts.Length < 6)
        {
            return false;
        }

        host = $"{parts[0]}.{parts[1]}.{parts[2]}.{parts[3]}";
        if (!int.TryParse(parts[4], out var p1) || !int.TryParse(parts[5], out var p2))
        {
            return false;
        }

        port = p1 * 256 + p2;
        return true;
    }

    private static async Task WriteLineAsync(NetworkStream stream, string line, CancellationToken ct) =>
        await WriteRawAsync(stream, line + "\r\n", ct).ConfigureAwait(false);

    private static Task WriteRawAsync(NetworkStream stream, string text, CancellationToken ct) =>
        TcpRelay.WriteAsciiAsync(stream, text, ct);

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

    private static async Task<string> ReadMultilineAsync(NetworkStream stream, CancellationToken ct)
    {
        var first = await ReadLineAsync(stream, ct).ConfigureAwait(false) ?? string.Empty;
        if (first.Length < 4 || first[3] != '-')
        {
            return first;
        }

        var code = first[..3];
        var sb = new StringBuilder(first);
        while (true)
        {
            var line = await ReadLineAsync(stream, ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            sb.Append("\r\n").Append(line);
            if (line.StartsWith(code, StringComparison.Ordinal) && line.Length >= 4 && line[3] == ' ')
            {
                break;
            }
        }

        return sb.ToString();
    }
}
