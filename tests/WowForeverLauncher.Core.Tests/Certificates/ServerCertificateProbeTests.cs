using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Tests.Certificates;

public class ServerCertificateProbeTests
{
    /// <summary>A TLS server on a free local port that sends the chain of <paramref name="bundle"/>, like bnetserver does.</summary>
    internal sealed class FakeLoginServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public FakeLoginServer(CertificateBundle bundle, bool sendCa = true)
        {
            var leaf = TestPki.ServerCertificate(bundle);
            var ca = X509Certificate2.CreateFromPem(bundle.CaCertPem);
            // On Windows the certificates given to SslStreamCertificateContext beside the server's own are added to the user's CA store
            // (SChannel sends from there) and stay there for good: every test run left one more CA in it. A self-signed CA is never sent
            // by SslStream's server side anyway, so on Windows it is not given; the tests that need the CA on the wire use OpenSslLoginServer.
            var context = SslStreamCertificateContext.Create(leaf, sendCa && !OperatingSystem.IsWindows() ? [ca] : [], offline: true);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _loop = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    try
                    {
                        using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                        using var ssl = new SslStream(client.GetStream());
                        await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificateContext = context }, _stop.Token);
                    }
                    catch (Exception e) when (e is IOException or AuthenticationException or OperationCanceledException or SocketException)
                    {
                    }
                }
            });
        }

        public int Port { get; }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            try
            {
                _loop.Wait(2000);
            }
            catch (AggregateException)
            {
            }
        }
    }

    /// <summary>
    /// openssl's own test server, started with the chain file as bnetserver is (OpenSSL sends every certificate of the file, the CA
    /// included, which SslStream's server side does not).
    /// </summary>
    internal sealed class OpenSslLoginServer : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly System.Diagnostics.Process _process;

        /// <param name="sendCa">False: only the server certificate is sent (s_server adds nothing it was not given).</param>
        public OpenSslLoginServer(CertificateBundle bundle, bool sendCa = true)
        {
            var files = new CertificateFiles(_dir.Path);
            files.Write(bundle);
            var leafOnly = _dir.File("leaf.pem");
            File.WriteAllText(leafOnly, bundle.ServerCertPem);
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var info = new System.Diagnostics.ProcessStartInfo("openssl") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
            string[] arguments = sendCa
                ? ["s_server", "-accept", $"127.0.0.1:{Port}", "-cert", files.ChainPath, "-cert_chain", files.CaCertPath, "-key", files.ServerKeyPath, "-quiet"]
                : ["s_server", "-accept", $"127.0.0.1:{Port}", "-cert", leafOnly, "-key", files.ServerKeyPath, "-quiet"];
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);
            // On Windows s_server waits on its console input between connections (it cannot poll a pipe there), so after the
            // readiness probe below the next client got no answer. In -www mode it never reads its input.
            if (OperatingSystem.IsWindows())
                info.ArgumentList.Add("-www");
            _process = System.Diagnostics.Process.Start(info)!;
            _process.OutputDataReceived += (_, _) => { };
            _process.ErrorDataReceived += (_, _) => { };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            for (var i = 0; i < 100; i++)
            {
                try
                {
                    using var client = new TcpClient();
                    client.Connect(IPAddress.Loopback, Port);
                    return;
                }
                catch (SocketException)
                {
                    Thread.Sleep(50);
                }
            }
            throw new InvalidOperationException("openssl s_server did not start");
        }

        public int Port { get; }

        public void Dispose()
        {
            _process.Kill();
            _process.WaitForExit();
            _process.Dispose();
            _dir.Dispose();
        }
    }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [OpenSslFact]
    public async Task FetchesTheChainTheServerSends()
    {
        using var server = new OpenSslLoginServer(TestPki.Bundle);
        var chain = await ServerCertificateProbe.FetchChainAsync("127.0.0.1", server.Port, CertificateGenerator.DefaultPortal, Timeout);
        Assert.Equal(2, chain.Count);
        Assert.Equal("trinity.actual.battle.net", CertificateInspector.LeafName(chain[0]));
        Assert.Equal(CertificateInspector.DerFromPem(TestPki.Bundle.CaCertPem), chain[1].RawData);
    }

    [Fact]
    public async Task HostCaTrustedIsTrueForTheRightCaAndFalseForAnother()
    {
        using var server = new FakeLoginServer(TestPki.Bundle);
        Assert.True(await ServerCertificateProbe.HostCaTrustedAsync("127.0.0.1", server.Port, CertificateGenerator.DefaultPortal, TestPki.Bundle.CaCertPem, Timeout));
        Assert.False(await ServerCertificateProbe.HostCaTrustedAsync("127.0.0.1", server.Port, CertificateGenerator.DefaultPortal, TestPki.Other.CaCertPem, Timeout));
    }

    [Fact]
    public async Task HostCaTrustedIsNullWhenNobodyAnswers()
    {
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        Assert.Null(await ServerCertificateProbe.HostCaTrustedAsync("127.0.0.1", port, CertificateGenerator.DefaultPortal, TestPki.Bundle.CaCertPem, TimeSpan.FromSeconds(2)));
    }

    [OpenSslFact]
    public async Task FindCaReturnsTheConstrainedSigner()
    {
        using var server = new OpenSslLoginServer(TestPki.Bundle);
        var chain = await ServerCertificateProbe.FetchChainAsync("127.0.0.1", server.Port, CertificateGenerator.DefaultPortal, Timeout);
        var ca = ServerCertificateProbe.FindCa(chain);
        Assert.Equal("trinity.actual.battle.net", ca.Portal);
        Assert.Equal(CertificateInspector.Sha256Hex(CertificateInspector.DerFromPem(TestPki.Bundle.CaCertPem)), ca.Sha256);
        Assert.Equal(TestPki.Bundle.CaCertPem, ca.Pem);

        var picked = ServerCertificateProbe.PickCa(chain, System.Security.Cryptography.SHA256.HashData(ca.Der).AsSpan(0, 16));
        Assert.Equal(ca.Sha256, picked.Sha256);
        Assert.Throws<InvalidOperationException>(() => ServerCertificateProbe.PickCa(chain, new byte[16]));
    }

    /// <summary>
    /// A server that sends its certificate without the CA. SslStream can't be that server on Windows: SChannel adds the CA itself
    /// whenever it can build the chain. There openssl's s_server is used, and the test does nothing when openssl is missing.
    /// </summary>
    internal static IDisposable? LeafOnlyServer(CertificateBundle bundle, out int port)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!TestPki.OpenSslExists)
            {
                port = 0;
                return null;
            }
            var openssl = new OpenSslLoginServer(bundle, sendCa: false);
            port = openssl.Port;
            return openssl;
        }
        var fake = new FakeLoginServer(bundle, sendCa: false);
        port = fake.Port;
        return fake;
    }

    [Fact]
    public async Task FindCaNeedsTheCaInTheChain()
    {
        using var server = LeafOnlyServer(TestPki.Bundle, out var port);
        if (server is null)
            return;
        var chain = await ServerCertificateProbe.FetchChainAsync("127.0.0.1", port, CertificateGenerator.DefaultPortal, Timeout);
        Assert.Single(chain);
        Assert.Throws<InvalidOperationException>(() => ServerCertificateProbe.FindCa(chain));
    }

    [Fact]
    public void FindCaRefusesAnUnrestrictedAuthority()
    {
        using var open = X509Certificate2.CreateFromPem(TestPki.SelfSignedCa("Open CA", null));
        using var leaf = X509Certificate2.CreateFromPem(TestPki.Bundle.ServerCertPem);
        var error = Assert.Throws<InvalidOperationException>(() => ServerCertificateProbe.FindCa([leaf, open]));
        Assert.Contains("not limited", error.Message);
    }
}
