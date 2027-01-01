using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// Host side of a tunnel: cloudflared forwards friends' requests to this loopback listener, which checks the
/// token and relays WebSocket connections to the local game server ports.
/// </summary>
public sealed partial class TunnelBridge : IDisposable
{
    /// <summary>Login (bnetserver), REST and world server ports of a WoW Forever server.</summary>
    public static readonly IReadOnlyList<int> GamePorts = [1119, 8081, 8085];

    private const int MaxHeadLength = 16384;
    private static readonly TimeSpan HeadTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PingProbeTimeout = TimeSpan.FromMilliseconds(500);

    private readonly CancellationTokenSource stop = new();
    private readonly IReadOnlyList<int> ports;
    private TcpListener? listener;

    public string Token { get; }
    public IPAddress Target { get; init; } = IPAddress.Loopback;

    /// <summary>Loopback port cloudflared must point at; valid after <see cref="Start"/>.</summary>
    public int Port => ((IPEndPoint)(listener ?? throw new InvalidOperationException("bridge not started")).LocalEndpoint).Port;

    public TunnelBridge(string token, IReadOnlyList<int>? allowedPorts = null)
    {
        Token = token;
        ports = allowedPorts ?? GamePorts;
    }

    [GeneratedRegex(@"^GET /wfb/([0-9a-f]+)/(ping|\d+) HTTP/1\.1\r\n")]
    private static partial Regex RequestLine();

    public static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(10));

    public void Start()
    {
        if (listener != null)
            throw new InvalidOperationException("bridge already started");
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = AcceptLoopAsync(listener);
    }

    public void Stop()
    {
        stop.Cancel();
        try
        {
            listener?.Stop();
        }
        catch (SocketException)
        {
        }
    }

    public void Dispose()
    {
        Stop();
        stop.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener server)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await server.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
            {
                if (stop.IsCancellationRequested)
                    return;
                await Task.Delay(200).ConfigureAwait(false);
                continue;
            }
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await HandleAsync(client).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
            }
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        client.NoDelay = true;
        var stream = client.GetStream();

        string? head;
        using (var headDeadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
        {
            headDeadline.CancelAfter(HeadTimeout);
            head = await WsStream.ReadHeadAsync(stream, MaxHeadLength, headDeadline.Token).ConfigureAwait(false);
        }
        if (head == null)
            return;

        var request = RequestLine().Match(head);
        if (!request.Success || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(request.Groups[1].Value), Encoding.ASCII.GetBytes(Token)))
        {
            await ReplyAsync(stream, "404 Not Found", "not here").ConfigureAwait(false);
            return;
        }

        if (request.Groups[2].Value == "ping")
        {
            await ReplyAsync(stream, "200 OK", await PingBodyAsync().ConfigureAwait(false)).ConfigureAwait(false);
            return;
        }

        var port = int.Parse(request.Groups[2].Value);
        var key = WsStream.Header(head, "Sec-WebSocket-Key");
        if (!ports.Contains(port) || key == null || !"websocket".Equals(WsStream.Header(head, "Upgrade"), StringComparison.OrdinalIgnoreCase))
        {
            await ReplyAsync(stream, "400 Bad Request", "no").ConfigureAwait(false);
            return;
        }

        using var game = new TcpClient();
        try
        {
            await game.ConnectAsync(Target, port, stop.Token).ConfigureAwait(false);
            game.NoDelay = true;
        }
        catch (SocketException)
        {
            await ReplyAsync(stream, "502 Bad Gateway", "the server is not running").ConfigureAwait(false);
            return;
        }

        var accept = Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {WsStream.Accept(key)}\r\n\r\n");
        await stream.WriteAsync(accept, stop.Token).ConfigureAwait(false);
        await stream.FlushAsync(stop.Token).ConfigureAwait(false);

        await using var socket = new WsStream(stream, client: false);
        await StreamPump.RunAsync(socket, game.GetStream(), stop.Token).ConfigureAwait(false);
    }

    private async Task<string> PingBodyAsync()
    {
        var host = Target.ToString();
        var answers = await Task.WhenAll(ports.Select(p => PortProbe.IsOpenAsync(host, p, PingProbeTimeout, stop.Token))).ConfigureAwait(false);
        var body = new StringBuilder("WFB1");
        for (var i = 0; i < ports.Count; i++)
            body.Append(' ').Append(ports[i]).Append('=').Append(answers[i] ? '1' : '0');
        return body.ToString();
    }

    private static async Task ReplyAsync(Stream stream, string status, string body)
    {
        var bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n{body}");
        await stream.WriteAsync(bytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }
}
