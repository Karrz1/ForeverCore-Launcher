using WowForeverLauncher.Core.Hosting;

namespace WowForeverLauncher.Core.Setup;

public sealed partial class SetupEngine
{
    /// <summary>
    /// Makes the portal name of the server resolve to <see cref="SetupState.Address"/> in the hosts file (the game and the login server
    /// look it up there). Asks the system for the rights it needs; when that is refused, the advice says how to add the line by hand.
    /// The value is the hosts result, whose <see cref="HostsResult.Line"/> is the line to add.
    /// </summary>
    public async Task<SetupResult<HostsResult>> EnsureHostsAsync(SetupState state, CancellationToken cancel = default)
    {
        if (!state.ServerWanted)
        {
            return Result<HostsResult>(SetupStatus.Skipped, "No server on this PC, so the hosts file stays as it is.", null,
                "When you join a friend's server, its friend kit adds the line it needs.");
        }
        var portal = state.Portal.Trim().ToLowerInvariant();
        var address = HostsText.NormalizeAddress(state.Address);
        if (address is null)
        {
            return Result<HostsResult>(SetupStatus.Failed, $"\"{state.Address}\" is not an IP address.", null,
                "Use this PC's own address, 127.0.0.1, for a server on this PC.");
        }

        var line = HostsText.Line(portal, address);
        if (services.Hosts.HasEntry(portal, address))
            return Result(SetupStatus.Ok, $"{portal} already points to {address} in {services.Hosts.Path}.", new HostsResult(HostsOutcome.Ok, line));

        var result = await services.Hosts.EnsureEntryAsync(portal, address, cancel);
        return result.IsOk
            ? Result(SetupStatus.Ok, $"Added \"{result.Line}\" to {services.Hosts.Path}.", result)
            : Result(SetupStatus.Failed, $"The hosts file ({services.Hosts.Path}) was not changed.", result, HostsAdvice.Explain(result, OperatingSystem.IsWindows()));
    }
}
