namespace WowForeverLauncher.Core.Server;

/// <summary>
/// The package's own auto-restart (repack/AutoRestart-WoWForever.ps1, started from the package menu or by its Start script) starts the
/// worldserver again when it goes away, so a Stop from the launcher alone was undone a few seconds later. It ends when
/// repack/stop.flag exists, the same signal the package's Stop-WoWForever.ps1 and update.ps1 give.
/// </summary>
public static class PackageAutoRestart
{
    public const string FlagName = "stop.flag", ScriptName = "AutoRestart-WoWForever.ps1";

    /// <summary>The package's repack folder for <paramref name="serverDir"/> (the <c>server</c> folder beside <c>repack</c>), or null.</summary>
    public static string? RepackDir(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir))
            return null;
        try
        {
            var root = Path.GetDirectoryName(Path.GetFullPath(serverDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var repack = root is { Length: > 0 } ? Path.Combine(root, "repack") : null;
            return repack is not null && File.Exists(Path.Combine(repack, ScriptName)) ? repack : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Writes repack/stop.flag so a running package auto-restart ends instead of starting the server again; true when written.</summary>
    public static bool RequestStop(string? serverDir)
    {
        if (RepackDir(serverDir) is not { } repack)
            return false;
        try
        {
            File.WriteAllText(Path.Combine(repack, FlagName), "");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
