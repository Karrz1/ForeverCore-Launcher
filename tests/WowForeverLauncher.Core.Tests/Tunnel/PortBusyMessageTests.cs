using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

public class PortBusyMessageTests
{
    [Fact]
    public void A_port_held_by_a_known_program_names_it()
    {
        var error = new PortBusyException(1119, denied: false, ownerName: "worldserver");

        Assert.Contains("Port 1119", error.Message);
        Assert.Contains("worldserver", error.Message);
        Assert.Equal("worldserver", error.OwnerName);
        Assert.False(error.Denied);
    }

    [Fact]
    public void A_port_held_by_an_unknown_program_says_so_plainly()
    {
        var error = new PortBusyException(8081, denied: false);

        Assert.Contains("Port 8081", error.Message);
        Assert.Contains("already in use", error.Message);
        Assert.Null(error.OwnerName);
    }

    [Fact]
    public void A_port_the_system_keeps_for_itself_names_the_fix()
    {
        var error = new PortBusyException(8085, denied: true);

        Assert.True(error.Denied);
        Assert.Contains("8085", error.Message);
        Assert.Contains("winnat", error.Message);
    }

    [Fact]
    public void Joining_a_tunnel_while_a_program_listens_on_a_game_port_names_the_port()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var busy = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var join = new TunnelJoin([busy]);

            var error = Assert.Throws<PortBusyException>(() => join.Start(TunnelEndpoint.ForLabel("alpha"), "0123456789abcdef0123"));

            Assert.Equal(busy, error.Port);
            Assert.Contains(busy.ToString(), error.Message);
        }
        finally
        {
            listener.Stop();
        }
    }
}

public class MacPortOwnerTests
{
    [Theory]
    [InlineData("p4242\ncworldserver\n", "worldserver")]
    [InlineData("p1\ncfirst\np2\ncsecond\n", "first")]
    [InlineData("p4242\n", null)]
    [InlineData("", null)]
    [InlineData("c\n", null)]
    public void The_command_is_read_from_lsof_field_output(string output, string? owner)
        => Assert.Equal(owner, WowForeverLauncher.Core.Tunnel.MacPortOwner.Parse(output));
}
