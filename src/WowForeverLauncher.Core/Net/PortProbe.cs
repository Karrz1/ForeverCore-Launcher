using System.Diagnostics;
using System.Net.Sockets;

namespace WowForeverLauncher.Core.Net;

public static class PortProbe
{
    /// <summary>True when a TCP connection to host:port succeeds within the timeout.</summary>
    public static async Task<bool> IsOpenAsync(string host, int port, TimeSpan timeout, CancellationToken cancel = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        cts.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cts.Token);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or IOException)
        {
            cancel.ThrowIfCancellationRequested();
            return false;
        }
    }

    /// <summary>How many milliseconds connecting to host:port took, or -1 when no connection was made within the timeout (the realm status lamps' "0 ms").</summary>
    public static async Task<int> MeasureAsync(string host, int port, TimeSpan timeout, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        return await IsOpenAsync(host, port, timeout, cancel) ? (int)clock.ElapsedMilliseconds : -1;
    }
}
