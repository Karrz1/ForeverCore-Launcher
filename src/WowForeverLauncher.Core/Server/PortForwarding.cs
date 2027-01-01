using System.Globalization;
using Microsoft.Win32;

namespace WowForeverLauncher.Core.Server;

/// <summary>One Windows port forwarding rule ("netsh interface portproxy") on a port of this PC.</summary>
/// <param name="Kind">The rule's table: v4tov4, v4tov6, v6tov4 or v6tov6.</param>
public sealed record PortForwardingRule(string Kind, string ListenAddress, int ListenPort, string Target)
{
    public string Text => $"{ListenAddress}:{ListenPort} -> {Target}";

    /// <summary>What takes the rule away, in an administrator terminal.</summary>
    public string RemoveCommand => $"netsh interface portproxy delete {Kind} listenport={ListenPort} listenaddress={ListenAddress}";
}

/// <summary>
/// Windows' own IP Helper service (a svchost) listens on the port of such a rule, so "in use by svchost" sends the player looking for a program
/// that does not exist (a player, 0.1.43: the world port was forwarded by a rule left over from another server). The rules are only read here:
/// one can belong to something the player set up on purpose.
/// </summary>
public static class PortForwarding
{
    private const string Key = @"SYSTEM\CurrentControlSet\Services\PortProxy\";
    private static readonly string[] Kinds = ["v4tov4", "v4tov6", "v6tov4", "v6tov6"];

    /// <summary>The rule that holds <paramref name="port"/>, or null (none, not Windows, or not readable).</summary>
    public static PortForwardingRule? Find(int port)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            foreach (var kind in Kinds)
            {
                using var key = Registry.LocalMachine.OpenSubKey(Key + kind + @"\tcp");
                foreach (var name in key?.GetValueNames() ?? [])
                    if (Parse(kind, name, key!.GetValue(name) as string) is { } rule && rule.ListenPort == port)
                        return rule;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return null;
    }

    /// <summary>A value of the table: the name is "listen address/port", the data "target address/port".</summary>
    internal static PortForwardingRule? Parse(string kind, string name, string? data)
    {
        var slash = name.LastIndexOf('/');
        if (slash <= 0 || !int.TryParse(name[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port))
            return null;
        var target = data ?? "";
        var at = target.LastIndexOf('/');
        return new PortForwardingRule(kind, name[..slash], port, at < 0 ? target : target[..at] + ":" + target[(at + 1)..]);
    }
}
