using System.Net.Sockets;
using System.Security.Authentication;

namespace WowForeverLauncher.Core.Certificates;

/// <summary>Whether this PC's certificate store trusts the CA a server on another PC signs its login certificate with.</summary>
public static class HostCaCheck
{
    /// <summary>
    /// True when one of the certificate authorities the server sends is in <paramref name="trust"/>; false when none is (the game then drops
    /// the login with BLZ51901016); null when that could not be checked: no answer, or no chain (a lone certificate). The original's
    /// FriendCert.HostCaTrusted. Only the players' own "Join a friend" or "Add a server" puts a friend's CA in the store.
    /// </summary>
    public static async Task<bool?> IsTrustedAsync(ICertificateTrust trust, string host, int port, string sni, TimeSpan timeout, CancellationToken cancel = default)
    {
        try
        {
            var chain = await ServerCertificateProbe.FetchChainAsync(host, port, sni, timeout, cancel);
            if (chain.Count < 2)
                return null;
            for (var i = 1; i < chain.Count; i++)
            {
                if (trust.IsTrusted(CertificateInspector.PemFromDer(chain[i].RawData)))
                    return true;
            }
            return false;
        }
        catch (Exception e) when (e is IOException or SocketException or AuthenticationException)
        {
            return null;
        }
    }
}
