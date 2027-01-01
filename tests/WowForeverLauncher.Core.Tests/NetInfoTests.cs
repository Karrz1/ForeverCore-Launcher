using System.Net;
using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tests;

public class NetInfoTests
{
    private sealed class FakeInterfaces(int best, params NetworkInterfaceInfo[] list) : INetworkInterfaceSource
    {
        public IReadOnlyList<NetworkInterfaceInfo> Interfaces() => list;
        public int BestInterfaceIndex() => best;
    }

    private static NetworkInterfaceInfo Nic(string name, string address, int index, InterfaceKind kind = InterfaceKind.Ethernet,
        string gateway = "192.168.1.1", bool up = true, string? description = null)
        => new(name, description ?? name, kind, up, index, gateway.Length == 0 ? [] : [IPAddress.Parse(gateway)], [IPAddress.Parse(address)]);

    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.255", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("172.15.0.1", false)]
    [InlineData("192.168.0.9", true)]
    [InlineData("192.169.0.9", false)]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.127.9.9", true)]
    [InlineData("100.128.0.1", false)]
    [InlineData("127.0.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("::1", false)]
    [InlineData("not an ip", false)]
    [InlineData(null, false)]
    public void IsPrivate(string? address, bool expected) => Assert.Equal(expected, NetInfo.IsPrivate(address));

    [Fact]
    public async Task ResolveIpv4()
    {
        Task<IPAddress[]> Lookup(string host, CancellationToken _) => host switch
        {
            "play.example.org" => Task.FromResult(new[] { IPAddress.IPv6Loopback, IPAddress.Parse("203.0.113.5") }),
            "v6only.example.org" => Task.FromResult(new[] { IPAddress.IPv6Loopback }),
            _ => throw new System.Net.Sockets.SocketException(),
        };
        Assert.Equal("203.0.113.5", await NetInfo.ResolveIpv4Async("play.example.org", default, Lookup));
        Assert.Null(await NetInfo.ResolveIpv4Async("v6only.example.org", default, Lookup));
        Assert.Null(await NetInfo.ResolveIpv4Async("nope.example.org", default, Lookup));
        Assert.Equal("1.2.3.4", await NetInfo.ResolveIpv4Async("1.2.3.4", default, (_, _) => throw new InvalidOperationException()));
    }

    [Fact]
    public void LanPrefersTheBestInterface()
    {
        var source = new FakeInterfaces(7,
            Nic("eth0", "192.168.1.20", 2),
            Nic("wlan0", "192.168.1.30", 7, InterfaceKind.Wireless));
        Assert.Equal("192.168.1.30", LanAddress.Find(source));
    }

    [Fact]
    public void LanFallsBackToFirstUsableWhenBestUnknown()
    {
        var source = new FakeInterfaces(-1,
            Nic("lo", "127.0.0.1", 1, InterfaceKind.Other, gateway: ""),
            Nic("eth1", "10.0.0.5", 3, up: false),
            Nic("eth0", "10.0.0.6", 2),
            Nic("eth2", "10.0.0.7", 4));
        Assert.Equal("10.0.0.6", LanAddress.Find(source));
    }

    [Fact]
    public void LanSkipsVirtualUnlessNothingElse()
    {
        var vpnOnly = new FakeInterfaces(-1, Nic("tailscale0", "100.90.1.2", 5, InterfaceKind.Other, gateway: "100.64.0.1"));
        Assert.Equal("100.90.1.2", LanAddress.Find(vpnOnly));

        var both = new FakeInterfaces(5,
            Nic("docker0", "172.17.0.1", 4),
            Nic("tun0", "10.8.0.2", 5, InterfaceKind.Other),
            Nic("enp3s0", "192.168.1.40", 2));
        Assert.Equal("192.168.1.40", LanAddress.Find(both));
    }

    [Fact]
    public void LanIgnoresLinkLocalAndAdaptersWithoutGateway()
    {
        var source = new FakeInterfaces(-1,
            Nic("eth0", "169.254.3.4", 2),
            Nic("eth1", "192.168.5.5", 3, gateway: ""),
            Nic("eth2", "192.168.5.6", 4, gateway: "0.0.0.0"));
        Assert.Null(LanAddress.Find(source));
    }

    [Fact]
    public void VpnAddressesAreLabelledAndOrdered()
    {
        var source = new FakeInterfaces(-1,
            Nic("ts", "100.100.1.1", 2, InterfaceKind.Other, description: "Tailscale Tunnel"),
            Nic("Radmin VPN", "26.1.2.3", 3, InterfaceKind.Other),
            Nic("eth0", "192.168.1.2", 4),
            Nic("unknown-vpn", "25.4.5.6", 5, InterfaceKind.Other),
            Nic("down-hamachi", "25.9.9.9", 6, InterfaceKind.Other, up: false),
            Nic("zt0", "169.254.1.1", 7, description: "ZeroTier One"));
        Assert.Equal([("Radmin VPN", "26.1.2.3"), ("Tailscale", "100.100.1.1"), ("Hamachi", "25.4.5.6")], LanAddress.VpnAddresses(source));
    }

    [Theory]
    [InlineData("zerotier one", new byte[] { 10, 147, 1, 1 }, false, "ZeroTier")]
    [InlineData("hamachi", new byte[] { 25, 1, 1, 1 }, false, "Hamachi")]
    [InlineData("logmein hamachi", new byte[] { 5, 1, 1, 1 }, true, "Hamachi")]
    [InlineData("realtek", new byte[] { 26, 1, 1, 1 }, false, null)]
    [InlineData("tap-windows", new byte[] { 26, 1, 1, 1 }, true, "Radmin VPN")]
    [InlineData("wintun", new byte[] { 100, 64, 0, 1 }, true, "Tailscale")]
    [InlineData("wintun", new byte[] { 100, 128, 0, 1 }, true, null)]
    [InlineData("radmin", new byte[] { 169, 254, 1, 1 }, true, null)]
    public void VpnLabel(string description, byte[] address, bool isVirtual, string? expected)
        => Assert.Equal(expected, LanAddress.VpnLabel(description, address, isVirtual));

    [Fact]
    public void DefaultRouteIsLowestMetricUpRoute()
    {
        string[] table =
        [
            "Iface\tDestination\tGateway \tFlags\tRefCnt\tUse\tMetric\tMask\t\tMTU\tWindow\tIRTT",
            "wlan0\t00000000\t0101A8C0\t0003\t0\t0\t600\t00000000\t0\t0\t0",
            "eth0\t00000000\t0101A8C0\t0003\t0\t0\t100\t00000000\t0\t0\t0",
            "eth1\t00000000\t0101A8C0\t0002\t0\t0\t10\t00000000\t0\t0\t0",
            "eth0\t0001A8C0\t00000000\t0001\t0\t0\t100\t00FFFFFF\t0\t0\t0",
        ];
        Assert.Equal("eth0", DefaultRoute.InterfaceName(table));
        Assert.Null(DefaultRoute.InterfaceName(table.Take(1)));
    }

    private sealed class ScriptedHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests.Add(request.RequestUri!);
            return respond(request, cancel);
        }
    }

    private static Task<HttpResponseMessage> Ok(string body) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });

    [Fact]
    public async Task PublicIpReturnsTheFirstValidAnswer()
    {
        var handler = new ScriptedHandler((_, _) => Ok("203.0.113.9\n"));
        using var lookup = new PublicIpLookup(handler);
        Assert.Equal("203.0.113.9", await lookup.LookupAsync());
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task PublicIpSkipsFailingAndGarbageServices()
    {
        var handler = new ScriptedHandler((r, _) => r.RequestUri!.Host switch
        {
            "a.test" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
            "b.test" => Ok("<html>blocked</html>"),
            "c.test" => Ok("999.1.1.1"),
            _ => Ok("198.51.100.4"),
        });
        using var lookup = new PublicIpLookup(handler, ["https://a.test", "https://b.test", "https://c.test", "https://d.test"]);
        Assert.Equal("198.51.100.4", await lookup.LookupAsync());
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task PublicIpTimesOutPerServiceThenTriesNext()
    {
        var handler = new ScriptedHandler(async (r, cancel) =>
        {
            if (r.RequestUri!.Host == "slow.test")
                await Task.Delay(Timeout.Infinite, cancel);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("192.0.2.1") };
        });
        using var lookup = new PublicIpLookup(handler, ["https://slow.test", "https://fast.test"], TimeSpan.FromMilliseconds(100));
        Assert.Equal("192.0.2.1", await lookup.LookupAsync());
    }

    [Fact]
    public async Task PublicIpIsNullWhenNothingAnswers()
    {
        using var lookup = new PublicIpLookup(new ScriptedHandler((_, _) => throw new HttpRequestException("offline")));
        Assert.Null(await lookup.LookupAsync());
    }

    [Fact]
    public async Task PublicIpHonoursCallerCancellation()
    {
        using var cts = new CancellationTokenSource();
        var handler = new ScriptedHandler(async (_, cancel) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancel);
            return new HttpResponseMessage();
        });
        using var lookup = new PublicIpLookup(handler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.LookupAsync(cts.Token));
    }

    [Fact]
    public async Task SendsAUserAgent()
    {
        string? agent = null;
        var handler = new ScriptedHandler((r, _) => { agent = r.Headers.UserAgent.ToString(); return Ok("1.1.1.1"); });
        using var lookup = new PublicIpLookup(handler);
        await lookup.LookupAsync();
        Assert.Equal("wow-forever-launcher", agent);
    }
}
