using System.Net.Sockets;
using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Networking;

public static class ParentProxyConnector
{
    public static async Task<TcpClient> ConnectAsync(
        AppSettings settings,
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        if (settings.ParentProxyType == ParentProxyType.None ||
            string.IsNullOrWhiteSpace(settings.ParentProxyHost))
        {
            var direct = new TcpClient();
            await direct.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            return direct;
        }

        var parent = new TcpClient();
        await parent.ConnectAsync(settings.ParentProxyHost, settings.ParentProxyPort, cancellationToken)
            .ConfigureAwait(false);
        var stream = parent.GetStream();

        if (settings.ParentProxyType == ParentProxyType.Http)
        {
            var auth = string.Empty;
            var user = settings.ParentProxyUser;
            var password = PasswordProtector.Unprotect(settings.ParentProxyPasswordProtected);
            if (!string.IsNullOrEmpty(user))
            {
                var token = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{user}:{password}"));
                auth = $"Proxy-Authorization: Basic {token}\r\n";
            }

            var request = $"CONNECT {host}:{port} HTTP/1.1\r\nHost: {host}:{port}\r\n{auth}\r\n";
            await TcpRelay.WriteAsciiAsync(stream, request, cancellationToken).ConfigureAwait(false);
            var response = await ReadHttpStatusLineAsync(stream, cancellationToken).ConfigureAwait(false);
            if (!response.Contains(" 200"))
            {
                parent.Dispose();
                throw new IOException($"Parent HTTP proxy rejected CONNECT: {response}");
            }

            await DrainHeadersAsync(stream, cancellationToken).ConfigureAwait(false);
            return parent;
        }

        // SOCKS5
        await TcpRelay.WriteAllAsync(stream, new byte[] { 0x05, 0x02, 0x00, 0x02 }, cancellationToken)
            .ConfigureAwait(false);
        var method = new byte[2];
        await ReadExactAsync(stream, method, cancellationToken).ConfigureAwait(false);
        if (method[0] != 0x05)
        {
            parent.Dispose();
            throw new IOException("Invalid SOCKS5 parent response.");
        }

        if (method[1] == 0x02)
        {
            var user = settings.ParentProxyUser ?? string.Empty;
            var password = PasswordProtector.Unprotect(settings.ParentProxyPasswordProtected);
            var userBytes = Encoding.UTF8.GetBytes(user);
            var passBytes = Encoding.UTF8.GetBytes(password);
            var authPacket = new byte[3 + userBytes.Length + passBytes.Length];
            authPacket[0] = 0x01;
            authPacket[1] = (byte)userBytes.Length;
            Buffer.BlockCopy(userBytes, 0, authPacket, 2, userBytes.Length);
            authPacket[2 + userBytes.Length] = (byte)passBytes.Length;
            Buffer.BlockCopy(passBytes, 0, authPacket, 3 + userBytes.Length, passBytes.Length);
            await TcpRelay.WriteAllAsync(stream, authPacket, cancellationToken).ConfigureAwait(false);
            var authReply = new byte[2];
            await ReadExactAsync(stream, authReply, cancellationToken).ConfigureAwait(false);
            if (authReply[1] != 0x00)
            {
                parent.Dispose();
                throw new IOException("Parent SOCKS5 authentication failed.");
            }
        }
        else if (method[1] != 0x00)
        {
            parent.Dispose();
            throw new IOException("Parent SOCKS5 method not accepted.");
        }

        var hostBytes = Encoding.ASCII.GetBytes(host);
        var requestPacket = new byte[7 + hostBytes.Length];
        requestPacket[0] = 0x05;
        requestPacket[1] = 0x01;
        requestPacket[2] = 0x00;
        requestPacket[3] = 0x03;
        requestPacket[4] = (byte)hostBytes.Length;
        Buffer.BlockCopy(hostBytes, 0, requestPacket, 5, hostBytes.Length);
        requestPacket[5 + hostBytes.Length] = (byte)(port >> 8);
        requestPacket[6 + hostBytes.Length] = (byte)(port & 0xFF);
        await TcpRelay.WriteAllAsync(stream, requestPacket, cancellationToken).ConfigureAwait(false);

        var replyHeader = new byte[4];
        await ReadExactAsync(stream, replyHeader, cancellationToken).ConfigureAwait(false);
        if (replyHeader[1] != 0x00)
        {
            parent.Dispose();
            throw new IOException("Parent SOCKS5 connect failed.");
        }

        var skip = replyHeader[3] switch
        {
            0x01 => 4 + 2,
            0x03 => 1 + (await ReadOneAsync(stream, cancellationToken).ConfigureAwait(false)) + 2,
            0x04 => 16 + 2,
            _ => throw new IOException("Unknown SOCKS5 address type.")
        };
        if (replyHeader[3] != 0x03)
        {
            var skipBuf = new byte[skip];
            await ReadExactAsync(stream, skipBuf, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var rest = new byte[skip];
            await ReadExactAsync(stream, rest, cancellationToken).ConfigureAwait(false);
        }

        return parent;
    }

    private static async Task<string> ReadHttpStatusLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var line = new StringBuilder();
        while (true)
        {
            var b = await ReadOneAsync(stream, ct).ConfigureAwait(false);
            if (b == '\n')
            {
                break;
            }

            if (b != '\r')
            {
                line.Append((char)b);
            }
        }

        return line.ToString();
    }

    private static async Task DrainHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        var empty = 0;
        while (empty < 2)
        {
            var b = await ReadOneAsync(stream, ct).ConfigureAwait(false);
            if (b == '\n')
            {
                empty++;
            }
            else if (b != '\r')
            {
                empty = 0;
            }
        }
    }

    private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct)
                .ConfigureAwait(false);
            if (read <= 0)
            {
                throw new IOException("Unexpected end of stream.");
            }

            offset += read;
        }
    }

    private static async Task<byte> ReadOneAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[1];
        var read = await stream.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false);
        if (read <= 0)
        {
            throw new IOException("Unexpected end of stream.");
        }

        return buffer[0];
    }
}
