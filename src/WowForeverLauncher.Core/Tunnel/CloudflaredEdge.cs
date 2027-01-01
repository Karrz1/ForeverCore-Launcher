using System.Net.Sockets;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// Can this PC reach Cloudflare's tunnel servers? cloudflared talks to them on port 7844 (UDP for QUIC, TCP for HTTP/2), not on 443: a network that lets the
/// web through can still block 7844, and then the tunnel gets a name but never opens. A TCP connection to either region within 5 s counts.
/// </summary>
public static class CloudflaredEdge
{
    public const int Port = 7844;
    public static readonly IReadOnlyList<string> Hosts = ["region1.v2.argotunnel.com", "region2.v2.argotunnel.com"];
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    /// <param name="connect">Tries one TCP connection (host, port); null connects for real. Tests pass a fake.</param>
    public static async Task<bool> IsReachableAsync(Func<string, int, CancellationToken, Task<bool>>? connect = null, CancellationToken cancel = default)
    {
        connect ??= TryConnectAsync;
        foreach (var host in Hosts)
            if (await connect(host, Port, cancel).ConfigureAwait(false))
                return true;
        return false;
    }

    private static async Task<bool> TryConnectAsync(string host, int port, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(ConnectTimeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limit.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (Exception e) when (e is SocketException or IOException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return false;
        }
    }
}
