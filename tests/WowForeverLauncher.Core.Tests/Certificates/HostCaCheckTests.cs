using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Tests.Certificates;

public class HostCaCheckTests
{
    private sealed class Trust(params string[] trusted) : ICertificateTrust
    {
        public string Description => "fake";
        public bool IsTrusted(string caPem) => trusted.Any(t => CertificateInspector.Sha256Hex(CertificateInspector.DerFromPem(t)) == CertificateInspector.Sha256Hex(CertificateInspector.DerFromPem(caPem)));
        public Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default) => throw new NotSupportedException();
        public Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default) => throw new NotSupportedException();
    }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [OpenSslFact]
    public async Task TrueWhenTheServersCaIsInTheStore()
    {
        using var server = new ServerCertificateProbeTests.OpenSslLoginServer(TestPki.Bundle);
        Assert.True(await HostCaCheck.IsTrustedAsync(new Trust(TestPki.Bundle.CaCertPem), "127.0.0.1", server.Port, CertificateGenerator.DefaultPortal, Timeout));
    }

    [OpenSslFact]
    public async Task FalseWhenTheStoreHasAnotherCa()
    {
        using var server = new ServerCertificateProbeTests.OpenSslLoginServer(TestPki.Bundle);
        Assert.False(await HostCaCheck.IsTrustedAsync(new Trust(TestPki.Other.CaCertPem), "127.0.0.1", server.Port, CertificateGenerator.DefaultPortal, Timeout));
    }

    [Fact]
    public async Task NullWhenTheServerSendsNoChain()
    {
        using var server = ServerCertificateProbeTests.LeafOnlyServer(TestPki.Bundle, out var port);
        if (server is null)
            return;   // Windows without openssl: no server that leaves the CA out
        Assert.Null(await HostCaCheck.IsTrustedAsync(new Trust(TestPki.Bundle.CaCertPem), "127.0.0.1", port, CertificateGenerator.DefaultPortal, Timeout));
    }

    [Fact]
    public async Task NullWhenNobodyAnswers()
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        Assert.Null(await HostCaCheck.IsTrustedAsync(new Trust(), "127.0.0.1", port, CertificateGenerator.DefaultPortal, TimeSpan.FromSeconds(2)));
    }
}
