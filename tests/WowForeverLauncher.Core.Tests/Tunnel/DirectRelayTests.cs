using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

public class DirectRelayTests
{
    private static readonly IPAddress Other = IPAddress.Parse("127.0.0.2");   // stands for the friend's PC

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    [Fact]
    public async Task The_game_port_on_this_pc_leads_to_the_same_port_of_the_server()
    {
        var port = FreePort();
        var server = new TcpListener(Other, port);
        server.Start();
        using var relay = new DirectRelay();
        try
        {
            Assert.Equal(IPAddress.Loopback, relay.Start(Other.ToString(), [port]));   // nothing of this PC's own on the port
            var accept = server.AcceptTcpClientAsync();
            using var game = new TcpClient();
            await game.ConnectAsync(IPAddress.Loopback, port);
            using var far = await accept.WaitAsync(TimeSpan.FromSeconds(10));

            await game.GetStream().WriteAsync("ping"u8.ToArray());
            var buffer = new byte[4];
            await far.GetStream().ReadExactlyAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("ping"u8.ToArray(), buffer);

            await far.GetStream().WriteAsync("pong"u8.ToArray());
            await game.GetStream().ReadExactlyAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("pong"u8.ToArray(), buffer);
        }
        finally
        {
            server.Stop();
        }
    }

    [Fact]
    public void A_port_taken_on_this_pc_is_reported_and_nothing_stays_bound()
    {
        var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var busy = ((IPEndPoint)taken.LocalEndpoint).Port;
        var free = FreePort();
        using var relay = new DirectRelay();
        try
        {
            var error = Assert.Throws<PortBusyException>(() => relay.Start(Other.ToString(), [free, busy], [IPAddress.Loopback]));
            Assert.Equal(busy, error.Port);
            Assert.False(relay.IsRunning);
            var again = new TcpListener(IPAddress.Loopback, free);
            again.Start();   // the first port was let go
            again.Stop();
        }
        finally
        {
            taken.Stop();
        }
    }

    private static readonly IPAddress Second = IPAddress.Parse("127.0.0.2");
    private static readonly IPAddress Lan = IPAddress.Parse("127.0.0.3");   // stands for the server on the home network
    private static readonly IReadOnlyList<IPAddress> Both = [IPAddress.Loopback, Second];

    // a player, 21 Nov 2026: this PC's own server holds the game ports on 127.0.0.1, and a server on the home network is played anyway
    [Fact]
    public async Task With_this_pcs_own_server_on_the_ports_the_relay_listens_on_127_0_0_2()
    {
        var port = FreePort();
        var own = new TcpListener(IPAddress.Loopback, port);   // this PC's own server (BindIP 127.0.0.1)
        own.Start();
        var lan = new TcpListener(Lan, port);
        lan.Start();
        using var relay = new DirectRelay();
        try
        {
            Assert.Equal(Second, relay.Start(Lan.ToString(), [port], Both));
            Assert.Equal(Second, relay.ListeningOn);
            Assert.Equal(Second, relay.Start(Lan.ToString(), [port], Both));   // Play again: the same relay, the same address

            var accept = lan.AcceptTcpClientAsync();
            using var game = new TcpClient();
            await game.ConnectAsync(Second, port);
            using var far = await accept.WaitAsync(TimeSpan.FromSeconds(10));
            await game.GetStream().WriteAsync("ping"u8.ToArray());
            var buffer = new byte[4];
            await far.GetStream().ReadExactlyAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("ping"u8.ToArray(), buffer);

            // this PC's own server still answers on 127.0.0.1
            var ownAccept = own.AcceptTcpClientAsync();
            using var local = new TcpClient();
            await local.ConnectAsync(IPAddress.Loopback, port);
            using var ownSide = await ownAccept.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            own.Stop();
            lan.Stop();
        }
    }

    [Fact]
    public void Taken_on_both_addresses_is_reported_for_127_0_0_1_and_nothing_stays_bound()
    {
        var busy = FreePort();
        var free = FreePort();
        var first = new TcpListener(IPAddress.Loopback, busy);
        var second = new TcpListener(Second, busy);
        first.Start();
        second.Start();
        using var relay = new DirectRelay();
        try
        {
            var error = Assert.Throws<PortBusyException>(() => relay.Start(Lan.ToString(), [free, busy], Both));
            Assert.Equal(busy, error.Port);
            Assert.False(relay.IsRunning);
            Assert.Null(relay.ListeningOn);
            foreach (var address in Both)
            {
                var again = new TcpListener(address, free);
                again.Start();   // the free port was let go on both
                again.Stop();
            }
        }
        finally
        {
            first.Stop();
            second.Stop();
        }
    }

    [Fact]
    public void Stop_forgets_the_address()
    {
        using var relay = new DirectRelay();
        Assert.Equal(IPAddress.Loopback, relay.Start(Lan.ToString(), [FreePort()], Both));
        relay.Stop();
        Assert.Null(relay.ListeningOn);
        Assert.False(relay.IsRunning);
    }
}
