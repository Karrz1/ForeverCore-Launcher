using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Tests.Certificates;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class HostStateTests
{
    private const string Key = "AABBCCDD00112233445566778899AABBCCDDEEFF00112233445566778899AABB";

    private static CertificateFiles WriteCertificates(TempDir dir)
    {
        var files = new CertificateFiles(Path.Combine(dir.Path, "certs"));
        files.Write(TestPki.Bundle);
        return files;
    }

    private static void OpenTunnel(string root, string label = "fox", bool ready = true) =>
        new TunnelState { Pid = Environment.ProcessId, Label = label, Token = "0123456789abcdef0123", Ready = ready }.Save(root);

    [Fact]
    public void Without_a_file_the_name_is_the_default_and_everything_is_off()
    {
        using var dir = new TempDir();

        var state = new HostState(dir.Path, () => false);

        Assert.Equal(HostState.DefaultName(), state.Name);
        Assert.EndsWith(" Forever Bots", state.Name);
        Assert.False(state.On);
        Assert.False(state.Traces);
        Assert.Equal(HostWay.Tunnel, state.Way);
    }

    [Fact]
    public void Settings_survive_a_save_and_a_load()
    {
        using var dir = new TempDir();
        var state = new HostState(dir.Path, () => true)
        {
            Name = "Pals' realm",
            Public = "203.0.113.7",
            Lan = "192.168.1.20",
            External = "203.0.113.7",
            Code = "WFB-ABC",
            VpnIp = "26.1.2.3",
            VpnLabel = "Radmin VPN",
            AddressSetting = "auto",
            Mapped = [1119, 8085],
        };
        state.SetWay(HostWay.All);
        state.Save();

        var loaded = new HostState(dir.Path, () => true);

        Assert.Equal("Pals' realm", loaded.Name);
        Assert.Equal("203.0.113.7", loaded.Public);
        Assert.Equal("192.168.1.20", loaded.Lan);
        Assert.Equal("203.0.113.7", loaded.External);
        Assert.Equal("WFB-ABC", loaded.Code);
        Assert.Equal(("26.1.2.3", "Radmin VPN"), (loaded.VpnIp, loaded.VpnLabel));
        Assert.Equal("auto", loaded.AddressSetting);
        Assert.Equal([1119, 8085], loaded.Mapped);
        Assert.Equal(HostWay.All, loaded.Way);
        Assert.Contains("mode=auto", File.ReadAllText(Path.Combine(dir.Path, "config", "friends-launcher.txt")));
    }

    [Theory]
    [InlineData(HostWay.Tunnel, "tunnel")]
    [InlineData(HostWay.Vpn, "vpn")]
    [InlineData(HostWay.Ports, "direct")]
    [InlineData(HostWay.All, "auto")]
    public void The_way_is_stored_under_the_originals_mode_names(HostWay way, string mode)
    {
        using var dir = new TempDir();
        var state = new HostState(dir.Path, () => false);
        state.SetWay(way);
        state.Save();

        Assert.Contains("mode=" + mode, File.ReadAllText(Path.Combine(dir.Path, "config", "friends-launcher.txt")));
        Assert.Equal(way, new HostState(dir.Path, () => false).Way);
    }

    [Fact]
    public void Direct_ways_are_on_only_while_the_servers_listen_and_an_address_is_set()
    {
        using var dir = new TempDir();
        var bound = false;
        var state = new HostState(dir.Path, () => bound);
        state.SetWay(HostWay.Ports);

        Assert.False(state.DirectOn);
        Assert.False(state.DirectTraces);

        bound = true;
        Assert.False(state.DirectOn);   // listening, but no address set: half done, Turn off cleans up
        Assert.True(state.DirectTraces);

        state.AddressSetting = "auto";
        Assert.True(state.DirectOn);
        Assert.True(state.On);

        bound = false;
        Assert.False(state.On);
        Assert.True(state.Traces);

        state.AddressSetting = null;
        state.Mapped = [8085];
        Assert.True(state.DirectTraces);
    }

    [Fact]
    public void The_tunnel_is_on_when_the_helper_runs_and_cloudflare_has_a_name()
    {
        using var dir = new TempDir();
        var state = new HostState(dir.Path, () => false);

        OpenTunnel(dir.Path, label: "", ready: false);
        Assert.False(state.On);
        Assert.True(state.Traces);

        OpenTunnel(dir.Path);
        Assert.True(state.On);
    }

    [Fact]
    public void A_tunnel_code_holds_the_tunnel_name_and_key()
    {
        using var dir = new TempDir();
        var files = WriteCertificates(dir);
        OpenTunnel(dir.Path);
        var state = new HostState(dir.Path, () => false) { Name = "Pals" };

        var code = JoinCode.Decode(state.MakeCode(files, "02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69", 8))!;

        Assert.Equal(("fox", "0123456789abcdef0123", "Pals"), (code.Tunnel, code.Token, code.Name));
        Assert.False(code.AllWays);
        Assert.Equal(Convert.FromHexString(files.ReadCaSha256())[..16], code.CaHash);
        Assert.Equal(JoinCode.DefaultPublicKey, code.PublicKey, ignoreCase: true);
        Assert.Equal(8, code.RegionGroup);
    }

    [Fact]
    public void The_login_key_and_region_group_of_the_server_go_into_the_code_when_they_are_not_the_defaults()
    {
        using var dir = new TempDir();
        var files = WriteCertificates(dir);
        OpenTunnel(dir.Path);
        var state = new HostState(dir.Path, () => false);

        var code = JoinCode.Decode(state.MakeCode(files, Key.ToLowerInvariant(), 5))!;

        Assert.Equal(Key, code.PublicKey);
        Assert.Equal(5, code.RegionGroup);
        // not a key at all: the default one stays
        Assert.Equal(JoinCode.DefaultPublicKey, JoinCode.Decode(state.MakeCode(files, "nonsense", 8))!.PublicKey, ignoreCase: true);
    }

    [Fact]
    public void A_port_forwarding_code_holds_the_address_and_the_home_network()
    {
        using var dir = new TempDir();
        var files = WriteCertificates(dir);
        var state = new HostState(dir.Path, () => true) { Public = "203.0.113.7", Lan = "192.168.1.20", AddressSetting = "auto" };
        state.SetWay(HostWay.Ports);

        var code = JoinCode.Decode(state.MakeCode(files, Key, 8))!;

        Assert.Equal(("203.0.113.7", "192.168.1.20"), (code.Address, code.Lan));
        Assert.Null(code.Tunnel);
        Assert.False(code.AllWays);

        // an address typed by the host wins over the looked-up one, and the home network is left out when it is the address itself
        state.AddressSetting = "wow.example.org";
        var named = JoinCode.Decode(state.MakeCode(files, Key, 8))!;
        Assert.Equal("wow.example.org", named.Address);
        state.AddressSetting = "192.168.1.20";
        Assert.Null(JoinCode.Decode(state.MakeCode(files, Key, 8))!.Lan);
    }

    [Fact]
    public void An_all_ways_code_adds_the_shared_network_and_the_tunnel_when_it_is_open()
    {
        using var dir = new TempDir();
        var files = WriteCertificates(dir);
        var state = new HostState(dir.Path, () => true) { Public = "203.0.113.7", Lan = "192.168.1.20", VpnIp = "26.1.2.3", AddressSetting = "auto" };
        state.SetWay(HostWay.All);

        var without = JoinCode.Decode(state.MakeCode(files, Key, 8))!;
        Assert.True(without.AllWays);
        Assert.Equal("26.1.2.3", without.Vpn);
        Assert.Null(without.Tunnel);

        OpenTunnel(dir.Path);
        var with = JoinCode.Decode(state.MakeCode(files, Key, 8))!;
        Assert.Equal(("fox", "0123456789abcdef0123"), (with.Tunnel, with.Token));
    }

    [Fact]
    public void No_code_without_the_ca_the_tunnel_or_an_address()
    {
        using var dir = new TempDir();
        var noCertificates = new CertificateFiles(Path.Combine(dir.Path, "none"));
        OpenTunnel(dir.Path);
        Assert.Null(new HostState(dir.Path, () => false).MakeCode(noCertificates, Key, 8));

        var files = WriteCertificates(dir);
        TunnelState.Remove(dir.Path);
        Assert.Null(new HostState(dir.Path, () => false).MakeCode(files, Key, 8));

        var direct = new HostState(dir.Path, () => true) { AddressSetting = "auto" };
        direct.SetWay(HostWay.Ports);
        Assert.Null(direct.MakeCode(files, Key, 8));   // no address looked up yet
    }
}
