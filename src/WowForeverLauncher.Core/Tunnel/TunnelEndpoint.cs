using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>Result of a tunnel health probe: round-trip time and which game ports the host's server answers on.</summary>
public sealed record TunnelPing(int Milliseconds, IReadOnlyDictionary<int, bool> Ports);

/// <summary>
/// Remote end of a tunnel: <c>https://label.trycloudflare.com</c>. Game connections are WebSockets to
/// <c>/wfb/{token}/{port}</c>, health probes are plain GETs of <c>/wfb/{token}/ping</c>.
/// </summary>
public sealed partial class TunnelEndpoint
{
    public const string Domain = "trycloudflare.com";
    private const int MaxHeadLength = 16384;

    public required string Host { get; init; }
    public int Port { get; init; } = 443;
    public bool Tls { get; init; } = true;

    /// <summary>Replaces the platform certificate check; tests use it to accept a self-signed certificate.</summary>
    public RemoteCertificateValidationCallback? CertificateValidation { get; init; }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"^HTTP/1\.1 101")]
    private static partial Regex SwitchingProtocols();

    [GeneratedRegex(@"^HTTP/1\.[01] 200")]
    private static partial Regex Ok();

    [GeneratedRegex(@"(\d+)=([01])")]
    private static partial Regex PortState();

    public static bool IsValidLabel(string? label) => label != null && LabelPattern().IsMatch(label);

    public static TunnelEndpoint ForLabel(string label) =>
        IsValidLabel(label)
            ? new TunnelEndpoint { Host = label + "." + Domain }
            : throw new ArgumentException("bad tunnel name", nameof(label));

    private async Task<Stream> OpenAsync(TimeSpan timeout, CancellationToken cancel)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        var client = new TcpClient { NoDelay = true };
        try
        {
            try
            {
                await client.ConnectAsync(Host, Port, deadline.Token).ConfigureAwait(false);
                Stream stream = client.GetStream();
                if (Tls)
                {
                    var ssl = new SslStream(stream, leaveInnerStreamOpen: false, CertificateValidation);
                    stream = ssl;
                    await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = Host,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        CertificateRevocationCheckMode = X509RevocationMode.Online,
                    }, deadline.Token).ConfigureAwait(false);
                }
                return stream;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new IOException("no answer");
            }
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Opens a WebSocket to the host's game port <paramref name="port"/> and returns it as a byte stream.</summary>
    public async Task<WsStream> ConnectAsync(string token, int port, TimeSpan timeout, CancellationToken cancel = default)
    {
        var stream = await OpenAsync(timeout, cancel).ConfigureAwait(false);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(timeout);
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            await WriteAsciiAsync(stream,
                $"GET /wfb/{token}/{port} HTTP/1.1\r\nHost: {Host}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\nUser-Agent: wow-forever-launcher\r\n\r\n",
                deadline.Token).ConfigureAwait(false);

            var head = await ReadHeadWithin(stream, deadline, cancel).ConfigureAwait(false)
                ?? throw new IOException("the tunnel closed");
            if (!SwitchingProtocols().IsMatch(head))
                throw new IOException("the tunnel answered: " + head.Split('\r')[0]);
            if (WsStream.Header(head, "Sec-WebSocket-Accept") != WsStream.Accept(key))
                throw new IOException("the tunnel answered wrongly");
            return new WsStream(stream, client: true);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Null when the tunnel does not answer like a WoW Forever host.</summary>
    public async Task<TunnelPing?> PingAsync(string token, TimeSpan timeout, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        await using var stream = await OpenAsync(timeout, cancel).ConfigureAwait(false);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        await WriteAsciiAsync(stream,
            $"GET /wfb/{token}/ping HTTP/1.1\r\nHost: {Host}\r\nConnection: close\r\nUser-Agent: wow-forever-launcher\r\n\r\n",
            deadline.Token).ConfigureAwait(false);

        var head = await ReadHeadWithin(stream, deadline, cancel).ConfigureAwait(false);
        if (head == null || !Ok().IsMatch(head))
            return null;

        var body = new byte[256];
        var filled = 0;
        try
        {
            int read;
            while (filled < body.Length && (read = await stream.ReadAsync(body.AsMemory(filled), deadline.Token).ConfigureAwait(false)) > 0)
                filled += read;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("no answer");
        }
        var milliseconds = (int)clock.ElapsedMilliseconds;

        var text = Encoding.ASCII.GetString(body, 0, filled);
        if (!text.StartsWith("WFB1", StringComparison.Ordinal))
            return null;
        var ports = new Dictionary<int, bool>();
        foreach (Match match in PortState().Matches(text))
            ports[int.Parse(match.Groups[1].Value)] = match.Groups[2].Value == "1";
        return new TunnelPing(milliseconds, ports);
    }

    private static async Task<string?> ReadHeadWithin(Stream stream, CancellationTokenSource deadline, CancellationToken cancel)
    {
        try
        {
            return await WsStream.ReadHeadAsync(stream, MaxHeadLength, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("no answer");
        }
    }

    private static async Task WriteAsciiAsync(Stream stream, string text, CancellationToken cancel)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(text), cancel).ConfigureAwait(false);
        await stream.FlushAsync(cancel).ConfigureAwait(false);
    }
}
