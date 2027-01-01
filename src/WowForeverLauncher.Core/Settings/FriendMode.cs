using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Settings;

/// <summary>
/// The friend download: the launcher alone (with the add-ons), for a player who only joins a friend's server with a join code. The
/// package build puts <see cref="MarkerName"/> beside the launcher in that zip; the launcher then leaves out what needs a server of its own
/// (start and stop, accounts, MySQL, Host for friends, the bots) and opens the first run on Join a friend. A server folder set up on this
/// PC turns it off again, so nothing is hidden from a player who has one. Asked for by a player on Discord, 2 Dec 2026.
/// </summary>
public static class FriendMode
{
    /// <summary>The file in the friend zip, next to the launcher program (macOS: next to the .app).</summary>
    public const string MarkerName = "friend-mode.txt";

    /// <summary>The marker lies in <paramref name="baseDir"/> (the launcher's own folder), or beside the macOS bundle that folder is inside.</summary>
    public static bool MarkerBeside(string baseDir)
    {
        if (string.IsNullOrEmpty(baseDir))
            return false;
        var dir = Path.TrimEndingDirectorySeparator(baseDir);
        if (File.Exists(Path.Combine(dir, MarkerName)))
            return true;
        // <folder>/WoW Forever Launcher.app/Contents/MacOS: the zip holds the marker in <folder>
        var macOs = new DirectoryInfo(dir);
        return macOs.Name == "MacOS" && macOs.Parent is { Name: "Contents" } contents && contents.Parent is { } app
            && app.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && app.Parent is { } folder
            && File.Exists(Path.Combine(folder.FullName, MarkerName));
    }

    /// <summary>On when the marker is there and this PC has no server folder of its own.</summary>
    public static bool IsOn(string baseDir, ServerSettings server) =>
        MarkerBeside(baseDir) && !(server.IsConfigured && Directory.Exists(server.ServerDir));
}
