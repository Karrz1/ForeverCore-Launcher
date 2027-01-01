using System.Diagnostics;

namespace WowForeverLauncher.Core.Net;

/// <summary>
/// Finds tools that get around blocked sites by cutting up or faking the first message of a secure connection on the network card
/// (zapret's winws / nfqws, GoodbyeDPI, ByeDPI, SpoofDPI). The loopback is not touched, so the game works on the PC that runs the server, but from a second PC
/// (or a friend) the server logs "SSL Handshake failed" and the game says BLZ51901016. The launcher names the tool before PLAY to another PC's server and when
/// hosting is turned on.
/// </summary>
public static class DpiBypass
{
    // process name (lower case, without .exe) -> the tool's name shown to the player
    private static readonly (string Process, string Tool)[] Tools =
    [
        ("winws", "zapret"),
        ("nfqws", "zapret"),
        ("zapret", "zapret"),
        ("goodbyedpi", "GoodbyeDPI"),
        ("ciadpi", "ByeDPI"),
        ("byedpi", "ByeDPI"),
        ("byedpiandroid", "ByeDPI"),
        ("spoofdpi", "SpoofDPI"),
        ("dpi-tunnel", "DPI Tunnel"),
    ];

    /// <summary>The process names looked for (lower case, without .exe).</summary>
    public static readonly IReadOnlyList<string> ProcessNames = [.. Tools.Select(t => t.Process)];

    /// <summary>
    /// The display names of the tools running now, each once, in the order of <see cref="ProcessNames"/>; empty when none. <paramref name="runningProcessNames"/>
    /// null scans this PC's processes. Case does not matter; a trailing ".exe" is ignored.
    /// </summary>
    public static IReadOnlyList<string> Detect(IEnumerable<string>? runningProcessNames = null)
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in runningProcessNames ?? ScanProcessNames())
            running.Add(Normalize(name));

        var found = new List<string>();
        foreach (var (process, tool) in Tools)
            if (running.Contains(process) && !found.Contains(tool))
                found.Add(tool);
        return found;
    }

    private static string Normalize(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
    }

    private static List<string> ScanProcessNames()
    {
        var names = new List<string>();
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            return names;
        }
        foreach (var process in processes)
        {
            try
            {
                names.Add(process.ProcessName);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // the process ended while it was read
            }
            finally
            {
                process.Dispose();
            }
        }
        return names;
    }
}
