using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tests.Certificates;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

public class JoinResolverTests
{
    private sealed class FakeNetwork : IJoinNetwork
    {
        public HashSet<(string Host, int Port)> Open { get; } = [];
        public Queue<TunnelPing?> Pings { get; } = new();
        public List<string> Probed { get; } = [];
        public int PingCalls { get; private set; }
        public TimeSpan? LastTimeout { get; private set; }

        public Task<bool> IsOpenAsync(string host, int port, TimeSpan timeout, CancellationToken cancel)
        {
            Probed.Add($"{host}:{port}");
            LastTimeout = timeout;
            return Task.FromResult(Open.Contains((host, port)));
        }

        public Task<TunnelPing?> PingTunnelAsync(TunnelEndpoint endpoint, string token, TimeSpan timeout, CancellationToken cancel)
        {
            PingCalls++;
            return Task.FromResult(Pings.Count > 0 ? Pings.Dequeue() : null);
        }

        public void OpenAll(string host)
        {
            foreach (var port in new[] { 1119, 8081, 8085 })
                Open.Add((host, port));
        }
    }

    private static JoinCode Code(Action<JoinCode> configure)
    {
        var code = new JoinCode { Address = "203.0.113.7", CaHash = new byte[16], Name = "Pals" };
        configure(code);
        return code;
    }

    private static TunnelPing AllUp => new(12, new Dictionary<int, bool> { [1119] = true, [8081] = true, [8085] = true });
    private sealed class FakeCertificates : IJoinCertificates
    {
        public HashSet<string> Rejected { get; } = [];
        public bool RejectTunnel { get; set; }
        public List<string> Asked { get; } = [];

        private static ServerCa Ca() => new(CertificateInspector.FromPem(TestPki.Bundle.CaCertPem), "trinity.actual.battle.net");

        public Task<ServerCa> FetchAsync(string address, JoinCode code, TimeSpan timeout, CancellationToken cancel)
        {
            Asked.Add(address);
            return Rejected.Contains(address)
                ? Task.FromException<ServerCa>(new InvalidOperationException("it is not the one in the code"))
                : Task.FromResult(Ca());
        }

        public Task<ServerCa> FetchThroughTunnelAsync(TunnelEndpoint endpoint, string token, JoinCode code, TimeSpan timeout, CancellationToken cancel) =>
            RejectTunnel
                ? Task.FromException<ServerCa>(new InvalidOperationException("it is not the one in the code"))
                : Task.FromResult(Ca());
    }


    private static JoinResolver Resolver(FakeNetwork network) =>
        new(network, new FakeCertificates()) { TunnelRetryDelay = TimeSpan.Zero };

    [Fact]
    public async Task Direct_address_with_all_ports_open_is_used()
    {
        var net = new FakeNetwork();
        net.OpenAll("203.0.113.7");

        var result = await Resolver(net).ResolveAsync(Code(_ => { }), null, default);

        Assert.Equal(new JoinResolution(JoinRoute.Direct, "203.0.113.7", null, null), result with { Ca = null });
        Assert.NotNull(result.Ca);
    }

    [Fact]
    public async Task Lan_address_is_tried_first_with_a_short_timeout()
    {
        var net = new FakeNetwork();
        net.OpenAll("192.168.1.5");

        var result = await Resolver(net).ResolveAsync(Code(c => c.Lan = "192.168.1.5"), null, default);

        Assert.Equal(JoinRoute.Lan, result.Route);
        Assert.Equal("192.168.1.5:1119", net.Probed[0]);
    }

    [Fact]
    public async Task Falls_back_from_lan_to_the_public_address()
    {
        var net = new FakeNetwork();
        net.OpenAll("203.0.113.7");

        var result = await Resolver(net).ResolveAsync(Code(c => c.Lan = "192.168.1.5"), null, default);

        Assert.Equal(JoinRoute.Direct, result.Route);
    }

    [Fact]
    public async Task Missing_ports_are_named_in_the_error()
    {
        var net = new FakeNetwork();
        net.Open.Add(("203.0.113.7", 1119));
        net.Open.Add(("203.0.113.7", 8081));

        var error = await Assert.ThrowsAsync<JoinException>(() => Resolver(net).ResolveAsync(Code(_ => { }), null, default));

        Assert.Contains("port 8085", error.Message);
    }

    [Fact]
    public async Task Unreachable_host_names_the_server_and_address()
    {
        var error = await Assert.ThrowsAsync<JoinException>(() => Resolver(new FakeNetwork()).ResolveAsync(Code(_ => { }), null, default));

        Assert.Contains("Pals does not answer at 203.0.113.7", error.Message);
    }

    [Fact]
    public async Task Tunnel_code_pings_the_tunnel_and_returns_its_host()
    {
        var net = new FakeNetwork();
        net.Pings.Enqueue(AllUp);
        var code = Code(c => { c.Address = "fox.trycloudflare.com"; c.Tunnel = "fox"; c.Token = "0123456789abcdef0123"; });

        var result = await Resolver(net).ResolveAsync(code, null, default);

        Assert.Equal(new JoinResolution(JoinRoute.Tunnel, "fox.trycloudflare.com", "fox", "0123456789abcdef0123"), result with { Ca = null });
        Assert.NotNull(result.Ca);
        Assert.Empty(net.Probed);
    }

    [Fact]
    public async Task Tunnel_ping_is_retried_before_giving_up()
    {
        var net = new FakeNetwork();
        net.Pings.Enqueue(null);
        net.Pings.Enqueue(null);
        net.Pings.Enqueue(AllUp);
        var code = Code(c => { c.Tunnel = "fox"; c.Token = "0123456789abcdef0123"; });

        await Resolver(net).ResolveAsync(code, null, default);
        Assert.Equal(3, net.PingCalls);

        var dead = new FakeNetwork();
        var error = await Assert.ThrowsAsync<JoinException>(() => Resolver(dead).ResolveAsync(code, null, default));
        Assert.Equal(4, dead.PingCalls);
        Assert.Contains("tunnel does not answer", error.Message);
    }

    [Fact]
    public async Task Tunnel_with_the_server_off_or_half_up_is_explained()
    {
        var code = Code(c => { c.Tunnel = "fox"; c.Token = "0123456789abcdef0123"; });
        var off = new FakeNetwork();
        off.Pings.Enqueue(new TunnelPing(5, new Dictionary<int, bool> { [1119] = false, [8081] = false, [8085] = false }));
        var half = new FakeNetwork();
        half.Pings.Enqueue(new TunnelPing(5, new Dictionary<int, bool> { [1119] = true, [8081] = true, [8085] = false }));

        var offError = await Assert.ThrowsAsync<JoinException>(() => Resolver(off).ResolveAsync(code, null, default));
        var halfError = await Assert.ThrowsAsync<JoinException>(() => Resolver(half).ResolveAsync(code, null, default));

        Assert.Contains("server is not running", offError.Message);
        Assert.Contains("port 8085", halfError.Message);
    }

    [Fact]
    public async Task All_ways_code_uses_the_tunnel_when_direct_fails()
    {
        var net = new FakeNetwork();
        net.Pings.Enqueue(AllUp);
        var code = Code(c => { c.AllWays = true; c.Tunnel = "fox"; c.Token = "0123456789abcdef0123"; c.Vpn = "100.64.0.2"; });

        var result = await Resolver(net).ResolveAsync(code, null, default);

        Assert.Equal(JoinRoute.Tunnel, result.Route);
    }

    [Fact]
    public async Task All_ways_code_falls_through_to_the_vpn()
    {
        var net = new FakeNetwork();
        net.OpenAll("100.64.0.2");
        var code = Code(c => { c.AllWays = true; c.Tunnel = "fox"; c.Token = "0123456789abcdef0123"; c.Vpn = "100.64.0.2"; });

        var result = await Resolver(net).ResolveAsync(code, null, default);

        Assert.Equal(new JoinResolution(JoinRoute.Vpn, "100.64.0.2", null, null), result with { Ca = null });
    }

    [Fact]
    public async Task All_ways_failure_mentions_every_attempt()
    {
        var code = Code(c => { c.AllWays = true; c.Tunnel = "fox"; c.Token = "0123456789abcdef0123"; });

        var error = await Assert.ThrowsAsync<JoinException>(() => Resolver(new FakeNetwork()).ResolveAsync(code, null, default));

        Assert.Contains("No way to Pals got through", error.Message);
        Assert.Contains("tunnel does not answer", error.Message);
    }

    [Fact]
    public async Task Progress_is_reported()
    {
        var net = new FakeNetwork();
        net.OpenAll("203.0.113.7");
        var steps = new List<string>();

        await Resolver(net).ResolveAsync(Code(_ => { }), new SyncProgress(steps.Add), default);

        Assert.Contains("Looking for Pals...", steps);
        Assert.Contains("Checking the game ports...", steps);
    }

    [Fact]
    public async Task The_host_certificate_found_on_the_way_comes_with_the_resolution()
    {
        var net = new FakeNetwork();
        net.OpenAll("203.0.113.7");
        var certificates = new FakeCertificates();

        var result = await new JoinResolver(net, certificates).ResolveAsync(Code(_ => { }), null, default);

        Assert.Equal("trinity.actual.battle.net", result.Ca!.Portal);
        Assert.Equal(["203.0.113.7"], certificates.Asked);
    }

    [Fact]
    public async Task A_certificate_that_does_not_match_the_code_rejects_the_address_before_the_other_ports_are_probed()
    {
        var net = new FakeNetwork();
        net.OpenAll("203.0.113.7");
        var certificates = new FakeCertificates();
        certificates.Rejected.Add("203.0.113.7");

        var error = await Assert.ThrowsAsync<JoinException>(() => new JoinResolver(net, certificates).ResolveAsync(Code(_ => { }), null, default));

        Assert.Contains("was not accepted: it is not the one in the code", error.Message);
        Assert.DoesNotContain("203.0.113.7:8081", net.Probed);
    }

    [Fact]
    public async Task A_bad_certificate_on_the_lan_address_lets_the_public_address_try()
    {
        var net = new FakeNetwork();
        net.OpenAll("192.168.1.5");
        net.OpenAll("203.0.113.7");
        var certificates = new FakeCertificates();
        certificates.Rejected.Add("192.168.1.5");

        var result = await new JoinResolver(net, certificates).ResolveAsync(Code(c => c.Lan = "192.168.1.5"), null, default);

        Assert.Equal(JoinRoute.Direct, result.Route);
    }

    [Fact]
    public async Task A_tunnel_whose_certificate_does_not_match_is_refused()
    {
        var net = new FakeNetwork();
        net.Pings.Enqueue(AllUp);
        var code = Code(c => { c.Tunnel = "fox"; c.Token = "0123456789abcdef0123"; });

        var error = await Assert.ThrowsAsync<JoinException>(() => new JoinResolver(net, new FakeCertificates { RejectTunnel = true }) { TunnelRetryDelay = TimeSpan.Zero }.ResolveAsync(code, null, default));

        Assert.Contains("was not accepted", error.Message);
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

public class ServerJoinerTests
{
    private static JoinCode Code(string name = "Pals", byte ca = 7) => new()
    {
        Address = "203.0.113.7",
        Name = name,
        CaHash = Enumerable.Repeat(ca, 16).ToArray(),
        PublicKey = new string('b', 64),
        RegionGroup = 5,
    };

    [Fact]
    public void Join_adds_selects_and_records_a_direct_server()
    {
        var settings = new LauncherSettings();
        var store = JoinedServerStore.Load(Path.Combine(Path.GetTempPath(), "does-not-exist.json"));

        var entry = ServerJoiner.Apply(settings, store, Code(), new JoinResolution(JoinRoute.Direct, "203.0.113.7", null, null));

        Assert.Equal(2, settings.Servers.Count);
        Assert.Equal("Pals", entry.Name);
        Assert.Equal("203.0.113.7", entry.Address);
        Assert.Equal(new string('B', 64), entry.PublicKey);
        Assert.Equal(5, entry.RegionGroup);
        Assert.Equal((1119, 8081, 8085), (entry.LoginPort, entry.RestPort, entry.WorldPort));
        Assert.Equal("Pals", settings.SelectedServer);
        Assert.Null(entry.Validate());
        Assert.False(entry.IsTunnel(store));
        Assert.Equal(new string('0', 0) + "07070707070707070707070707070707", store.Get("Pals")!.CaHash);
    }

    [Fact]
    public void The_portal_of_the_server_comes_from_the_host_certificate()
    {
        var settings = new LauncherSettings();
        var store = JoinedServerStore.Load(Path.Combine(Path.GetTempPath(), "does-not-exist.json"));
        var ca = new ServerCa(CertificateInspector.FromPem(TestPki.Bundle.CaCertPem), "glacier.actual.battle.net");

        var entry = ServerJoiner.Apply(settings, store, Code(), new JoinResolution(JoinRoute.Direct, "203.0.113.7", null, null, ca));

        Assert.Equal("glacier.actual.battle.net", entry.Portal);
        Assert.Null(entry.Validate());
    }

    [Fact]
    public void Join_through_a_tunnel_stores_label_and_token_beside_the_entry()
    {
        var settings = new LauncherSettings();
        var store = JoinedServerStore.Load(Path.Combine(Path.GetTempPath(), "does-not-exist.json"));

        var entry = ServerJoiner.Apply(settings, store, Code(), new JoinResolution(JoinRoute.Tunnel, "fox.trycloudflare.com", "fox", "0123456789abcdef0123"));

        Assert.True(entry.IsTunnel(store));
        var info = entry.GetJoinInfo(store)!;
        Assert.Equal("fox", info.Tunnel);
        Assert.Equal("0123456789abcdef0123", info.Token);
        Assert.Equal("fox.trycloudflare.com", info.Endpoint.Host);
    }

    [Fact]
    public void Joining_the_same_server_again_updates_it()
    {
        var settings = new LauncherSettings();
        var store = JoinedServerStore.Load(Path.Combine(Path.GetTempPath(), "does-not-exist.json"));
        ServerJoiner.Apply(settings, store, Code(), new JoinResolution(JoinRoute.Tunnel, "fox.trycloudflare.com", "fox", "0123456789abcdef0123"));

        var again = ServerJoiner.Apply(settings, store, Code(), new JoinResolution(JoinRoute.Tunnel, "cat.trycloudflare.com", "cat", "ffffffffffffffffffff"));

        Assert.Equal(2, settings.Servers.Count);
        Assert.Equal("cat.trycloudflare.com", again.Address);
        Assert.Equal("cat", store.Get("Pals")!.Tunnel);
    }

    [Fact]
    public void Another_server_with_the_same_name_gets_a_number()
    {
        var settings = new LauncherSettings();
        var store = JoinedServerStore.Load(Path.Combine(Path.GetTempPath(), "does-not-exist.json"));
        var direct = new JoinResolution(JoinRoute.Direct, "203.0.113.7", null, null);

        ServerJoiner.Apply(settings, store, Code(ca: 1), direct);
        var second = ServerJoiner.Apply(settings, store, Code(ca: 2), direct);
        var third = ServerJoiner.Apply(settings, store, Code(ca: 3), direct);

        Assert.Equal("Pals (2)", second.Name);
        Assert.Equal("Pals (3)", third.Name);
    }

    [Fact]
    public void An_unnamed_code_is_named_after_its_address_or_tunnel()
    {
        var settings = new LauncherSettings();
        var store = JoinedServerStore.Load(Path.Combine(Path.GetTempPath(), "does-not-exist.json"));
        var tunnel = Code("");
        tunnel.Tunnel = "fox";

        var entry = ServerJoiner.Apply(settings, store, tunnel, new JoinResolution(JoinRoute.Tunnel, "fox.trycloudflare.com", "fox", "0123456789abcdef0123"));

        Assert.Equal("fox", entry.Name);
    }

    [Fact]
    public void Store_persists_by_server_name_and_drops_broken_tunnel_entries()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "join-servers.json");
        var store = JoinedServerStore.Load(path);
        store.Set("Pals", new JoinedServerInfo { Tunnel = "fox", Token = "0123456789abcdef0123", CaHash = "AA" });
        store.Set("Broken", new JoinedServerInfo { Tunnel = "Not Valid", Token = "x" });
        store.Set("Direct", new JoinedServerInfo { CaHash = "BB" });
        store.Save(path);

        var loaded = JoinedServerStore.Load(path);

        Assert.Equal("fox", loaded.Get("Pals")!.Tunnel);
        Assert.Null(loaded.Get("Broken"));
        Assert.False(loaded.Get("Direct")!.IsTunnel);
        Assert.Equal("Direct", loaded.FindByCaHash("bb"));
        Assert.True(loaded.Remove("Pals"));
        Assert.Null(loaded.Get("Pals"));
    }

    [Fact]
    public void Store_survives_a_corrupt_file()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "join-servers.json");
        File.WriteAllText(path, "{ not json");

        Assert.Null(JoinedServerStore.Load(path).Get("anything"));
    }
}
