namespace WowForeverLauncher.Core.Bots;

/// <summary>What the AI bots code needs to know about the game server; implemented by whoever runs the server (another part of the launcher).</summary>
public interface IBotServerState
{
    /// <summary>The worldserver is running.</summary>
    Task<bool> IsWorldRunningAsync(CancellationToken cancel);

    /// <summary>A server start, stop or other long server task is in progress; AI bots changes wait until it ends.</summary>
    bool IsBusy { get; }
}

/// <summary>The server is considered running when its world port accepts connections on this PC.</summary>
public sealed class PortBotServerState(string host, int port, Func<bool>? isBusy = null) : IBotServerState
{
    public bool IsBusy => isBusy?.Invoke() ?? false;

    public Task<bool> IsWorldRunningAsync(CancellationToken cancel)
        => Net.PortProbe.IsOpenAsync(host, port, TimeSpan.FromMilliseconds(500), cancel);
}
