using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

public class TunnelTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private static async Task<byte[]> ReadExactly(Stream stream, int count)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer).AsTask().WaitAsync(Wait);
        return buffer;
    }

    [Fact]
    public async Task Bytes_flow_both_ways_through_tls_websocket_and_bridge()
    {
        using var remote = new TunnelFixture();
        using var join = new TunnelJoin([remote.GamePort]);
        join.Start(remote.Endpoint, remote.Token);

        using var game = new TcpClient();
        await game.ConnectAsync(IPAddress.Loopback, remote.GamePort);
        var stream = game.GetStream();

        var payload = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7 + i / 251)).ToArray();
        var writing = Task.Run(async () => await stream.WriteAsync(payload));

        Assert.Equal(payload, await ReadExactly(stream, payload.Length));
        await writing.WaitAsync(Wait);
    }

    [Fact]
    public async Task Several_connections_are_independent()
    {
        using var remote = new TunnelFixture();
        using var join = new TunnelJoin([remote.GamePort]);
        join.Start(remote.Endpoint, remote.Token);

        async Task<bool> RoundTrip(byte marker)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, remote.GamePort);
            var data = Enumerable.Repeat(marker, 5000).ToArray();
            await client.GetStream().WriteAsync(data);
            return (await ReadExactly(client.GetStream(), data.Length)).SequenceEqual(data);
        }

        var results = await Task.WhenAll(Enumerable.Range(1, 5).Select(i => RoundTrip((byte)i)));

        Assert.All(results, Assert.True);
    }

    [Fact]
    public async Task Closing_the_game_connection_closes_the_far_side()
    {
        using var remote = new TunnelFixture();
        await using var ws = await remote.Endpoint.ConnectAsync(remote.Token, remote.GamePort, Wait);

        await ws.WriteAsync("x"u8.ToArray());
        Assert.Equal("x"u8.ToArray(), await ReadExactly(ws, 1));
        await ws.SendCloseAsync();

        Assert.Equal(0, await ws.ReadAsync(new byte[1]).AsTask().WaitAsync(Wait));
    }

    [Fact]
    public async Task Ping_reports_which_game_ports_answer()
    {
        using var remote = new TunnelFixture();

        var ping = await remote.Endpoint.PingAsync(remote.Token, Wait);

        Assert.NotNull(ping);
        Assert.True(ping.Milliseconds >= 0);
        Assert.Equal(new Dictionary<int, bool> { [remote.GamePort] = true }, ping.Ports);
    }

    [Fact]
    public async Task Ping_shows_a_stopped_game_server()
    {
        using var remote = new TunnelFixture(gameServerRunning: false);

        var ping = await remote.Endpoint.PingAsync(remote.Token, Wait);

        Assert.False(ping!.Ports[remote.GamePort]);
    }

    [Fact]
    public async Task Wrong_token_is_turned_away()
    {
        using var remote = new TunnelFixture();
        var wrong = TunnelBridge.NewToken();

        Assert.Null(await remote.Endpoint.PingAsync(wrong, Wait));
        var error = await Assert.ThrowsAsync<IOException>(() => remote.Endpoint.ConnectAsync(wrong, remote.GamePort, Wait));
        Assert.Contains("404", error.Message);
    }

    [Fact]
    public async Task A_port_outside_the_game_ports_is_refused()
    {
        using var remote = new TunnelFixture();

        var error = await Assert.ThrowsAsync<IOException>(() => remote.Endpoint.ConnectAsync(remote.Token, 22, Wait));

        Assert.Contains("400", error.Message);
    }

    [Fact]
    public async Task A_stopped_game_server_gives_bad_gateway()
    {
        using var remote = new TunnelFixture(gameServerRunning: false);

        var error = await Assert.ThrowsAsync<IOException>(() => remote.Endpoint.ConnectAsync(remote.Token, remote.GamePort, Wait));

        Assert.Contains("502", error.Message);
    }

    [Fact]
    public async Task A_self_signed_certificate_is_rejected_unless_validation_is_replaced()
    {
        using var remote = new TunnelFixture();
        var strict = new TunnelEndpoint { Host = remote.Endpoint.Host, Port = remote.Endpoint.Port };

        await Assert.ThrowsAsync<AuthenticationException>(() => strict.PingAsync(remote.Token, Wait));
    }

    [Fact]
    public async Task Connecting_to_a_dead_endpoint_fails_fast()
    {
        var dead = new TunnelEndpoint { Host = "127.0.0.1", Port = TunnelFixture.FreePort(), Tls = false };

        await Assert.ThrowsAnyAsync<Exception>(() => dead.PingAsync("0123456789abcdef0123", TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task A_silent_endpoint_times_out()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var endpoint = new TunnelEndpoint { Host = "127.0.0.1", Port = ((IPEndPoint)silent.LocalEndpoint).Port, Tls = false };

        await Assert.ThrowsAsync<IOException>(() => endpoint.ConnectAsync("0123456789abcdef0123", 1119, TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task Bridge_refuses_other_paths()
    {
        using var bridge = new TunnelBridge(TunnelBridge.NewToken());
        bridge.Start();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, bridge.Port);
        var stream = client.GetStream();
        await stream.WriteAsync("GET /index.html HTTP/1.1\r\nHost: x\r\n\r\n"u8.ToArray());

        var head = await WsStream.ReadHeadAsync(stream, 4096);

        Assert.StartsWith("HTTP/1.1 404", head);
    }

    [Fact]
    public void Join_start_is_idempotent_for_the_same_tunnel_and_restarts_for_another()
    {
        var port = TunnelFixture.FreePort();
        using var join = new TunnelJoin([port]);
        var a = TunnelEndpoint.ForLabel("alpha");
        var b = TunnelEndpoint.ForLabel("beta");
        const string token = "0123456789abcdef0123";

        join.Start(a, token);
        join.Start(a, token);
        Assert.True(join.IsRunningFor(a, token));
        Assert.False(join.IsRunningFor(b, token));

        join.Start(b, token);
        Assert.True(join.IsRunningFor(b, token));

        join.Stop();
        Assert.False(join.IsRunningFor(b, token));
        join.Start(a, token);
        Assert.True(join.IsRunningFor(a, token));
    }

    [Fact]
    public void Join_start_reports_the_busy_port_and_frees_the_others()
    {
        var free = TunnelFixture.FreePort();
        using var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var busy = ((IPEndPoint)taken.LocalEndpoint).Port;
        using var join = new TunnelJoin([free, busy]);

        var error = Assert.Throws<PortBusyException>(() => join.Start(TunnelEndpoint.ForLabel("alpha"), "0123456789abcdef0123"));

        Assert.Equal(busy, error.Port);
        var again = new TcpListener(IPAddress.Loopback, free);
        again.Start();
        again.Stop();
    }

    [Fact]
    public async Task Join_status_is_filled_in_by_a_background_probe()
    {
        using var remote = new TunnelFixture();
        using var join = new TunnelJoin([remote.GamePort]);

        TunnelPing? status = null;
        for (var i = 0; i < 100 && status == null; i++)
        {
            status = join.Status(remote.Endpoint, remote.Token);
            await Task.Delay(100);
        }

        Assert.NotNull(status);
        Assert.True(status.Ports[remote.GamePort]);
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("quick-brown-fox", true)]
    [InlineData("a1", true)]
    [InlineData("-a", false)]
    [InlineData("a-", false)]
    [InlineData("A", false)]
    [InlineData("a.b", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Label_validation(string? label, bool valid) => Assert.Equal(valid, TunnelEndpoint.IsValidLabel(label));

    [Fact]
    public void Label_validation_limits_length_to_63()
    {
        Assert.True(TunnelEndpoint.IsValidLabel(new string('a', 63)));
        Assert.False(TunnelEndpoint.IsValidLabel(new string('a', 64)));
    }

    [Fact]
    public void ForLabel_builds_the_trycloudflare_host()
    {
        var endpoint = TunnelEndpoint.ForLabel("fox");

        Assert.Equal("fox.trycloudflare.com", endpoint.Host);
        Assert.Equal(443, endpoint.Port);
        Assert.True(endpoint.Tls);
        Assert.Throws<ArgumentException>(() => TunnelEndpoint.ForLabel("Bad Name"));
    }

    [Fact]
    public void NewToken_is_20_lowercase_hex_and_unique()
    {
        var a = TunnelBridge.NewToken();

        Assert.Matches("^[0-9a-f]{20}$", a);
        Assert.NotEqual(a, TunnelBridge.NewToken());
        Assert.True(JoinCode.IsValidToken(a));
    }
}
