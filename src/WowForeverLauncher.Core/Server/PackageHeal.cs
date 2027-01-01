using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Server;

/// <summary>
/// Puts right, when the launcher opens, what an update by an older launcher could leave behind, so one press of Update is all a player does.
/// The 0.1.37.5 and 0.1.37.6 updaters took a folder without secrets\first-login.txt for a launcher that only joins friends: they updated the
/// files but did not start the server again (and the next update would do the same). A server left running while its program was swapped
/// keeps the old program and the old list of game builds until it starts again.
/// </summary>
public static class PackageHeal
{
    public const string FirstLoginFile = "first-login.txt";

    /// <summary>
    /// Writes secrets\first-login.txt for a folder that has its own server (<see cref="PackageCheck.HasOwnServer"/>) but not the file, so the
    /// updater treats it as the server it is. True when written. The install writes a help text there; this one says where it came from.
    /// </summary>
    public static bool WriteMissingFirstLogin(string root)
    {
        var file = Path.Combine(root, "secrets", FirstLoginFile);
        if (File.Exists(file) || !PackageCheck.HasOwnServer(root))
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file,
            "WoW Forever Bots: the server in this folder is set up.\r\n"
            + "(Written by the launcher: the install had stopped before it wrote this file. Your accounts are in the game database.)\r\n"
            + "Help and news: https://discord.gg/7kJH4YyvZf\r\n");
        return true;
    }

    /// <summary>
    /// A server process that runs the old program: the updater moved a running program aside (worldserver.exe.old) and put the new one in
    /// its place, so the process path says it. <paramref name="processPath"/> is null when Windows does not tell it (another user's or an
    /// elevated process); then a program file written after the process started is the sign.
    /// </summary>
    public static bool RunsOldProgram(string? processPath, string binaryPath, DateTime processStartUtc)
    {
        if (processPath is not null)
            return !string.Equals(Path.GetFullPath(processPath), Path.GetFullPath(binaryPath), StringComparison.OrdinalIgnoreCase);
        try
        {
            return File.Exists(binaryPath) && File.GetLastWriteTimeUtc(binaryPath) > processStartUtc.AddSeconds(5);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The updater's copy of a program it moved aside while it ran (worldserver.exe.old, worldserver.exe.old-2026...) is still in use: the
    /// server runs the old program. Copies no longer in use are removed (the updater removes them too). Does not depend on what Windows
    /// reports as the path of a renamed running program.
    /// </summary>
    public static bool OldProgramInUse(string binaryPath)
    {
        var inUse = false;
        try
        {
            var dir = Path.GetDirectoryName(binaryPath);
            if (dir is null || !Directory.Exists(dir))
                return false;
            foreach (var aside in Directory.GetFiles(dir, Path.GetFileName(binaryPath) + ".old*"))
            {
                try
                {
                    File.Delete(aside);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    inUse = true;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return inUse;
    }

    /// <summary>
    /// The program itself, or the same program an update moved aside while it ran (worldserver.exe.old, worldserver.exe.old-20261119...):
    /// that server still holds the ports and is stopped cleanly like any other, not taken for a stranger.
    /// </summary>
    public static bool SameProgram(string path, string target) =>
        string.Equals(path, target, StringComparison.OrdinalIgnoreCase)
        || (string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(target), StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(path).StartsWith(Path.GetFileName(target) + ".old", StringComparison.OrdinalIgnoreCase));
}
