using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Server;

/// <summary>A port a server needs is held by something else.</summary>
public sealed class PortBusyException(int port, string? ownerName, int? ownerPid, bool reserved, PortForwardingRule? rule = null)
    : Exception(Describe(port, ownerName, ownerPid, reserved, rule))
{
    public int Port { get; } = port;
    public string? OwnerName { get; } = ownerName;
    public int? OwnerPid { get; } = ownerPid;
    /// <summary>Windows keeps the port back (Hyper-V/WSL exclusion range) although no program listens on it.</summary>
    public bool Reserved { get; } = reserved;
    /// <summary>The Windows port forwarding rule that holds the port; no program does.</summary>
    public PortForwardingRule? Rule { get; } = rule;

    private static string Describe(int port, string? ownerName, int? ownerPid, bool reserved, PortForwardingRule? rule)
    {
        var loc = Localizer.Current;
        if (reserved)
            return loc.T("port.reserved", port);
        if (rule is not null)
            return loc.T("port.forwarded", port, rule.Text, rule.RemoveCommand);
        return ownerName is null ? loc.T("port.busy", port) : loc.T("port.busy.by", port, ownerName + (ownerPid is { } pid ? $" (pid {pid})" : ""));
    }
}
