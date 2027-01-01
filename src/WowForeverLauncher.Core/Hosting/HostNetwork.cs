using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>This PC's address in the home network and the subnet mask that goes with it.</summary>
public sealed record LanInfo(string Ip, string Mask);

public sealed record LanCandidate(string Name, NetworkInterfaceType Type, bool HasGateway, string Ip, string Mask);

public static partial class HostNetwork
{
    [GeneratedRegex(@"docker|veth|virbr|^br-|vmnet|vbox|virtualbox|vethernet|hyper-v|^tun|^tap|^wg|^zt|^utun|^bridge|^awdl|^llw|^anpi|^vnic|^vmenet|zerotier|radmin|hamachi|tailscale", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VirtualNames();

    public static LanInfo? FindLan() => Choose(Candidates());

    /// <summary>
    /// The network card that has a router (default gateway). A VPN or another virtual card often has one too and comes first; real
    /// network cards win, a virtual one is used only when it is the only card with a router. Addresses 127.x, 169.254.x and 0.x are skipped.
    /// </summary>
    public static LanInfo? Choose(IEnumerable<LanCandidate> candidates)
    {
        var usable = candidates
            .Where(c => c.HasGateway && !Regex.IsMatch(c.Ip, @"^(127\.|169\.254\.|0\.)"))
            .ToList();
        var real = usable.Where(c => c.Type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT && !VirtualNames().IsMatch(c.Name)).ToList();
        return (real.Count > 0 ? real : usable).Select(c => new LanInfo(c.Ip, c.Mask)).FirstOrDefault();
    }

    private static IEnumerable<LanCandidate> Candidates()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            var properties = nic.GetIPProperties();
            var gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            var address = properties.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.IPv4Mask is not null);
            if (address is not null)
                yield return new LanCandidate(nic.Name, nic.NetworkInterfaceType, gateway, address.Address.ToString(), address.IPv4Mask.ToString());
        }
    }

    /// <summary>The internet address the router has, as seen from outside; null when no service answers.</summary>
    public static async Task<string?> LookupPublicIpAsync(HttpClient http, CancellationToken cancel = default)
    {
        foreach (var url in new[] { "https://api.ipify.org", "https://checkip.amazonaws.com" })
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                var text = (await http.GetStringAsync(url, timeout.Token)).Trim();
                if (IsIpv4(text))
                    return text;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
            {
            }
        }
        return null;
    }

    public static bool IsIpv4(string text) =>
        Regex.IsMatch(text, @"^\d{1,3}(\.\d{1,3}){3}$") && IPAddress.TryParse(text, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;

    /// <summary>An IPv4 address, or a host name such as a dynamic DNS name.</summary>
    public static bool IsHostAddress(string text) => Regex.IsMatch(text, @"^[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?$");
}
