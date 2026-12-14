using System.Net;
using System.Net.Sockets;
using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Networking;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class HttpProxyHandler
{
    private readonly Func<AppSettings> _settings;
    private readonly AccessGate _gate;
    private readonly ConnectionTracker _tracker;
    private readonly DataStore _store;
    private readonly AccessLog _log;
    private readonly HttpCache _cache;
    private readonly SiteTrafficRecorder? _recorder;

    public HttpProxyHandler(
        Func<AppSettings> settings,
        AccessGate gate,
        ConnectionTracker tracker,
        DataStore store,
        AccessLog log,
        HttpCache cache,
        SiteTrafficRecorder? recorder = null)
    {
        _settings = settings;
        _gate = gate;
        _tracker = tracker;
        _store = store;
        _log = log;
        _cache = cache;
        _recorder = recorder;
    }

    public async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        await using var clientStream = client.GetStream();
        AccessContext? context = null;
        LiveConnection? live = null;

        try
        {
            var request = await HttpRequest.ReadAsync(clientStream, cancellationToken).ConfigureAwait(false);
            if (request is null)
            {
                return;
            }

            ParseProxyAuth(request, out var user, out var password, out var authProvided);
            context = _gate.Authorize(remoteIp, ProxyServices.Http, user, password, authProvided);
            if (context.Decision == AccessDecision.NeedAuth)
            {
                await WriteClientAsync(clientStream,
                    "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"ProxyOne\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            if (context.Decision != AccessDecision.Allow)
            {
                var code = context.Decision == AccessDecision.Busy ? "407" : "403";
                var msg = context.Decision == AccessDecision.Busy ? "Account already in use" : context.Reason;
                await WriteClientAsync(clientStream,
                    $"HTTP/1.1 {code} Forbidden\r\nContent-Type: text/plain\r\nContent-Length: {Encoding.ASCII.GetByteCount(msg)}\r\nConnection: close\r\n\r\n{msg}",
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            live = _tracker.Register(new LiveConnection
            {
                UserName = context.UserName,
                ClientIp = context.ClientIp,
                Service = request.Method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase) ? "HTTPS" : "HTTP",
                Client = client,
                Target = request.Target
            });

            if (request.Method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
            {
                await HandleConnectAsync(client, clientStream, request, context, live, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await HandleHttpAsync(clientStream, request, context, live, cancellationToken)
                    .ConfigureAwait(false);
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
                _log.Write($"http-error ip={remoteIp} err={ex.Message}");
            }
        }
        finally
        {
            if (live is not null)
            {
                if (live.AccountBytes(out var up, out var down) && context?.Account is not null)
                {
                    _store.AddTraffic(context.Account.Id, up, down);
                }

                _tracker.Unregister(live.Id);
            }

            if (context is not null)
            {
                _gate.Release(context);
            }
        }
    }

    private async Task HandleConnectAsync(
        TcpClient client,
        NetworkStream clientStream,
        HttpRequest request,
        AccessContext context,
        LiveConnection live,
        CancellationToken cancellationToken)
    {
        if (!TryParseHostPort(request.Target, 443, out var host, out var port))
        {
            await WriteClientAsync(clientStream, "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!context.IsHostAllowed(host, out var blockReason))
        {
            await WriteClientAsync(clientStream, "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\n\r\n",
                cancellationToken).ConfigureAwait(false);
            _log.Write($"filter-blocked user={context.UserName} host={host} by={blockReason}");
            _recorder?.RecordBlocked(context, "HTTPS", $"{host}:{port}", blockReason);
            return;
        }

        live.Target = $"{host}:{port}";
        TcpClient remote;
        try
        {
            remote = await ParentProxyConnector.ConnectAsync(_settings(), host, port, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await WriteClientAsync(clientStream, "HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n",
                cancellationToken).ConfigureAwait(false);
            _log.Write($"connect-fail target={host}:{port} err={ex.Message}");
            return;
        }

        live.Remote = remote;
        await WriteClientAsync(clientStream, "HTTP/1.1 200 Connection Established\r\n\r\n", cancellationToken)
            .ConfigureAwait(false);
        _log.Write($"connect user={context.UserName} ip={context.ClientIp} target={host}:{port}");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, live.Cancellation.Token);
        await TcpRelay.PumpAsync(
            clientStream,
            remote.GetStream(),
            context.BandwidthLimiter,
            n => context.AddUpload(live, n),
            n => context.AddDownload(live, n),
            linked.Token).ConfigureAwait(false);
        _ = client;
    }

    private async Task HandleHttpAsync(
        NetworkStream clientStream,
        HttpRequest request,
        AccessContext context,
        LiveConnection live,
        CancellationToken cancellationToken)
    {
        if (!TryBuildAbsoluteUri(request, out var uri))
        {
            await WriteClientAsync(clientStream, "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var allowed = context.IsHostAllowed(uri.Host, out var blockReason);
        if (allowed && context.WebFilter is not null && !WebFilterEngine.IsUrlAllowed(context.WebFilter, uri.ToString()))
        {
            allowed = false;
            blockReason = $"web filter '{context.WebFilter.Name}'";
        }

        if (!allowed)
        {
            var page = $"<html><body style=\"font-family:sans-serif\"><h2>Access blocked</h2><p>{WebUtility.HtmlEncode(uri.Host)} is blocked by {WebUtility.HtmlEncode(blockReason)}.</p></body></html>";
            await WriteClientAsync(clientStream,
                $"HTTP/1.1 403 Forbidden\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.ASCII.GetByteCount(page)}\r\nConnection: close\r\n\r\n{page}",
                cancellationToken).ConfigureAwait(false);
            _log.Write($"filter-blocked user={context.UserName} url={uri} by={blockReason}");
            _recorder?.RecordBlocked(context, "HTTP", uri.Host + ":" + uri.Port, blockReason);
            return;
        }

        live.Target = uri.Host + ":" + uri.Port;
        if (request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
            _cache.TryGet(uri.ToString(), out var cached) && cached is not null)
        {
            await TcpRelay.WriteAllAsync(clientStream, cached, cancellationToken).ConfigureAwait(false);
            context.AddDownload(live, cached.Length);
            return;
        }

        TcpClient remote;
        try
        {
            remote = await ParentProxyConnector.ConnectAsync(_settings(), uri.Host, uri.Port, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            await WriteClientAsync(clientStream, "HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        live.Remote = remote;
        await using var remoteStream = remote.GetStream();
        var useParentHttp = _settings().ParentProxyType == ParentProxyType.Http &&
                            !string.IsNullOrWhiteSpace(_settings().ParentProxyHost);
        var path = useParentHttp ? uri.ToString() : uri.PathAndQuery;
        if (string.IsNullOrEmpty(path))
        {
            path = "/";
        }

        var sb = new StringBuilder();
        sb.Append(request.Method).Append(' ').Append(path).Append(' ').Append(request.Version).Append("\r\n");
        var hasHost = false;
        foreach (var header in request.Headers)
        {
            if (header.Key.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase) ||
                header.Key.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                hasHost = true;
            }

            sb.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        if (!hasHost)
        {
            sb.Append("Host: ").Append(uri.Host);
            if ((uri.Scheme == "http" && uri.Port != 80) || (uri.Scheme == "https" && uri.Port != 443))
            {
                sb.Append(':').Append(uri.Port);
            }

            sb.Append("\r\n");
        }

        sb.Append("Connection: close\r\n\r\n");
        await TcpRelay.WriteAsciiAsync(remoteStream, sb.ToString(), cancellationToken).ConfigureAwait(false);
        if (request.Body.Length > 0)
        {
            await TcpRelay.WriteAllAsync(remoteStream, request.Body, cancellationToken).ConfigureAwait(false);
            context.AddUpload(live, request.Body.Length);
        }

        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                .ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            if (context.BandwidthLimiter is not null)
            {
                await context.BandwidthLimiter.ThrottleAsync(read, true, cancellationToken).ConfigureAwait(false);
            }

            await clientStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            memory.Write(buffer, 0, read);
            context.AddDownload(live, read);
            if (live.Cancellation.IsCancellationRequested)
            {
                break;
            }
        }

        await clientStream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var responseBytes = memory.ToArray();
        if (request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
            LooksLikeHttp200(responseBytes))
        {
            var text = Encoding.ASCII.GetString(responseBytes, 0, Math.Min(responseBytes.Length, 4096));
            if (context.WebFilter is not null && !WebFilterEngine.IsContentAllowed(context.WebFilter, text))
            {
                _log.Write($"content-blocked user={context.UserName} url={uri}");
            }
            else
            {
                _cache.Put(uri.ToString(), responseBytes);
            }
        }

        _log.Write($"http user={context.UserName} ip={context.ClientIp} url={uri}");
    }

    private static bool LooksLikeHttp200(byte[] data)
    {
        var preview = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 32));
        return preview.Contains(" 200");
    }

    private static bool TryBuildAbsoluteUri(HttpRequest request, out Uri uri)
    {
        uri = null!;
        if (Uri.TryCreate(request.Target, UriKind.Absolute, out uri!))
        {
            return true;
        }

        if (!request.Headers.TryGetValue("Host", out var host) || string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        return Uri.TryCreate($"http://{host}{request.Target}", UriKind.Absolute, out uri!);
    }

    private static bool TryParseHostPort(string target, int defaultPort, out string host, out int port)
    {
        host = target;
        port = defaultPort;
        var idx = target.LastIndexOf(':');
        if (idx > 0 && int.TryParse(target[(idx + 1)..], out var parsed))
        {
            host = target[..idx];
            port = parsed;
            return !string.IsNullOrWhiteSpace(host);
        }

        return !string.IsNullOrWhiteSpace(host);
    }

    private static void ParseProxyAuth(HttpRequest request, out string? user, out string? password, out bool provided)
    {
        user = null;
        password = null;
        provided = false;
        if (!request.Headers.TryGetValue("Proxy-Authorization", out var header))
        {
            return;
        }

        if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim()));
            var split = decoded.Split(':', 2);
            user = split[0];
            password = split.Length > 1 ? split[1] : string.Empty;
            provided = true;
        }
        catch
        {
            provided = false;
        }
    }

    private static Task WriteClientAsync(NetworkStream stream, string text, CancellationToken ct) =>
        TcpRelay.WriteAsciiAsync(stream, text, ct);
}

internal sealed class HttpRequest
{
    public string Method { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public string Version { get; init; } = "HTTP/1.1";
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; init; } = Array.Empty<byte>();

    public static async Task<HttpRequest?> ReadAsync(NetworkStream stream, CancellationToken ct)
    {
        var headerBytes = await ReadUntilAsync(stream, "\r\n\r\n", 64 * 1024, ct).ConfigureAwait(false);
        if (headerBytes is null)
        {
            return null;
        }

        var text = Encoding.ASCII.GetString(headerBytes);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return null;
        }

        var parts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return null;
        }

        var request = new HttpRequest
        {
            Method = parts[0],
            Target = parts[1],
            Version = parts[2]
        };

        for (var i = 1; i < lines.Length; i++)
        {
            var sep = lines[i].IndexOf(':');
            if (sep <= 0)
            {
                continue;
            }

            request.Headers[lines[i][..sep].Trim()] = lines[i][(sep + 1)..].Trim();
        }

        var body = Array.Empty<byte>();
        if (request.Headers.TryGetValue("Content-Length", out var lengthText) &&
            int.TryParse(lengthText, out var length) && length > 0 && length < 10_000_000)
        {
            body = new byte[length];
            var offset = 0;
            while (offset < length)
            {
                var read = await stream.ReadAsync(body.AsMemory(offset, length - offset), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                offset += read;
            }
        }

        return new HttpRequest
        {
            Method = request.Method,
            Target = request.Target,
            Version = request.Version,
            Body = body,
            // headers already filled via object initializer replacement below
        }.WithHeaders(request.Headers);
    }

    private HttpRequest WithHeaders(Dictionary<string, string> headers)
    {
        foreach (var pair in headers)
        {
            Headers[pair.Key] = pair.Value;
        }

        return this;
    }

    private static async Task<byte[]?> ReadUntilAsync(NetworkStream stream, string marker, int max, CancellationToken ct)
    {
        var markerBytes = Encoding.ASCII.GetBytes(marker);
        using var ms = new MemoryStream();
        var buffer = new byte[1];
        while (ms.Length < max)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                return ms.Length == 0 ? null : ms.ToArray();
            }

            ms.WriteByte(buffer[0]);
            if (EndsWith(ms, markerBytes))
            {
                return ms.ToArray();
            }
        }

        return null;
    }

    private static bool EndsWith(MemoryStream ms, byte[] marker)
    {
        if (ms.Length < marker.Length)
        {
            return false;
        }

        var buf = ms.GetBuffer();
        var start = (int)ms.Length - marker.Length;
        for (var i = 0; i < marker.Length; i++)
        {
            if (buf[start + i] != marker[i])
            {
                return false;
            }
        }

        return true;
    }
}

internal static class LiveConnectionExtensions
{
    public static bool AccountBytes(this LiveConnection live, out long up, out long down)
    {
        up = live.BytesUp;
        down = live.BytesDown;
        return up > 0 || down > 0;
    }
}
