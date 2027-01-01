using System.Net;
using System.Net.Sockets;

namespace WowForeverLauncher.Core.Net;

public static class NetInfo
{
    /// <summary>
    /// True for loopback and for addresses that are only valid inside a network: 10/8, 172.16/12, 192.168/16 and the CGNAT range
    /// 100.64/10 that Tailscale and some ISPs use. Anything that is not an IPv4 address is false.
    /// </summary>
    public static bool IsPrivate(string? address)
    {
        if (address is null || !IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = ip.GetAddressBytes();
        return b[0] is 10 or 127
            || (b[0] == 172 && b[1] is >= 16 and < 32)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 100 && b[1] is >= 64 and < 128);
    }

    /// <summary>
    /// The IPv4 address for a literal address or a host name; null when the name does not resolve. The lookup is injectable for tests
    /// (default: DNS).
    /// </summary>
    public static async Task<string?> ResolveIpv4Async(string address, CancellationToken cancel = default,
        Func<string, CancellationToken, Task<IPAddress[]>>? lookup = null)
    {
        if (IPAddress.TryParse(address, out var literal))
            return literal.ToString();
        lookup ??= static (host, token) => Dns.GetHostAddressesAsync(host, token);
        try
        {
            var found = await lookup(address, cancel);
            return found.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            return null;
        }
    }
}
