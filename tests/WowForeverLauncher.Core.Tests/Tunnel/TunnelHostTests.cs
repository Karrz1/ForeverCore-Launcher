using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

public class TunnelHostTests
{
    [Fact]
    public void State_round_trips_through_the_file_format()
    {
        using var dir = new TempDir();
        var state = new TunnelState
        {
            Pid = Environment.ProcessId,
            CloudflaredPid = 4242,
            Label = "fox",
            Token = "0123456789abcdef0123",
            Ready = true,
            Error = "line one\r\nline two",
        };

        state.Save(dir.Path);
        var loaded = TunnelState.Load(dir.Path)!;

        Assert.Equal(state.Pid, loaded.Pid);
        Assert.Equal(4242, loaded.CloudflaredPid);
        Assert.Equal("fox", loaded.Label);
        Assert.Equal("0123456789abcdef0123", loaded.Token);
        Assert.True(loaded.Ready);
        Assert.Equal("line one  line two", loaded.Error);
        Assert.Equal(
            ["pid=" + Environment.ProcessId, "cfpid=4242", "label=fox", "token=0123456789abcdef0123", "ready=1", "error=line one  line two", "proto=", "started=0"],
            File.ReadAllLines(TunnelState.StateFile(dir.Path)));
    }

    [Fact]
    public void State_of_a_dead_host_is_ignored()
    {
        using var dir = new TempDir();
        new TunnelState { Pid = int.MaxValue, Label = "fox" }.Save(dir.Path);

        Assert.Null(TunnelState.Load(dir.Path));
        Assert.Null(TunnelState.Load(Path.Combine(dir.Path, "nowhere")));
    }

    [Fact]
    public void State_parse_skips_garbage_lines()
    {
        var state = TunnelState.Parse(["junk", "=x", "pid=abc", "label= fox ", "ready=0", "unknown=1"]);

        Assert.Equal(0, state.Pid);
        Assert.Equal("fox", state.Label);
        Assert.False(state.Ready);
    }

    [Fact]
    public async Task Stop_without_a_running_host_just_clears_the_state_file()
    {
        using var dir = new TempDir();
        new TunnelState { Pid = int.MaxValue }.Save(dir.Path);

        await TunnelHost.StopAsync(dir.Path);

        Assert.False(File.Exists(TunnelState.StateFile(dir.Path)));
    }

    private static string WriteFakeCloudflared(string dir, string body)
    {
        var path = Path.Combine(dir, "fake-cloudflared");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static async Task<TunnelState> WaitFor(string root, Func<TunnelState, bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (TunnelState.Load(root) is { } state && condition(state))
                return state;
            await Task.Delay(50);
        }
        throw new TimeoutException("tunnel state never reached the expected value");
    }

    [Fact]
    public async Task Host_publishes_label_and_ready_then_stops_on_the_stop_file()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var dir = new TempDir();
        var fake = WriteFakeCloudflared(dir.Path,
            // the arguments are recorded before the ready line, so the test never reads the file while it is still being written
            "echo \"args: $*\" > \"$(dirname \"$0\")/args.txt\"\n" +
            "echo \"INF |  https://fake-tunnel-name.trycloudflare.com  |\" >&2\n" +
            "sleep 0.3\n" +
            "echo \"INF Registered tunnel connection connIndex=0\" >&2\n" +
            "exec sleep 60");
        var options = new TunnelHostOptions { Root = dir.Path, CloudflaredPath = fake, PollInterval = TimeSpan.FromMilliseconds(50) };

        var host = TunnelHost.RunAsync(options);
        var state = await WaitFor(dir.Path, s => s.Ready);

        Assert.Equal("fake-tunnel-name", state.Label);
        Assert.Matches("^[0-9a-f]{20}$", state.Token);
        Assert.True(state.CloudflaredPid > 0);
        var args = File.ReadAllText(Path.Combine(dir.Path, "args.txt")).Trim();
        Assert.Matches(@"^args: tunnel --no-autoupdate --url http://127\.0\.0\.1:\d+$", args);

        File.WriteAllText(TunnelState.StopFile(dir.Path), "stop");
        Assert.Equal(0, await host.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(File.Exists(TunnelState.StateFile(dir.Path)));
        Assert.False(File.Exists(TunnelState.StopFile(dir.Path)));
        Assert.True(await GoneWithin(state.CloudflaredPid, TimeSpan.FromSeconds(5)), "cloudflared was left running");
    }

    private static async Task<bool> GoneWithin(int pid, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (!IsRunning(pid))
                return true;
            await Task.Delay(50);
        }
        return !IsRunning(pid);
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited && !IsZombie(pid);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsZombie(int pid)
    {
        try
        {
            return OperatingSystem.IsLinux() && File.ReadAllText($"/proc/{pid}/stat").Contains(") Z ");
        }
        catch (IOException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Host_restarts_cloudflared_a_few_times_then_gives_up()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var dir = new TempDir();
        var counter = Path.Combine(dir.Path, "starts.txt");
        var fake = WriteFakeCloudflared(dir.Path, $"echo x >> \"{counter}\"\nexit 3");
        var options = new TunnelHostOptions
        {
            Root = dir.Path,
            CloudflaredPath = fake,
            MaxStarts = 3,
            RetryDelay = TimeSpan.FromMilliseconds(20),
            PollInterval = TimeSpan.FromMilliseconds(20),
        };

        Assert.Equal(0, await TunnelHost.RunAsync(options).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Equal(3, File.ReadAllLines(counter).Length);
        Assert.False(File.Exists(TunnelState.StateFile(dir.Path)));
    }

    [Fact]
    public async Task Host_starts_cloudflared_again_over_http2_when_quic_does_not_open_and_logs_it()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var dir = new TempDir();
        var fake = WriteFakeCloudflared(dir.Path,
            "echo \"args: $*\" >> \"$(dirname \"$0\")/args.txt\"\n" +
            "case \"$*\" in\n" +
            "  *http2*) echo \"INF |  https://fast-fox.trycloudflare.com  |\" >&2; sleep 0.2; echo \"INF Registered tunnel connection connIndex=0\" >&2 ;;\n" +
            "  *) echo \"INF |  https://slow-fox.trycloudflare.com  |\" >&2; echo \"2026-11-14T08:15:26Z ERR Failed to dial a quic connection: timeout\" >&2 ;;\n" +
            "esac\n" +
            "exec sleep 60");
        var options = new TunnelHostOptions
        {
            Root = dir.Path,
            CloudflaredPath = fake,
            PollInterval = TimeSpan.FromMilliseconds(50),
            Http2FallbackAfter = TimeSpan.FromMilliseconds(600),
        };

        var host = TunnelHost.RunAsync(options);
        var state = await WaitFor(dir.Path, s => s.Ready);

        Assert.Equal("fast-fox", state.Label);
        Assert.Equal(TunnelState.Http2Protocol, state.Protocol);
        Assert.Equal("", state.Error);
        var args = File.ReadAllLines(Path.Combine(dir.Path, "args.txt"));
        Assert.Equal(2, args.Length);
        Assert.DoesNotContain("--protocol", args[0]);
        Assert.Matches(@"^args: tunnel --no-autoupdate --protocol http2 --url http://127\.0\.0\.1:\d+$", args[1]);

        File.WriteAllText(TunnelState.StopFile(dir.Path), "stop");
        Assert.Equal(0, await host.WaitAsync(TimeSpan.FromSeconds(10)));

        var log = File.ReadAllText(TunnelHost.LogFile(dir.Path));
        Assert.Equal(Path.Combine(dir.Path, "tunnel", "cloudflared.log"), TunnelHost.LogFile(dir.Path));
        Assert.Contains("start: cloudflared tunnel --no-autoupdate --url", log);
        Assert.Contains("ERR Failed to dial a quic connection: timeout", log);
        Assert.Contains("starting again with --protocol http2", log);
        Assert.Contains("start: cloudflared tunnel --no-autoupdate --protocol http2 --url", log);
        Assert.Contains("Registered tunnel connection", log);
    }

    [Fact]
    public async Task Host_stays_on_quic_when_the_tunnel_opens_in_time()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var dir = new TempDir();
        var fake = WriteFakeCloudflared(dir.Path,
            "echo \"args: $*\" >> \"$(dirname \"$0\")/args.txt\"\n" +
            "echo \"INF |  https://quick-fox.trycloudflare.com  |\" >&2\n" +
            "echo \"INF Registered tunnel connection connIndex=0\" >&2\n" +
            "exec sleep 60");
        var options = new TunnelHostOptions
        {
            Root = dir.Path,
            CloudflaredPath = fake,
            PollInterval = TimeSpan.FromMilliseconds(50),
            Http2FallbackAfter = TimeSpan.FromMilliseconds(400),
        };

        var host = TunnelHost.RunAsync(options);
        await WaitFor(dir.Path, s => s.Ready);
        await Task.Delay(1000);

        Assert.Single(File.ReadAllLines(Path.Combine(dir.Path, "args.txt")));
        Assert.Equal(TunnelState.DefaultProtocol, TunnelState.Load(dir.Path)!.Protocol);

        File.WriteAllText(TunnelState.StopFile(dir.Path), "stop");
        Assert.Equal(0, await host.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Host_stops_cleanly_when_cloudflared_cannot_be_started()
    {
        using var dir = new TempDir();
        var options = new TunnelHostOptions { Root = dir.Path, CloudflaredPath = Path.Combine(dir.Path, "does-not-exist") };

        Assert.Equal(0, await TunnelHost.RunAsync(options).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(File.Exists(TunnelState.StateFile(dir.Path)));
    }
}
