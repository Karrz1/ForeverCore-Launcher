using System.ComponentModel;
using System.Diagnostics;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Tunnel;

public sealed class TunnelHostOptions
{
    /// <summary>Launcher data folder: holds <c>config/tunnel-host.*</c> and <c>tunnel/</c> (the cloudflared binary).</summary>
    public required string Root { get; init; }
    /// <summary>Overrides the cloudflared executable; tests point it at a fake.</summary>
    public string? CloudflaredPath { get; init; }
    public int MaxStarts { get; init; } = 5;
    public TimeSpan StartWindow { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>No connection registered this long after cloudflared started (QUIC over UDP is often blocked): it starts again with <c>--protocol http2</c>.</summary>
    public TimeSpan Http2FallbackAfter { get; init; } = TimeSpan.FromSeconds(20);
}

/// <summary>
/// "Let friends join" through Cloudflare: a background copy of the launcher (<c>--tunnel-host</c>) runs a
/// <see cref="TunnelBridge"/> plus a cloudflared quick tunnel pointing at it, publishes its status in
/// <see cref="TunnelState"/> and stops when the stop file appears.
/// </summary>
public static class TunnelHost
{
    public const string CommandLineFlag = "--tunnel-host";

    /// <summary>Everything cloudflared prints, and what the host does about it; new at each Turn on. Next to the cloudflared binary.</summary>
    public static string LogFile(string root) => Path.Combine(new CloudflaredInstaller(root).Folder, "cloudflared.log");

    /// <summary>The launcher's data folder (beside settings.json); the host process and the launcher must agree on it.</summary>
    public static string DefaultRoot => Path.GetDirectoryName(Settings.LauncherSettings.DefaultPath)!;

    /// <summary>The <c>--tunnel-host</c> process as the launcher starts it: speaks the launcher's language (its errors end up in the launcher's window). Returns the exit code.</summary>
    public static int RunHelper()
    {
        var settings = Settings.LauncherSettings.Load();
        Localizer.Current.SetLanguage(settings.Language ?? Localizer.DetectLanguage(null));
        return RunAsync(new TunnelHostOptions { Root = DefaultRoot }).GetAwaiter().GetResult();
    }

    /// <summary>Body of the <c>--tunnel-host</c> process. Returns its exit code.</summary>
    public static async Task<int> RunAsync(TunnelHostOptions options, CancellationToken cancel = default)
    {
        var root = options.Root;
        var stopFile = TunnelState.StopFile(root);
        DeleteQuietly(stopFile);

        var state = new TunnelState { Pid = Environment.ProcessId, Token = TunnelBridge.NewToken() };
        using var bridge = new TunnelBridge(state.Token);
        try
        {
            bridge.Start();
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or IOException)
        {
            state.Error = e.Message;
            state.Save(root);
            return 1;
        }
        state.Save(root);

        var exe = options.CloudflaredPath ?? new CloudflaredInstaller(root).ExePath;
        var starts = 0;
        var windowStart = DateTime.UtcNow;
        var cloudflaredStart = windowStart;
        Process? cloudflared = null;
        using var log = TunnelLog.Open(LogFile(root));
        try
        {
            while (!File.Exists(stopFile) && !cancel.IsCancellationRequested)
            {
                // QUIC (UDP 7844) is blocked on many networks, and cloudflared then keeps trying it for minutes: when no connection is registered
                // 20 s after the start, it starts again over HTTP/2 (TCP 7844) and stays on that.
                if (cloudflared is { HasExited: false } running && TunnelState.ShouldFallBackToHttp2(true, state.Protocol, state.Ready, DateTime.UtcNow - cloudflaredStart, options.Http2FallbackAfter))
                {
                    log.Write($"no connection over QUIC after {options.Http2FallbackAfter.TotalSeconds:0} s: starting again with --protocol http2");
                    await StopProcessAsync(running).ConfigureAwait(false);
                    running.Dispose();
                    cloudflared = null;
                    lock (state)
                    {
                        state.Protocol = TunnelState.Http2Protocol;
                        state.Label = "";
                        state.Ready = false;
                        state.Save(root);
                    }
                    cloudflaredStart = DateTime.UtcNow;
                    cloudflared = StartCloudflared(exe, root, bridge.Port, state, log);
                    if (cloudflared == null)
                        break;
                }
                if (cloudflared == null || cloudflared.HasExited)
                {
                    if (cloudflared != null)
                    {
                        log.Write($"cloudflared ended ({cloudflared.ExitCode})");
                        lock (state)
                        {
                            state.Ready = false;
                            state.Label = "";
                            if (state.Error.Length == 0)
                                state.Error = $"cloudflared ended ({cloudflared.ExitCode})";
                            state.Save(root);
                        }
                        cloudflared.Dispose();
                        cloudflared = null;
                    }

                    if (DateTime.UtcNow - windowStart > options.StartWindow)
                    {
                        starts = 0;
                        windowStart = DateTime.UtcNow;
                    }
                    if (starts >= options.MaxStarts)
                    {
                        lock (state)
                        {
                            state.Error = Localizer.Current.T("tunnel.err.gaveup");
                            state.Save(root);
                        }
                        break;
                    }
                    if (starts++ > 0)
                        await Task.Delay(options.RetryDelay, cancel).ConfigureAwait(false);

                    cloudflaredStart = DateTime.UtcNow;
                    cloudflared = StartCloudflared(exe, root, bridge.Port, state, log);
                    if (cloudflared == null)
                        break;
                }
                await Task.Delay(options.PollInterval, cancel).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            bridge.Stop();
            if (cloudflared != null)
            {
                try
                {
                    if (!cloudflared.HasExited)
                        cloudflared.Kill();
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                }
                cloudflared.Dispose();
            }
            TunnelState.Remove(root);
            DeleteQuietly(stopFile);
        }
        return 0;
    }

    private static async Task StopProcessAsync(Process process)
    {
        try
        {
            process.Kill();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or OperationCanceledException)
        {
        }
    }

    private static Process? StartCloudflared(string exe, string root, int bridgePort, TunnelState state, TunnelLog log)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? root,
        };
        info.ArgumentList.Add("tunnel");
        info.ArgumentList.Add("--no-autoupdate");
        if (state.Protocol == TunnelState.Http2Protocol)
        {
            info.ArgumentList.Add("--protocol");
            info.ArgumentList.Add("http2");
        }
        info.ArgumentList.Add("--url");
        info.ArgumentList.Add($"http://127.0.0.1:{bridgePort}");
        log.Write("start: cloudflared " + string.Join(' ', info.ArgumentList));

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new IOException("cloudflared did not start");
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            log.Write("could not start: " + e.Message);
            lock (state)
            {
                state.Error = e.Message;
                state.Save(root);
            }
            return null;
        }

        lock (state)
        {
            state.CloudflaredPid = process.Id;
            state.Error = "";
            state.StartedTicks = DateTime.UtcNow.Ticks;
            state.Save(root);
        }

        DataReceivedEventHandler onLine = (_, e) =>
        {
            if (e.Data == null)
                return;
            log.Write(e.Data);
            lock (state)
            {
                if (state.Apply(e.Data))
                    state.Save(root);
            }
        };
        process.ErrorDataReceived += onLine;
        process.OutputDataReceived += onLine;
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        return process;
    }

    /// <summary>Starts the background host process (a copy of this launcher), replacing any running one.</summary>
    public static async Task StartAsync(string root, CancellationToken cancel = default)
    {
        await StopAsync(root, cancel).ConfigureAwait(false);
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("cannot locate the launcher executable");
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        // Started with `dotnet Launcher.dll`: the host needs the dll path again.
        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        info.ArgumentList.Add(CommandLineFlag);
        Process.Start(info)?.Dispose();
    }

    /// <summary>The text key of what the wait line says: asking for a name, connecting to Cloudflare, or retrying over TCP (HTTP/2).</summary>
    internal static string WaitKey(TunnelState? state) =>
        state == null || state.Label.Length == 0 ? "tunnel.wait.name" : state.Protocol == TunnelState.Http2Protocol ? "tunnel.wait.http2" : "tunnel.wait.edge";

    /// <summary>What the player reads when the tunnel did not open: the last error cloudflared reported, else that no name came.</summary>
    internal static string FailureMessage(string lastError) =>
        lastError.Length > 0
            ? Localizer.Current.T("tunnel.err.why", lastError, Path.Combine("tunnel", "cloudflared.log"))
            : Localizer.Current.T("tunnel.err.noname");

    /// <summary>
    /// Waits until the tunnel has a name and an open edge connection. <paramref name="progress"/> (may be null) gets a line every second saying what the
    /// host is doing. Stops the host and throws, with the real error of cloudflared when there was one, if the tunnel does not open in time.
    /// </summary>
    public static async Task<TunnelState> WaitReadyAsync(string root, TimeSpan timeout, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var started = DateTime.UtcNow;
        var lastError = "";
        var polls = (int)(timeout.TotalSeconds * 4);
        for (var i = 0; i < polls; i++)
        {
            await Task.Delay(250, cancel).ConfigureAwait(false);
            var state = TunnelState.Load(root);
            if (state is { Ready: true, Label.Length: > 0 })
                return state;
            if (state == null && i > 20)
                break;   // the host ended
            if (state is { Error.Length: > 0 })
                lastError = state.Error;
            if (progress != null && i % 4 == 0)
                progress.Report(Localizer.Current.T(WaitKey(state), (int)(DateTime.UtcNow - started).TotalSeconds));
        }

        if (TunnelState.Load(root) is { Error.Length: > 0 } last)
            lastError = last.Error;
        var message = FailureMessage(lastError);
        await StopAsync(root, CancellationToken.None).ConfigureAwait(false);
        throw new IOException(message);
    }

    public static async Task StopAsync(string root, CancellationToken cancel = default)
    {
        var state = TunnelState.Load(root);
        if (state == null)
        {
            TunnelState.Remove(root);
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TunnelState.StopFile(root))!);
            await File.WriteAllTextAsync(TunnelState.StopFile(root), "stop", cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        for (var i = 0; i < 40 && TunnelState.IsHostAlive(state.Pid); i++)
            await Task.Delay(250, cancel).ConfigureAwait(false);

        foreach (var pid in new[] { state.Pid, state.CloudflaredPid })
        {
            if (pid <= 0)
                continue;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.HasExited && (pid == state.Pid || process.ProcessName.StartsWith("cloudflared", StringComparison.Ordinal)))
                    process.Kill();
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
            {
            }
        }
        TunnelState.Remove(root);
        DeleteQuietly(TunnelState.StopFile(root));
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
