namespace WowForeverLauncher.Core.Net;

/// <summary>Copies bytes both ways between two streams (a tunnel and a local socket) until one side ends.</summary>
public static class StreamRelay
{
    private const int BufferSize = 16384;
    private static readonly TimeSpan OtherSideGrace = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Returns once both directions are done. As soon as one direction ends (end of stream, error or cancellation)
    /// <paramref name="beforeClose"/> runs, both streams are disposed and the other direction gets a few seconds to notice.
    /// </summary>
    /// <param name="beforeClose">For protocols with a closing handshake, e.g. a WebSocket close frame; errors in it are ignored.</param>
    public static async Task BridgeAsync(Stream a, Stream b, Func<Task>? beforeClose = null, CancellationToken cancel = default)
    {
        var aToB = CopyAsync(a, b, cancel);
        var bToA = CopyAsync(b, a, cancel);
        await Task.WhenAny(aToB, bToA);
        if (beforeClose is not null)
        {
            try
            {
                await beforeClose();
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
            }
        }
        await a.DisposeAsync();
        await b.DisposeAsync();
        await Task.WhenAll(aToB, bToA).WaitAsync(OtherSideGrace).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private static async Task CopyAsync(Stream from, Stream to, CancellationToken cancel)
    {
        var buffer = new byte[BufferSize];
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer, cancel)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                await to.FlushAsync(cancel);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
        }
    }
}
