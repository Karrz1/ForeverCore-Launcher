using System.Net;
using System.Net.Sockets;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>What the play button needs to know about a server's address before it touches the hosts file.</summary>
public static class PortalHosts
{
    /// <summary>The IPv4 address of <paramref name="address"/> (an address as typed, or a name to look up); null when it cannot be found.</summary>
    public static string? ResolveIPv4(string address)
    {
        if (IPAddress.TryParse(address, out var ip))
            return ip.ToString();
        try
        {
            foreach (var found in Dns.GetHostAddresses(address))
            {
                if (found.AddressFamily == AddressFamily.InterNetwork)
                    return found.ToString();
            }
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
        }
        return null;
    }

}
