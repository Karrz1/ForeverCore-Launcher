using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.App.Play;

/// <summary>What the play button and the server tab share for the whole launcher session.</summary>
internal static class PlaySession
{
    /// <summary>The friend's side of a tunnel: while a tunnelled server is played, the game ports on 127.0.0.1 lead to its host. This PC's own server uses the same ports, so it stops first.</summary>
    public static TunnelJoin Tunnel { get; } = new();

    /// <summary>A friend's server on another PC reached directly: the game ports on 127.0.0.1 lead to it (assistof, GitHub #11).</summary>
    public static DirectRelay Relay { get; } = new();
}
