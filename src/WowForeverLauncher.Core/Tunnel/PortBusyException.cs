using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// A local game port the tunnel must listen on is taken (or not allowed). <see cref="Denied"/> means the OS keeps the port for itself (on Windows
/// Hyper-V, WSL and Docker reserve port ranges, and the ranges can change after a restart or an update): closing programs does not help.
/// Otherwise a program listens on it: its name is in the message when it can be told.
/// </summary>
public sealed class PortBusyException(int port, bool denied, string? ownerName = null) : Exception(Describe(port, denied, ownerName))
{
    public int Port { get; } = port;
    /// <summary>The OS refused the bind outright (permission or reserved range) rather than another program holding it.</summary>
    public bool Denied { get; } = denied;
    /// <summary>The program that listens on the port, when it could be told.</summary>
    public string? OwnerName { get; } = ownerName;

    private static string Describe(int port, bool denied, string? ownerName)
    {
        var loc = Localizer.Current;
        if (denied)
            return loc.T("tunnel.err.portreserved", port);
        return ownerName != null ? loc.T("tunnel.err.portby", port, ownerName) : loc.T("tunnel.err.port", port);
    }
}
