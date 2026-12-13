using System.Net.Sockets;

namespace ProxyOne.Core.Networking;

public static class TcpRelay
{
    public static async Task PumpAsync(
        NetworkStream client,
        NetworkStream remote,
        BandwidthLimiter? limiter,
        Action<long>? onClientToRemote,
        Action<long>? onRemoteToClient,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var up = CopyAsync(client, remote, limiter, isDownload: false, onClientToRemote, linked.Token);
        var down = CopyAsync(remote, client, limiter, isDownload: true, onRemoteToClient, linked.Token);
        var finished = await Task.WhenAny(up, down).ConfigureAwait(false);
        linked.Cancel();
        try
        {
            await Task.WhenAll(up, down).ConfigureAwait(false);
        }
        catch
        {
            // Connection closed by either side.
        }

        _ = finished;
    }

    public static async Task CopyAsync(
        NetworkStream source,
        NetworkStream destination,
        BandwidthLimiter? limiter,
        bool isDownload,
        Action<long>? onBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        while (!cancellationToken.IsCancellationRequested)
        {
            int read;
            try
            {
                read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            if (read <= 0)
            {
                break;
            }

            if (limiter is not null)
            {
                await limiter.ThrottleAsync(read, isDownload, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            onBytes?.Invoke(read);
        }
    }

    public static async Task WriteAllAsync(NetworkStream stream, byte[] data, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(data.AsMemory(0, data.Length), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task WriteAsciiAsync(NetworkStream stream, string text, CancellationToken cancellationToken)
    {
        var data = System.Text.Encoding.ASCII.GetBytes(text);
        await WriteAllAsync(stream, data, cancellationToken).ConfigureAwait(false);
    }
}
