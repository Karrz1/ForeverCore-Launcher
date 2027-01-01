using System.Net;

namespace WowForeverLauncher.Core.Net;

/// <summary>Finds the address other PCs on the local network reach this PC at, and the addresses of VPN adapters (friends joining over a VPN).</summary>
public static class LanAddress
{
    private static readonly string[] VirtualMarkers =
    [
        "vpn", "tap-", "tun", "wireguard", "wintun", "virtual", "hyper-v", "vmware", "virtualbox", "radmin", "zerotier", "hamachi", "tailscale",
    ];

    // Linux and macOS adapters carry no description, only a short name (macOS: bridge = Internet Sharing and virtual machines, awdl/llw = AirDrop and
    // other Apple peer-to-peer links, vmnet/vnic/vmenet = VMware, Parallels and UTM).
    private static readonly string[] VirtualNamePrefixes = ["docker", "veth", "virbr", "br-", "vboxnet", "lxc", "podman", "wg", "zt", "bridge", "awdl", "llw", "anpi", "vmnet", "vnic", "vmenet"];

    private static readonly string[] VpnOrder = ["Radmin VPN", "ZeroTier", "Tailscale", "Hamachi", "VPN"];

    /// <summary>The adapter's IPv4 address on the route to the internet; real adapters (Ethernet, Wi-Fi) before virtual ones. Null when none has a gateway.</summary>
    public static string? Find(INetworkInterfaceSource? source = null)
    {
        source ??= new SystemNetworkInterfaces();
        return Find(source, realOnly: true) ?? Find(source, realOnly: false);
    }

    private static string? Find(INetworkInterfaceSource source, bool realOnly)
    {
        int best = source.BestInterfaceIndex();
        string? first = null;
        foreach (var ni in source.Interfaces())
        {
            if (!ni.IsUp || (realOnly && IsVirtual(ni)))
                continue;
            if (!ni.Ipv4Gateways.Any(g => !g.Equals(IPAddress.Any)))
                continue;
            var address = ni.Ipv4Addresses.FirstOrDefault(a => !IsLinkLocal(a.GetAddressBytes()));
            if (address is null)
                continue;
            if (ni.Ipv4Index == best)
                return address.ToString();
            first ??= address.ToString();
        }
        return first;
    }

    public static bool IsVirtual(NetworkInterfaceInfo ni)
    {
        if (ni.Kind == InterfaceKind.Other)
            return true;
        var text = (ni.Description + " " + ni.Name).ToLowerInvariant();
        if (VirtualMarkers.Any(text.Contains))
            return true;
        var name = ni.Name.ToLowerInvariant();
        return VirtualNamePrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal));
    }

    /// <summary>(label, address) of every up adapter address that looks like a VPN, ordered Radmin, ZeroTier, Tailscale, Hamachi, other.</summary>
    public static List<(string Label, string Address)> VpnAddresses(INetworkInterfaceSource? source = null)
    {
        source ??= new SystemNetworkInterfaces();
        var found = new List<(string Label, string Address)>();
        foreach (var ni in source.Interfaces())
        {
            if (!ni.IsUp)
                continue;
            var description = (ni.Description + " " + ni.Name).ToLowerInvariant();
            bool isVirtual = IsVirtual(ni);
            foreach (var address in ni.Ipv4Addresses)
                if (VpnLabel(description, address.GetAddressBytes(), isVirtual) is { } label)
                    found.Add((label, address.ToString()));
        }
        return [.. found.OrderBy(f => Array.IndexOf(VpnOrder, f.Label))];
    }

    /// <summary>Names the VPN an adapter belongs to from its description, else (virtual adapters only) from the address range the VPN hands out.</summary>
    public static string? VpnLabel(string lowerCaseDescription, ReadOnlySpan<byte> ipv4, bool isVirtual)
    {
        if (IsLinkLocal(ipv4))
            return null;
        if (lowerCaseDescription.Contains("radmin") || lowerCaseDescription.Contains("famatech"))
            return "Radmin VPN";
        if (lowerCaseDescription.Contains("zerotier"))
            return "ZeroTier";
        if (lowerCaseDescription.Contains("tailscale"))
            return "Tailscale";
        if (lowerCaseDescription.Contains("hamachi") || lowerCaseDescription.Contains("logmein"))
            return "Hamachi";
        if (!isVirtual)
            return null;
        return ipv4[0] switch
        {
            26 => "Radmin VPN",
            25 => "Hamachi",
            100 when ipv4[1] is >= 64 and < 128 => "Tailscale",
            _ => null,
        };
    }

    private static bool IsLinkLocal(ReadOnlySpan<byte> ipv4) => ipv4[0] == 169 && ipv4[1] == 254;
}
