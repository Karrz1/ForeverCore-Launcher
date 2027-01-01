namespace WowForeverLauncher.Core.Hosting;

/// <summary>The Connection choice of the host window (<c>pick=</c> in <c>friends-launcher.txt</c>): what the next Turn on does.</summary>
public enum HostPick
{
    /// <summary>Every way at once.</summary>
    Auto,
    Tunnel,
    /// <summary>Port forwarding.</summary>
    Direct,
    /// <summary>A shared network (Radmin VPN, ZeroTier, Tailscale, Hamachi).</summary>
    Vpn,
}

public static class HostPicks
{
    /// <summary>The window's order of buttons.</summary>
    public static IReadOnlyList<HostPick> All { get; } = [HostPick.Auto, HostPick.Tunnel, HostPick.Direct, HostPick.Vpn];

    /// <summary>The word saved in the file ("auto", "tunnel", "direct", "vpn"); also the suffix of the window's texts (<c>host.pick.&lt;key&gt;</c>).</summary>
    public static string Key(this HostPick pick) => pick switch
    {
        HostPick.Tunnel => "tunnel",
        HostPick.Direct => "direct",
        HostPick.Vpn => "vpn",
        _ => "auto",
    };

    /// <summary>The pick of a saved word, or null when it is not one of the four.</summary>
    public static HostPick? Parse(string? value) => value switch
    {
        "auto" => HostPick.Auto,
        "tunnel" => HostPick.Tunnel,
        "direct" => HostPick.Direct,
        "vpn" => HostPick.Vpn,
        _ => null,
    };

    public static HostWay ToWay(this HostPick pick) => pick switch
    {
        HostPick.Tunnel => HostWay.Tunnel,
        HostPick.Direct => HostWay.Ports,
        HostPick.Vpn => HostWay.Vpn,
        _ => HostWay.All,
    };

    /// <summary>The pick that applies: without a server folder of this PC's own (<paramref name="directPossible"/> false) only the tunnel can be set up.</summary>
    public static HostPick Effective(HostPick saved, bool directPossible) => directPossible ? saved : HostPick.Tunnel;
}

public static class HostWays
{
    /// <summary>
    /// Only the automatic way and port forwarding ask the router to open the game ports (UPnP). The tunnel goes out from this PC and a shared
    /// VPN network needs no router port, so neither touches the router.
    /// </summary>
    public static bool OpensRouterPorts(this HostWay way) => way is HostWay.All or HostWay.Ports;
}
