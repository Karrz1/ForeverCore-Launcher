using System.Net;
using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tests.Net;

public class MacNetworkTests
{
    private const string RouteGet = """
           route to: default
        destination: default
               mask: default
            gateway: 192.168.1.1
          interface: en0
              flags: <UP,GATEWAY,DONE,STATIC,PRIVATE>
         recvpipe  sendpipe  ssthresh  rtt,msec    rttvar  hopcount      mtu     expire
               0         0         0         0         0         0      1500         0
        """;

    private const string Netstat = """
        Routing tables

        Internet:
        Destination        Gateway            Flags               Netif Expire
        default            link#17            UCSIg           bridge100      !
        default            192.168.1.1        UGScg                 en0
        default            10.8.0.1           UGScIg               utun4
        127                127.0.0.1          UCS                   lo0
        127.0.0.1          127.0.0.1          UH                    lo0
        192.168.1/24       link#6             UCS                   en0      !
        """;

    [Fact]
    public void RouteGetNamesTheInterfaceOfTheDefaultRoute()
    {
        Assert.Equal("en0", DefaultRoute.InterfaceNameFromRouteGet(RouteGet));
        Assert.Equal("utun3", DefaultRoute.InterfaceNameFromRouteGet("   route to: default\n  interface: utun3\n"));
        Assert.Equal("en1", DefaultRoute.InterfaceNameFromRouteGet("interface: en1\r\nflags: <UP>\r\n"));
    }

    [Fact]
    public void RouteGetWithoutADefaultRouteHasNoInterface()
    {
        Assert.Null(DefaultRoute.InterfaceNameFromRouteGet("route: writing to routing socket: not in table\nroute: no such process"));
        Assert.Null(DefaultRoute.InterfaceNameFromRouteGet("  interface:  \n"));
        Assert.Null(DefaultRoute.InterfaceNameFromRouteGet(""));
    }

    [Fact]
    public void NetstatTakesTheFirstUpDefaultRouteThatIsNotBoundToOneInterface()
    {
        Assert.Equal("en0", DefaultRoute.InterfaceNameFromNetstat(Netstat));
        Assert.Null(DefaultRoute.InterfaceNameFromNetstat("Destination Gateway Flags Netif Expire\n127 127.0.0.1 UCS lo0\n"));
        Assert.Null(DefaultRoute.InterfaceNameFromNetstat("default 10.8.0.1 UGScIg utun4\ndefault link#17 UCSIg bridge100 !\n"));
        Assert.Null(DefaultRoute.InterfaceNameFromNetstat("default 192.168.1.1 Gc en0\n"));
        Assert.Null(DefaultRoute.InterfaceNameFromNetstat(""));
    }

    private static NetworkInterfaceInfo Adapter(string name, string address, InterfaceKind kind = InterfaceKind.Ethernet) =>
        new(name, name, kind, true, 1, [IPAddress.Parse("192.168.1.1")], [IPAddress.Parse(address)]);

    [Fact]
    public void MacVirtualAdaptersAreNotTheHomeNetwork()
    {
        foreach (var name in new[] { "bridge100", "awdl0", "llw0", "utun4", "anpi0", "vmnet8", "vnic0", "vmenet0" })
            Assert.True(LanAddress.IsVirtual(Adapter(name, "10.0.0.2")), name);
        Assert.False(LanAddress.IsVirtual(Adapter("en0", "192.168.1.20")));
        Assert.False(LanAddress.IsVirtual(Adapter("en1", "192.168.1.21", InterfaceKind.Wireless)));
    }

    [Fact]
    public void TheLanAddressIsTheCardOnTheDefaultRouteNotABridge()
    {
        var source = new FakeSource(Adapter("bridge100", "192.168.64.1"), Adapter("en0", "192.168.1.20"));
        Assert.Equal("192.168.1.20", LanAddress.Find(source));
    }

    private sealed class FakeSource(params NetworkInterfaceInfo[] adapters) : INetworkInterfaceSource
    {
        public IReadOnlyList<NetworkInterfaceInfo> Interfaces() => adapters;
        public int BestInterfaceIndex() => 1;
    }
}
