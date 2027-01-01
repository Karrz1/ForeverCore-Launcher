using System.Diagnostics;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// Status of the tunnel-host process, shared with the launcher through <c>{root}/config/tunnel-host.txt</c>
/// (same key=value format as the Windows launcher).
/// </summary>
public sealed class TunnelState
{
    /// <summary>cloudflared's own default (QUIC over UDP first).</summary>
    public const string DefaultProtocol = "";
    /// <summary>cloudflared over TCP: the host switches to it when QUIC did not open in time (QUIC is often blocked).</summary>
    public const string Http2Protocol = "http2";

    public int Pid { get; set; }
    public int CloudflaredPid { get; set; }
    public string Label { get; set; } = "";
    public string Token { get; set; } = "";
    public string Error { get; set; } = "";
    public bool Ready { get; set; }
    /// <summary><see cref="DefaultProtocol"/> or <see cref="Http2Protocol"/>.</summary>
    public string Protocol { get; set; } = DefaultProtocol;
    /// <summary>When the current cloudflared started (UTC ticks), for the window's progress line; 0 when unknown.</summary>
    public long StartedTicks { get; set; }

    public static string StateFile(string root) => Path.Combine(root, "config", "tunnel-host.txt");
    public static string StopFile(string root) => Path.Combine(root, "config", "tunnel-host.stop");

    public void Save(string root)
    {
        var path = StateFile(root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllLines(temp,
        [
            "pid=" + Pid,
            "cfpid=" + CloudflaredPid,
            "label=" + Label,
            "token=" + Token,
            "ready=" + (Ready ? 1 : 0),
            "error=" + Error.Replace('\r', ' ').Replace('\n', ' '),
            "proto=" + Protocol,
            "started=" + StartedTicks,
        ]);
        File.Move(temp, path, overwrite: true);
    }

    public static void Remove(string root)
    {
        try
        {
            File.Delete(StateFile(root));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The saved state, or null when there is none or its host process is gone.</summary>
    public static TunnelState? Load(string root)
    {
        TunnelState state;
        try
        {
            state = Parse(File.ReadAllLines(StateFile(root)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return IsHostAlive(state.Pid) ? state : null;
    }

    internal static TunnelState Parse(IEnumerable<string> lines)
    {
        var state = new TunnelState();
        foreach (var line in lines)
        {
            var eq = line.IndexOf('=');
            if (eq < 1)
                continue;
            var value = line[(eq + 1)..].Trim();
            switch (line[..eq])
            {
                case "pid": _ = int.TryParse(value, out var pid); state.Pid = pid; break;
                case "cfpid": _ = int.TryParse(value, out var cfpid); state.CloudflaredPid = cfpid; break;
                case "label": state.Label = value; break;
                case "token": state.Token = value; break;
                case "ready": state.Ready = value == "1"; break;
                case "error": state.Error = value; break;
                case "proto": state.Protocol = value; break;
                case "started": _ = long.TryParse(value, out var started); state.StartedTicks = started; break;
            }
        }
        return state;
    }

    /// <summary>
    /// Updates label, ready and error from one cloudflared output line; true when something changed. A registered connection clears the error;
    /// an error line before that becomes the reason shown when the tunnel does not open.
    /// </summary>
    public bool Apply(string line)
    {
        if (CloudflaredOutput.TryGetLabel(line) is { } label && label != Label)
        {
            Label = label;
            Ready = false;
            return true;
        }
        if (CloudflaredOutput.IsRegistered(line) && Label.Length > 0 && !Ready)
        {
            Ready = true;
            Error = "";
            return true;
        }
        if (!Ready && CloudflaredOutput.TryGetError(line) is { } reason)
        {
            Error = reason;
            return true;
        }
        return false;
    }

    /// <summary>
    /// True when cloudflared should start again over HTTP/2: it runs on the default protocol, no connection is registered and
    /// <paramref name="sinceStart"/> has passed <paramref name="limit"/> (QUIC over UDP 7844 is blocked on many networks, and cloudflared then keeps trying it for minutes).
    /// </summary>
    public static bool ShouldFallBackToHttp2(bool cloudflaredRunning, string protocol, bool ready, TimeSpan sinceStart, TimeSpan limit) =>
        cloudflaredRunning && protocol == DefaultProtocol && !ready && sinceStart > limit;

    /// <summary>True when <paramref name="pid"/> is a live process of this same program (the launcher re-runs itself as the host).</summary>
    public static bool IsHostAlive(int pid) => IsAlive(pid, Process.GetCurrentProcess().ProcessName);

    public static bool IsAlive(int pid, string processName)
    {
        if (pid <= 0)
            return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited && string.Equals(process.ProcessName, processName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
