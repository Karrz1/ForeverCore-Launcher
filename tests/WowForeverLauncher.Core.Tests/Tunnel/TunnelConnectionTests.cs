using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

/// <summary>The tunnel that opens or says why: cloudflared's lines, the fall back to HTTP/2, the reachability check of Cloudflare's edge and the wait's texts.</summary>
public class TunnelConnectionTests
{
    [Theory]
    [InlineData("2026-11-14T08:15:26Z ERR Failed to dial a quic connection: timeout: no recent network activity", "Failed to dial a quic connection: timeout: no recent network activity")]
    [InlineData("2026-11-14T08:15:26Z ERR Failed to request quick Tunnel: Post \"https://api.trycloudflare.com/tunnel\": EOF", "Failed to request quick Tunnel: Post \"https://api.trycloudflare.com/tunnel\": EOF")]
    [InlineData("2026-11-14T08:15:26Z WRN something went wrong: error code 1015", "something went wrong: error code 1015")]
    [InlineData("2026-11-14T08:15:26Z INF Starting tunnel tunnelID=abc", null)]
    [InlineData("2026-11-14T08:15:26Z INF Registered tunnel connection connIndex=0", null)]
    [InlineData("", null)]
    public void An_error_line_gives_the_reason(string line, string? reason) => Assert.Equal(reason, CloudflaredOutput.TryGetError(line));

    [Fact]
    public void A_long_reason_is_cut_to_160_characters()
    {
        var reason = CloudflaredOutput.TryGetError("2026-11-14T08:15:26Z ERR " + new string('x', 400))!;

        Assert.Equal(163, reason.Length);
        Assert.EndsWith("...", reason);
    }

    [Theory]
    [InlineData("2026-11-14T08:15:26Z INF Registered tunnel connection connIndex=0 location=cdg", true)]
    [InlineData("INF Connection 5b1f2c34-aaaa-bbbb-cccc-0123456789ab registered connIndex=1", true)]
    [InlineData("INF Connection terminated error=EOF", false)]
    public void Both_registered_wordings_count(string line, bool registered) => Assert.Equal(registered, CloudflaredOutput.IsRegistered(line));

    [Fact]
    public void The_api_address_in_an_error_line_is_no_tunnel_but_its_error_is_kept()
    {
        var state = new TunnelState();

        Assert.True(state.Apply("2026-11-14T08:15:26Z ERR Failed to request quick Tunnel: Post \"https://api.trycloudflare.com/tunnel\": EOF"));

        Assert.Equal("", state.Label);
        Assert.StartsWith("Failed to request quick Tunnel", state.Error);
    }

    [Fact]
    public void A_registered_connection_clears_the_error_and_later_errors_are_ignored()
    {
        var state = new TunnelState();
        state.Apply("https://fox.trycloudflare.com");
        state.Apply("2026-11-14T08:15:26Z ERR Failed to dial a quic connection: timeout");
        Assert.Equal("Failed to dial a quic connection: timeout", state.Error);

        Assert.True(state.Apply("INF Registered tunnel connection connIndex=0"));
        Assert.True(state.Ready);
        Assert.Equal("", state.Error);

        Assert.False(state.Apply("2026-11-14T08:15:30Z ERR Unable to establish connection with the second edge server"));
        Assert.Equal("", state.Error);
    }

    [Fact]
    public void Protocol_and_start_time_are_saved_and_an_old_file_means_the_default_protocol()
    {
        using var dir = new TempDir();
        new TunnelState { Pid = Environment.ProcessId, Protocol = TunnelState.Http2Protocol, StartedTicks = 639000000000000000 }.Save(dir.Path);

        var lines = File.ReadAllLines(TunnelState.StateFile(dir.Path));
        Assert.Contains("proto=http2", lines);
        Assert.Contains("started=639000000000000000", lines);
        var loaded = TunnelState.Load(dir.Path)!;
        Assert.Equal(TunnelState.Http2Protocol, loaded.Protocol);
        Assert.Equal(639000000000000000, loaded.StartedTicks);

        var old = TunnelState.Parse(["pid=5", "label=fox", "ready=0", "error="]);
        Assert.Equal(TunnelState.DefaultProtocol, old.Protocol);
        Assert.Equal(0, old.StartedTicks);
    }

    [Theory]
    [InlineData(true, "", false, 21, true)]     // QUIC, nothing registered after 20 s
    [InlineData(true, "", false, 20, false)]    // not yet: the limit is passed, not reached
    [InlineData(true, "", false, 5, false)]
    [InlineData(true, "", true, 60, false)]     // it opened over QUIC
    [InlineData(true, "http2", false, 60, false)]   // already on HTTP/2: no third try
    [InlineData(false, "", false, 60, false)]   // cloudflared is not running: the normal restart handles it
    public void Http2_is_tried_when_quic_did_not_open_in_time(bool running, string protocol, bool ready, int seconds, bool expected) =>
        Assert.Equal(expected, TunnelState.ShouldFallBackToHttp2(running, protocol, ready, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(20)));

    [Fact]
    public void The_wait_line_follows_what_the_host_is_doing()
    {
        Assert.Equal("tunnel.wait.name", TunnelHost.WaitKey(null));
        Assert.Equal("tunnel.wait.name", TunnelHost.WaitKey(new TunnelState()));
        Assert.Equal("tunnel.wait.edge", TunnelHost.WaitKey(new TunnelState { Label = "fox" }));
        Assert.Equal("tunnel.wait.http2", TunnelHost.WaitKey(new TunnelState { Label = "fox", Protocol = TunnelState.Http2Protocol }));
        Assert.Equal("tunnel.wait.name", TunnelHost.WaitKey(new TunnelState { Protocol = TunnelState.Http2Protocol }));
    }

    [Fact]
    public void The_wait_ends_with_the_real_error_and_the_log_file_or_with_the_no_name_text()
    {
        var previous = Localizer.Current.Language;
        Localizer.Current.SetLanguage(Localizer.English);
        try
        {
            var why = TunnelHost.FailureMessage("Failed to dial a quic connection: timeout");
            Assert.Contains("Failed to dial a quic connection: timeout", why);
            Assert.Contains(Path.Combine("tunnel", "cloudflared.log"), why);
            Assert.Equal(Localizer.Current.T("tunnel.err.noname"), TunnelHost.FailureMessage(""));
        }
        finally
        {
            Localizer.Current.SetLanguage(previous);
        }
    }

    [Theory]
    [InlineData("tunnel.wait.name")]
    [InlineData("tunnel.wait.edge")]
    [InlineData("tunnel.wait.http2")]
    public void Wait_texts_exist_in_both_languages_and_take_the_seconds(string key)
    {
        Assert.Contains("12", new Localizer().T(key, 12));
        var russian = new Localizer();
        russian.SetLanguage(Localizer.Russian);
        Assert.Contains("12", russian.T(key, 12));
        Assert.NotEqual(new Localizer().T(key), russian.T(key));
    }

    [Fact]
    public async Task The_edge_is_reachable_when_either_region_answers()
    {
        var asked = new List<string>();

        Assert.True(await CloudflaredEdge.IsReachableAsync((host, port, _) =>
        {
            asked.Add(host + ":" + port);
            return Task.FromResult(host.StartsWith("region2", StringComparison.Ordinal));
        }));
        Assert.Equal(["region1.v2.argotunnel.com:7844", "region2.v2.argotunnel.com:7844"], asked);

        asked.Clear();
        Assert.True(await CloudflaredEdge.IsReachableAsync((host, port, _) =>
        {
            asked.Add(host);
            return Task.FromResult(true);
        }));
        Assert.Single(asked);   // the first answer is enough
    }

    [Fact]
    public async Task The_edge_is_not_reachable_when_no_region_answers()
    {
        Assert.False(await CloudflaredEdge.IsReachableAsync((_, _, _) => Task.FromResult(false)));
    }
}
