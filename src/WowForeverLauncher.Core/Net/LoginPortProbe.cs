using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace WowForeverLauncher.Core.Net;

/// <summary>
/// The status probe of the login port (the original's PortMs with tls): after the connect it makes the TLS handshake the game makes. bnetserver
/// logs every connection that closes before its handshake ("SSL Handshake failed ... stream truncated"), and a status check every 2.5 seconds
/// filled its window with those lines, which players took for the login failing.
/// </summary>
public static class LoginPortProbe
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan HandshakeTimeout = TimeSpan.FromMilliseconds(1000);

    /// <summary>
    /// Milliseconds the TCP connect took, or -1 when nothing answered within <paramref name="connectTimeout"/>. A failed or refused handshake
    /// still counts as up (the port answered); the certificate is not checked here.
    /// </summary>
    public static async Task<int> MeasureAsync(string host, int port, TimeSpan? connectTimeout = null, TimeSpan? handshakeTimeout = null, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        using var client = new TcpClient();
        using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            connect.CancelAfter(connectTimeout ?? ConnectTimeout);
            try
            {
                await client.ConnectAsync(host, port, connect.Token);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException or IOException)
            {
                cancel.ThrowIfCancellationRequested();
                return -1;
            }
        }
        var ms = (int)clock.ElapsedMilliseconds;

        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        handshake.CancelAfter(handshakeTimeout ?? HandshakeTimeout);
        try
        {
            await using var ssl = new SslStream(client.GetStream(), false, (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12,
                CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
            }, handshake.Token);
        }
        catch (Exception e) when (e is IOException or AuthenticationException or SocketException or OperationCanceledException or InvalidOperationException or ObjectDisposedException)
        {
            cancel.ThrowIfCancellationRequested();
        }
        return ms;
    }

    /// <summary>True when the login port answers (see <see cref="MeasureAsync"/>).</summary>
    public static async Task<bool> IsOpenAsync(string host, int port, CancellationToken cancel = default) => await MeasureAsync(host, port, cancel: cancel) >= 0;
}
