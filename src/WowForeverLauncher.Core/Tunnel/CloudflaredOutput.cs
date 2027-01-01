using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>Reads what cloudflared prints about a quick tunnel.</summary>
public static partial class CloudflaredOutput
{
    private const int MaxReasonLength = 160;

    [GeneratedRegex(@"https://([a-z0-9-]+)\.trycloudflare\.com")]
    private static partial Regex TunnelUrl();

    [GeneratedRegex(@"Registered tunnel connection|Connection [0-9a-f-]+ registered")]
    private static partial Regex Registered();

    [GeneratedRegex(@"\b(ERR|error)\b")]
    private static partial Regex ErrorWord();

    [GeneratedRegex(@"^\S+\s+(ERR|INF|WRN)\s+")]
    private static partial Regex LinePrefix();

    /// <summary>The sub-domain label from the line that announces the tunnel URL, or null.</summary>
    public static string? TryGetLabel(string line)
    {
        var match = TunnelUrl().Match(line);
        if (!match.Success)
            return null;
        var label = match.Groups[1].Value;
        // cloudflared's own API host (api.trycloudflare.com) shows up in error lines; it is never a tunnel.
        return label != "api" && TunnelEndpoint.IsValidLabel(label) ? label : null;
    }

    /// <summary>True when cloudflared reports that a connection to Cloudflare's edge is up, i.e. the tunnel works.</summary>
    public static bool IsRegistered(string line) => Registered().IsMatch(line);

    /// <summary>
    /// The reason in an error line ("2026-11-14T08:15:26Z ERR Failed to ..." becomes "Failed to ..."), at most 160 characters, or null when the line is
    /// no error. It is what the window shows when the tunnel does not open.
    /// </summary>
    public static string? TryGetError(string line)
    {
        if (!ErrorWord().IsMatch(line))
            return null;
        var reason = LinePrefix().Replace(line, "").Trim();
        return reason.Length > MaxReasonLength ? reason[..MaxReasonLength] + "..." : reason;
    }
}
