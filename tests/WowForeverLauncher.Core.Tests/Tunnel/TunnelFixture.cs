using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

/// <summary>
/// A complete tunnel on loopback: echo "game server" on a second loopback address (see <see cref="GameHost"/>) at port P, a <see cref="TunnelBridge"/> in front of it,
/// a TLS terminator with a throwaway self-signed certificate playing Cloudflare, and the <see cref="TunnelEndpoint"/> for it.
/// The joiner side listens on 127.0.0.1:P, the same port number, as it does between two real PCs.
/// </summary>
internal sealed class TunnelFixture : IDisposable
{
    /// <summary>
    /// Where the "game server" listens. It must differ from the joiner's 127.0.0.1 because both use the same port number.
    /// 127.0.0.2 is a loopback address on Linux and Windows but not on macOS (only 127.0.0.1 exists unless aliased),
    /// so there, and wherever it cannot be bound, the IPv6 loopback takes its place.
    /// </summary>
    public static readonly IPAddress GameHost = PickGameHost();

    private static IPAddress PickGameHost()
    {
        var second = IPAddress.Parse("127.0.0.2");
        if (!OperatingSystem.IsMacOS())
        {
            try
            {
                var probe = new TcpListener(second, 0);
                probe.Start();
                probe.Stop();
                return second;
            }
            catch (SocketException)
            {
            }
        }
        return IPAddress.IPv6Loopback;
    }

    private readonly CancellationTokenSource stop = new();
    private readonly TcpListener echo;
    private readonly TcpListener tlsFront;
    private readonly X509Certificate2 certificate = CreateCertificate();

    public int GamePort { get; }
    public string Token { get; }
    public TunnelBridge Bridge { get; }
    public TunnelEndpoint Endpoint { get; }

    public TunnelFixture(bool gameServerRunning = true, string? bridgeToken = null)
    {
        GamePort = FreePort();
        Token = bridgeToken ?? TunnelBridge.NewToken();
        if (gameServerRunning)
        {
            echo = new TcpListener(GameHost, GamePort);
            echo.Start();
            _ = EchoLoopAsync();
        }
        else
        {
            echo = new TcpListener(GameHost, 0);
        }

        Bridge = new TunnelBridge(Token, [GamePort]) { Target = GameHost };
        Bridge.Start();

        tlsFront = new TcpListener(IPAddress.Loopback, 0);
        tlsFront.Start();
        _ = TlsLoopAsync();

        Endpoint = new TunnelEndpoint
        {
            Host = "localhost",
            Port = ((IPEndPoint)tlsFront.LocalEndpoint).Port,
            CertificateValidation = (_, _, _, _) => true,
        };
    }

    public static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var selfSigned = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(selfSigned.Export(X509ContentType.Pfx), null);
    }

    private async Task EchoLoopAsync()
    {
        try
        {
            while (true)
            {
                var client = await echo.AcceptTcpClientAsync(stop.Token);
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            await client.GetStream().CopyToAsync(client.GetStream(), stop.Token);
                        }
                        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
                        {
                        }
                    }
                });
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    private async Task TlsLoopAsync()
    {
        try
        {
            while (true)
            {
                var client = await tlsFront.AcceptTcpClientAsync(stop.Token);
                _ = Task.Run(() => TerminateAsync(client));
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    private async Task TerminateAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var tls = new SslStream(client.GetStream());
                await tls.AuthenticateAsServerAsync(certificate, false, false);
                using var bridge = new TcpClient();
                await bridge.ConnectAsync(IPAddress.Loopback, Bridge.Port, stop.Token);
                await using var plain = bridge.GetStream();
                var up = tls.CopyToAsync(plain, stop.Token);
                var down = plain.CopyToAsync(tls, stop.Token);
                await Task.WhenAny(up, down);
            }
            catch (Exception e) when (e is IOException or System.Security.Authentication.AuthenticationException or OperationCanceledException or ObjectDisposedException or SocketException)
            {
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        Bridge.Dispose();
        echo.Stop();
        tlsFront.Stop();
        certificate.Dispose();
        stop.Dispose();
    }
}
