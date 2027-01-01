using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;

namespace WowForeverLauncher.App.Tests;

/// <summary>A root store that only remembers: the real one would change this PC's trusted CAs.</summary>
internal sealed class FakeTrust : ICertificateTrust
{
    private readonly HashSet<string> _trusted = [];
    public List<string> Calls { get; } = [];
    public string Description => "test store";
    public bool IsTrusted(string caPem) => _trusted.Contains(caPem);

    public Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default)
    {
        Calls.Add("trust");
        _trusted.Add(caPem);
        return Task.FromResult(TrustResult.Ok("trusted (test)"));
    }

    /// <summary>Set: the take-back is refused with this answer (the password prompt closed) and the CA stays trusted.</summary>
    public TrustResult? RefuseUntrust { get; set; }

    public Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default)
    {
        Calls.Add("untrust");
        if (RefuseUntrust is { } refused)
            return Task.FromResult(refused);
        _trusted.Remove(caPem);
        return Task.FromResult(TrustResult.Ok("removed (test)"));
    }
}

/// <summary>A hosts file in memory: the real one needs administrator rights and changes this PC.</summary>
internal sealed class FakeHosts : IHostsFile
{
    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);
    public string Path => "test-hosts";
    public string? GetAddress(string portal) => _entries.GetValueOrDefault(portal);
    public bool HasEntry(string portal, string? address = null) => _entries.TryGetValue(portal, out var a) && (address is null || a == address);

    public Task<HostsResult> EnsureEntryAsync(string portal, string address, CancellationToken cancel = default)
    {
        _entries[portal] = address;
        return Task.FromResult(new HostsResult(HostsOutcome.Ok, $"{address} {portal}"));
    }

    public Task<HostsResult> RemoveEntryAsync(string portal, CancellationToken cancel = default)
    {
        _entries.Remove(portal);
        return Task.FromResult(new HostsResult(HostsOutcome.Ok, ""));
    }
}

/// <summary>The UAC prompt (firewall rule): answered OK without running anything.</summary>
internal sealed class FakeElevated : IElevatedRunner
{
    public List<string> Calls { get; } = [];

    public Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancel = default)
    {
        Calls.Add(string.Join(' ', arguments));
        return Task.FromResult(ElevatedCommands.ExitOk);
    }
}
