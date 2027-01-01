using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class HostPickTests
{
    private static string FileOf(TempDir dir) => Path.Combine(dir.Path, "config", "friends-launcher.txt");

    [Theory]
    [InlineData(HostPick.Auto, "auto", HostWay.All)]
    [InlineData(HostPick.Tunnel, "tunnel", HostWay.Tunnel)]
    [InlineData(HostPick.Direct, "direct", HostWay.Ports)]
    [InlineData(HostPick.Vpn, "vpn", HostWay.Vpn)]
    public void A_pick_has_its_saved_word_and_its_way(HostPick pick, string word, HostWay way)
    {
        Assert.Equal(word, pick.Key());
        Assert.Equal(pick, HostPicks.Parse(word));
        Assert.Equal(way, pick.ToWay());
    }

    [Theory]
    [InlineData("")]
    [InlineData("AUTO")]
    [InlineData("ports")]
    [InlineData(null)]
    public void Words_that_are_not_one_of_the_four_are_no_pick(string? word) => Assert.Null(HostPicks.Parse(word));

    [Fact]
    public void The_window_lists_the_four_picks_in_order() =>
        Assert.Equal(new[] { HostPick.Auto, HostPick.Tunnel, HostPick.Direct, HostPick.Vpn }, HostPicks.All.ToArray());

    [Fact]
    public void Without_a_server_folder_only_the_tunnel_can_be_set_up()
    {
        Assert.Equal(HostPick.Tunnel, HostPicks.Effective(HostPick.Auto, directPossible: false));
        Assert.Equal(HostPick.Tunnel, HostPicks.Effective(HostPick.Vpn, directPossible: false));
        Assert.Equal(HostPick.Vpn, HostPicks.Effective(HostPick.Vpn, directPossible: true));
    }

    [Fact]
    public void A_new_or_old_file_without_pick_means_automatic()
    {
        using var dir = new TempDir();
        Assert.Equal(HostPick.Auto, new HostState(dir.Path, () => false).Pick);

        Directory.CreateDirectory(Path.GetDirectoryName(FileOf(dir))!);
        File.WriteAllLines(FileOf(dir), ["name=Pals", "mode=vpn"]);
        var state = new HostState(dir.Path, () => false);

        Assert.Equal(HostPick.Auto, state.Pick);
        Assert.Equal(HostWay.Vpn, state.Way);   // the way set up and the pick for the next Turn on are separate things
    }

    [Theory]
    [InlineData(HostPick.Auto, "pick=auto")]
    [InlineData(HostPick.Tunnel, "pick=tunnel")]
    [InlineData(HostPick.Direct, "pick=direct")]
    [InlineData(HostPick.Vpn, "pick=vpn")]
    public void The_pick_is_saved_and_loaded(HostPick pick, string line)
    {
        using var dir = new TempDir();
        var state = new HostState(dir.Path, () => false) { Pick = pick };
        state.Save();

        Assert.Contains(line, File.ReadAllLines(FileOf(dir)));
        Assert.Equal(pick, new HostState(dir.Path, () => false).Pick);
    }

    [Fact]
    public void An_unknown_pick_in_the_file_is_ignored()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.GetDirectoryName(FileOf(dir))!);
        File.WriteAllLines(FileOf(dir), ["pick=tunnel", "pick=carrier-pigeon"]);

        Assert.Equal(HostPick.Tunnel, new HostState(dir.Path, () => false).Pick);
    }

    [Fact]
    public void The_pick_does_not_change_the_way_that_is_set_up()
    {
        using var dir = new TempDir();
        var state = new HostState(dir.Path, () => false) { Pick = HostPick.Vpn };
        state.SetWay(HostWay.Tunnel);
        state.Save();

        var loaded = new HostState(dir.Path, () => false);

        Assert.Equal(HostPick.Vpn, loaded.Pick);
        Assert.Equal(HostWay.Tunnel, loaded.Way);
        Assert.Contains("mode=tunnel", File.ReadAllLines(FileOf(dir)));
    }

    [Theory]
    [InlineData(HostPick.Auto, true)]
    [InlineData(HostPick.Direct, true)]
    [InlineData(HostPick.Tunnel, false)]
    [InlineData(HostPick.Vpn, false)]
    public void Only_the_automatic_way_and_port_forwarding_open_router_ports(HostPick pick, bool opens) =>
        Assert.Equal(opens, pick.ToWay().OpensRouterPorts());

    [Fact]
    public void Router_ports_an_earlier_way_opened_count_as_traces_so_the_tunnel_closes_them()
    {
        using var dir = new TempDir();
        var state = new HostState(dir.Path, () => false) { Mapped = [1119, 8081, 8085] };

        Assert.True(state.DirectTraces);
        Assert.False(new HostState(dir.Path, () => false).DirectTraces);
    }
}
