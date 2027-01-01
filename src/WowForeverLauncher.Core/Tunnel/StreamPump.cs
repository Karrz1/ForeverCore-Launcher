namespace WowForeverLauncher.Core.Tunnel;

/// <summary>Bidirectional copy between two streams; the first side to end closes both.</summary>
internal static class StreamPump
{
    private const int BufferSize = 16384;
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    public static async Task RunAsync(Stream a, Stream b, CancellationToken cancel)
    {
        var aToB = CopyAsync(a, b, cancel);
        var bToA = CopyAsync(b, a, cancel);
        await Task.WhenAny(aToB, bToA).ConfigureAwait(false);
        await CloseAsync(a, b).ConfigureAwait(false);
        try
        {
            await Task.WhenAll(aToB, bToA).WaitAsync(DrainTimeout, CancellationToken.None).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
    }

    private static async Task CopyAsync(Stream from, Stream to, CancellationToken cancel)
    {
        var buffer = new byte[BufferSize];
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                await to.FlushAsync(cancel).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
        }
    }

    private static async Task CloseAsync(Stream a, Stream b)
    {
        if ((a as WsStream ?? b as WsStream) is { } ws)
            await ws.SendCloseAsync().ConfigureAwait(false);
        await DisposeQuietly(a).ConfigureAwait(false);
        await DisposeQuietly(b).ConfigureAwait(false);
    }

    private static async Task DisposeQuietly(Stream stream)
    {
        try
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
        }
    }
}
