namespace WowForeverLauncher.Core.Setup;

/// <summary>
/// macOS: a program opened from the Finder or the Dock gets only <c>/usr/bin:/bin:/usr/sbin:/sbin</c> as PATH, not what the shell profile adds,
/// so <c>wine</c> installed by Homebrew, the Wine cask, Game Porting Toolkit or CrossOver is not found by name. These are the folders those put
/// their command line tools in. Only a Wine launch command needs them: the native macOS client is a program that is started directly.
/// </summary>
public static class MacToolPath
{
    public static readonly IReadOnlyList<string> Folders =
    [
        "/opt/homebrew/bin",
        "/usr/local/bin",
        "/usr/local/opt/game-porting-toolkit/bin",
        "/Applications/Wine Stable.app/Contents/Resources/wine/bin",
        "/Applications/Wine Staging.app/Contents/Resources/wine/bin",
        "/Applications/Wine Devel.app/Contents/Resources/wine/bin",
        "/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin",
    ];

    /// <summary>The PATH with the missing <see cref="Folders"/> appended (the player's own folders keep their order and come first).</summary>
    public static string Extend(string path)
    {
        var present = path.Split(':', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(':', present.Concat(Folders.Where(f => !present.Contains(f, StringComparer.Ordinal))));
    }

    /// <summary>Makes this process, and so every program it starts by name, use <see cref="Extend"/> of its PATH.</summary>
    public static void ApplyToProcess() =>
        Environment.SetEnvironmentVariable("PATH", Extend(Environment.GetEnvironmentVariable("PATH") ?? ""));
}
