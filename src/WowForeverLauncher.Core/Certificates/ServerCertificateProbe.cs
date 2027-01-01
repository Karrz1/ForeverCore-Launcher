using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace WowForeverLauncher.Core.Certificates;

/// <summary>A CA found in a server's certificate chain, with the portal name its server certificate carries.</summary>
public sealed record ServerCa(X509Certificate2 Certificate, string Portal)
{
    public byte[] Der => Certificate.RawData;
    public string Pem => CertificateInspector.PemFromDer(Certificate.RawData);
    public string Sha256 => CertificateInspector.Sha256Hex(Certificate.RawData);
}

/// <summary>Connects to a login server over TLS and looks at the certificates it sends, the way the game client would meet them.</summary>
public static class ServerCertificateProbe
{
    /// <summary>The certificates the server sent, leaf first. Whatever they are, they are not trusted by this call.</summary>
    public static async Task<IReadOnlyList<X509Certificate2>> FetchChainAsync(string host, int port, string sni, TimeSpan timeout, CancellationToken cancel = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        cts.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cts.Token);
            return await ReadChainAsync(client.GetStream(), sni, cts.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("no answer");
        }
    }

    public static async Task<IReadOnlyList<X509Certificate2>> ReadChainAsync(Stream stream, string sni, CancellationToken cancel)
    {
        var received = new List<X509Certificate2>();
        var options = new SslClientAuthenticationOptions
        {
            TargetHost = sni,
            // only the certificates are read, nothing is trusted here: the chain is built offline against an empty trust list, so Windows
            // never goes to the network for a missing CA (AIA download, root update). With that lookup the probe of a server that sends no CA
            // depended on the PC's network and sometimes failed with "An unknown chain building error occurred" (test FindCaNeedsTheCaInTheChain).
            CertificateChainPolicy = new X509ChainPolicy
            {
                RevocationMode = X509RevocationMode.NoCheck,
                DisableCertificateDownloads = true,
                TrustMode = X509ChainTrustMode.CustomRootTrust,
            },
            RemoteCertificateValidationCallback = (_, certificate, chain, _) =>
            {
                if (certificate is not null)
                    received.Add(new X509Certificate2(certificate));
                // ExtraStore holds what the server sent besides its certificate. The built chain (ChainElements) is not used on
                // Windows: there it also holds a CA the system found by itself (its stores, or a certificate cached from an earlier
                // connection), so a server that sends no CA looked as if it did.
                if (chain is not null)
                    foreach (var extra in OperatingSystem.IsWindows()
                                 ? chain.ChainPolicy.ExtraStore.Cast<X509Certificate2>()
                                 : chain.ChainPolicy.ExtraStore.Concat(chain.ChainElements.Select(e => e.Certificate)))
                        if (!received.Any(c => c.RawData.AsSpan().SequenceEqual(extra.RawData)))
                            received.Add(new X509Certificate2(extra));
                return true;
            },
        };
        using var ssl = new SslStream(stream, leaveInnerStreamOpen: true);
        try
        {
            await ssl.AuthenticateAsClientAsync(options, cancel);
        }
        catch (Exception e) when (e is System.Security.Authentication.AuthenticationException or IOException)
        {
            if (received.Count == 0)
                throw new IOException("the server refused the handshake: " + e.Message, e);
        }
        return received;
    }

    /// <summary>
    /// Whether the certificate the server sends for <paramref name="sni"/> chains to <paramref name="caPem"/> (checked against that CA
    /// only, with its name constraints and the dates). Null when the server could not be reached or sent no certificate.
    /// </summary>
    public static async Task<bool?> HostCaTrustedAsync(string host, int port, string sni, string caPem, TimeSpan timeout, CancellationToken cancel = default)
    {
        try
        {
            var chain = await FetchChainAsync(host, port, sni, timeout, cancel);
            if (chain.Count == 0)
                return null;
            using var ca = CertificateInspector.FromPem(caPem);
            return CertificateInspector.VerifyAgainst(chain[0], ca) == ChainVerdict.Trusted;
        }
        catch (Exception e) when (e is IOException or SocketException or System.Security.Authentication.AuthenticationException)
        {
            return null;
        }
    }

    /// <summary>
    /// The CA in the chain that signed the leaf and is limited to actual.battle.net. Throws an <see cref="InvalidOperationException"/>
    /// with a message for the player when the server offers none (a CA not limited to our domain is never accepted).
    /// </summary>
    public static ServerCa FindCa(IReadOnlyList<X509Certificate2> chain)
    {
        if (chain.Count < 2)
            throw new InvalidOperationException("The server sent only its own certificate, without the certificate authority that signed it. It cannot be trusted from here.");
        var leaf = chain[0];
        var message = "The server's certificate was not signed by any certificate authority it sent.";
        foreach (var candidate in chain.Skip(1))
        {
            if (CertificateInspector.CheckCa(candidate) is { } problem)
            {
                message = problem;
                continue;
            }
            if (!CertificateInspector.SignedBy(leaf, candidate))
                continue;
            return new ServerCa(candidate, LeafPortal(leaf));
        }
        throw new InvalidOperationException(message);
    }

    /// <summary>Like <see cref="FindCa"/>, but the CA must be the one whose SHA-256 starts with <paramref name="hashPrefix"/> (from a join code).</summary>
    public static ServerCa PickCa(IReadOnlyList<X509Certificate2> chain, ReadOnlySpan<byte> hashPrefix)
    {
        if (chain.Count < 2)
            throw new InvalidOperationException("The server sent only its own certificate, without the certificate authority that signed it.");
        foreach (var candidate in chain.Skip(1))
        {
            if (!System.Security.Cryptography.SHA256.HashData(candidate.RawData).AsSpan().StartsWith(hashPrefix))
                continue;
            if (CertificateInspector.CheckCa(candidate) is { } problem)
                throw new InvalidOperationException(problem);
            if (!CertificateInspector.SignedBy(chain[0], candidate))
                throw new InvalidOperationException("The server's certificate was not signed by the certificate authority named in the code.");
            return new ServerCa(candidate, LeafPortal(chain[0]));
        }
        throw new InvalidOperationException("The server uses another certificate authority than the one named in the code.");
    }

    private static string LeafPortal(X509Certificate2 leaf) =>
        CertificateInspector.LeafName(leaf) ?? throw new InvalidOperationException($"The server's certificate is not for a name under {CertificateGenerator.Domain}.");
}
