using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>How friends reach this PC; the numbers are the original's way ids (WayForm).</summary>
public enum HostWay
{
    Tunnel = 0,
    Vpn = 1,
    Ports = 2,
    /// <summary>Every way at once (the plain "Turn on").</summary>
    All = 3,
}

/// <summary>
/// What the host window keeps between runs: the server name, the way of hosting, the router ports it mapped and the last join code, in
/// <c>{root}/config/friends-launcher.txt</c> (the original's file and format). The tunnel's own state is <see cref="TunnelState"/>; whether the
/// servers listen for other PCs is read from the conf files (<paramref name="isBound"/>); <see cref="AddressSetting"/> is what the way asked
/// them to hand out ("auto" or an address), null while the direct ways are off.
/// </summary>
public sealed partial class HostState
{
    private readonly string root;
    private readonly Func<bool> isBound;

    public string Name { get; set; } = "";
    /// <summary>The internet address handed out (the direct ways); empty when there is none.</summary>
    public string Public { get; set; } = "";
    public string Lan { get; set; } = "";
    public string Code { get; set; } = "";
    /// <summary>The router's own address on the internet side, from UPnP.</summary>
    public string External { get; set; } = "";
    /// <summary>This PC's Radmin VPN / ZeroTier address when one was on at Turn on (all ways).</summary>
    public string VpnIp { get; set; } = "";
    public string VpnLabel { get; set; } = "";
    /// <summary>Port forwarding, a shared network or all ways, instead of the tunnel alone.</summary>
    public bool Direct { get; set; }
    /// <summary>With <see cref="Direct"/>: every way at once.</summary>
    public bool Auto { get; set; }
    /// <summary>With <see cref="Direct"/>: a shared network (Radmin VPN, ZeroTier, Tailscale, Hamachi) only.</summary>
    public bool Vpn { get; set; }
    public List<int> Mapped { get; set; } = [];
    /// <summary>The Connection choice of the host window; the next Turn on uses it (<c>pick=</c> in the file). Unknown words in the file are ignored.</summary>
    public HostPick Pick { get; set; } = HostPick.Auto;
    /// <summary>null when the direct ways are off, else "auto" or the address the servers hand out.</summary>
    public string? AddressSetting { get; set; }

    public HostState(string root, Func<bool> isBound)
    {
        this.root = root;
        this.isBound = isBound;
        Load();
    }

    private string FilePath => Path.Combine(root, "config", "friends-launcher.txt");

    public static string DefaultName()
    {
        var user = Environment.UserName;
        return (string.IsNullOrEmpty(user) ? "My" : user + "'s") + " Forever Bots";
    }

    /// <summary>Port forwarding on: the servers listen for other PCs and the way's address is set.</summary>
    public bool DirectOn => AddressSetting != null && isBound();

    /// <summary>Anything of the direct ways left to undo.</summary>
    public bool DirectTraces => AddressSetting != null || isBound() || Mapped.Count > 0;

    /// <summary>The tunnel helper runs (null when it does not).</summary>
    public TunnelState? Tunnel => TunnelState.Load(root);

    public bool On
    {
        get
        {
            if (Direct)
                return DirectOn;
            var tunnel = Tunnel;
            return tunnel is { Ready: true, Label.Length: > 0 };
        }
    }

    /// <summary>Anything left to undo, also after a Turn on that stopped half way: Turn off cleans it all up.</summary>
    public bool Traces => DirectTraces || Tunnel != null;

    public HostWay Way => !Direct ? HostWay.Tunnel : Auto ? HostWay.All : Vpn ? HostWay.Vpn : HostWay.Ports;

    public void SetWay(HostWay way)
    {
        Direct = way != HostWay.Tunnel;
        Vpn = way == HostWay.Vpn;
        Auto = way == HostWay.All;
    }

    [GeneratedRegex("^[0-9A-Fa-f]{64}$")]
    private static partial Regex KeyPattern();

    private void Load()
    {
        try
        {
            foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var eq = line.IndexOf('=');
                if (eq < 1)
                    continue;
                var value = line[(eq + 1)..].Trim();
                switch (line[..eq])
                {
                    case "name": Name = value; break;
                    case "public": Public = value; break;
                    case "lan": Lan = value; break;
                    case "code": Code = value; break;
                    case "external": External = value; break;
                    case "address": AddressSetting = value.Length > 0 ? value : null; break;
                    case "mode":
                        Direct = value is "direct" or "vpn" or "auto";
                        Vpn = value == "vpn";
                        Auto = value == "auto";
                        break;
                    case "vpnip": VpnIp = value; break;
                    case "vpnlabel": VpnLabel = value; break;
                    case "pick": Pick = HostPicks.Parse(value) ?? Pick; break;
                    case "upnp":
                        foreach (var part in value.Split(','))
                            if (int.TryParse(part, out var port))
                                Mapped.Add(port);
                        break;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        if (Name.Length == 0)
            Name = DefaultName();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllLines(FilePath,
            [
                "name=" + Name,
                "public=" + Public,
                "lan=" + Lan,
                "external=" + External,
                "upnp=" + string.Join(",", Mapped),
                "code=" + Code,
                "vpnip=" + VpnIp,
                "vpnlabel=" + VpnLabel,
                "address=" + AddressSetting,
                "mode=" + (Direct ? (Auto ? "auto" : Vpn ? "vpn" : "direct") : "tunnel"),
                "pick=" + Pick.Key(),
            ], new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The join code for the current settings; null when the CA, the tunnel or an address is missing. <paramref name="publicKey"/> and
    /// <paramref name="regionGroup"/> are the login key and region group of this PC's server (the defaults are left out of the code).
    /// </summary>
    public string? MakeCode(CertificateFiles certificates, string publicKey, int regionGroup)
    {
        byte[] ca;
        try
        {
            ca = Convert.FromHexString(certificates.ReadCaSha256());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or FormatException)
        {
            return null;
        }

        var code = new JoinCode { Name = Name, CaHash = ca[..16] };
        if (Direct)
        {
            var address = AddressSetting is null or "auto" ? Public : AddressSetting;
            if (string.IsNullOrEmpty(address))
                return null;
            code.Address = address;
            code.Lan = Lan.Length > 0 && Lan != address ? Lan : null;
            if (Auto)
            {
                code.AllWays = true;
                code.Vpn = VpnIp.Length > 0 && VpnIp != address ? VpnIp : null;
                if (Tunnel is { Ready: true, Label.Length: > 0 } open)
                {
                    code.Tunnel = open.Label;
                    code.Token = open.Token;
                }
            }
        }
        else
        {
            if (Tunnel is not { Ready: true, Label.Length: > 0 } open)
                return null;
            code.Tunnel = open.Label;
            code.Token = open.Token;
        }

        if (KeyPattern().IsMatch(publicKey))
            code.PublicKey = publicKey.ToUpperInvariant();
        code.RegionGroup = regionGroup;
        try
        {
            return code.Encode();
        }
        catch (ArgumentException)
        {
            return null;   // an address or name a code cannot hold
        }
    }
}
