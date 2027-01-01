using System.Diagnostics;
using WowForeverLauncher.Core.News;

namespace WowForeverLauncher.Core.Update;

/// <summary>
/// The update of a whole server package (the original launcher's DoUpdate): the package's own updater (repack\Update-Window.ps1, which runs
/// update.ps1) downloads the release's update zip, checks it, backs up and swaps the files, and puts the new launcher in place
/// (repack\WoWForeverLauncher.exe.new, moved in by update-launcher.ps1). The launcher only starts it and waits.
/// Windows only for now: the package scripts need Windows PowerShell 5.1 there; elsewhere null, and the release page opens as before.
/// </summary>
public static class PackageUpdate
{
    public const string RepackDir = "repack", WindowScript = "Update-Window.ps1";

    /// <summary>
    /// The package root (the folder with version.json and repack\Update-Window.ps1) for each folder given, looked up the way
    /// <see cref="PackageVersion.Read"/> looks: the folder's parent first, then the folder itself. Null when none is a package.
    /// </summary>
    public static string? FindRoot(params string?[] dirs)
    {
        if (dirs is null)
            return null;
        foreach (var dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir))
                continue;
            var trimmed = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var candidates = new List<string>();
            if (Path.GetDirectoryName(trimmed) is { Length: > 0 } parent)
                candidates.Add(parent);
            candidates.Add(trimmed);
            foreach (var root in candidates)
            {
                if (File.Exists(Path.Combine(root, PackageVersion.FileName)) && File.Exists(Path.Combine(root, RepackDir, WindowScript)))
                    return root;
            }
        }
        return null;
    }

    /// <summary>
    /// Windows PowerShell by its full path when it is where Windows keeps it, else by name. By name alone it is looked up in PATH, and a PC
    /// whose PATH lacks that folder could not start the updater, so the launcher opened the release page instead (a player, Windows 10 IoT).
    /// </summary>
    public static string WindowsPowerShell()
    {
        try
        {
            var full = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(full))
                return full;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return "powershell.exe";
    }

    /// <summary>How to start the package's update window for <paramref name="root"/>; null when this system cannot run it.</summary>
    public static ProcessStartInfo? WindowStart(string root, bool windows)
    {
        if (!windows)
            return null;
        var start = new ProcessStartInfo(WindowsPowerShell())
        {
            UseShellExecute = false,
            CreateNoWindow = true,   // only the update window shows, not a console behind it
            WorkingDirectory = root,
        };
        // -Auto: the launcher already asked, so the window updates at once (no second Update button) and closes itself when it finished.
        // An older window script has no such switch and leaves it unused.
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(root, RepackDir, WindowScript), "-Auto" })
            start.ArgumentList.Add(arg);
        return start;
    }

    /// <summary>
    /// True when the package update replaced the running launcher program <paramref name="program"/>: it is not the file it was
    /// (<paramref name="before"/>) and, on Windows, the old one was moved aside to <c>.old</c> (update-launcher.ps1). On macOS the
    /// update copies the new program over the old one (and signs it again) without an <c>.old</c> file, so a changed file is enough.
    /// On Linux update.ps1 unpacks the new program with tar, which also leaves no <c>.old</c> file: there the running program's own
    /// file being gone (<see cref="RunningProgramReplaced"/>) counts too. Before 0.1.45 a Linux launcher stayed open after its own
    /// update and failed at the next Start with "Could not load file or assembly 'System.Net.NetworkInformation'" (a player, 0.1.44).
    /// <paramref name="runningReplaced"/>: for tests, instead of reading /proc/self/exe.
    /// </summary>
    public static bool LauncherReplaced(string program, (long Length, DateTime Written)? before, bool? macOS = null, bool? runningReplaced = null)
    {
        try
        {
            if (before is null || !File.Exists(program))
                return false;
            var mac = macOS ?? OperatingSystem.IsMacOS();
            if (!mac && (runningReplaced ?? RunningProgramReplaced()))
                return true;
            var now = new FileInfo(program);
            var changed = now.Length != before.Value.Length || now.LastWriteTimeUtc != before.Value.Written;
            var dir = Path.GetDirectoryName(program) ?? ".";
            return changed && (mac || Directory.EnumerateFiles(dir, Path.GetFileName(program) + ".old*").Any());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Linux: true when the file this launcher runs from was replaced or deleted since it started. The kernel then shows the running
    /// program (/proc/self/exe) as "&lt;path&gt; (deleted)". A single-file .NET program reads each part of itself from that path the first
    /// time it needs it, so a launcher left running over an update reads the new file at the old places and fails with "Could not load
    /// file or assembly ...". Such a launcher must open the new one and close. Always false on Windows and macOS.
    /// <paramref name="selfExeTarget"/>: for tests, the text /proc/self/exe points at.
    /// </summary>
    public static bool RunningProgramReplaced(string? selfExeTarget = null)
    {
        if (selfExeTarget is null)
        {
            if (!OperatingSystem.IsLinux())
                return false;
            try
            {
                selfExeTarget = new FileInfo("/proc/self/exe").LinkTarget;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        return selfExeTarget is not null && selfExeTarget.EndsWith(DeletedSuffix, StringComparison.Ordinal);
    }

    public const string UpdateLockName = "update.lock";

    /// <summary>
    /// True while update.ps1 is updating the package in <paramref name="root"/>: its update.lock is there, younger than 6 hours (the age
    /// after which update.ps1 itself takes a lock as left over), and an update process is still alive. A lock left by an update that
    /// crashed or was killed therefore never counts once no update process runs. <paramref name="updateProcessAlive"/> and
    /// <paramref name="nowUtc"/> are for tests.
    /// </summary>
    public static bool UpdateRunning(string? root, Func<bool>? updateProcessAlive = null, DateTime? nowUtc = null)
    {
        if (string.IsNullOrEmpty(root))
            return false;
        try
        {
            var lockFile = Path.Combine(root, UpdateLockName);
            if (!File.Exists(lockFile))
                return false;
            if ((nowUtc ?? DateTime.UtcNow) - File.GetLastWriteTimeUtc(lockFile) > TimeSpan.FromHours(6))
                return false;
            return (updateProcessAlive ?? UpdateProcessAlive)();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Linux: a process runs the package's update.ps1 or Update-Window.ps1 (its command line names one; run-ps.sh starts them as
    /// <c>pwsh -File .../repack/update.ps1</c>). Elsewhere true, so there the lock's age alone decides.
    /// </summary>
    public static bool UpdateProcessAlive()
    {
        if (!OperatingSystem.IsLinux())
            return true;
        try
        {
            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(dir), out _))
                    continue;
                string cmdline;
                try
                {
                    cmdline = File.ReadAllText(Path.Combine(dir, "cmdline"));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                foreach (var arg in cmdline.Split('\0'))
                    if (arg.EndsWith("/repack/update.ps1", StringComparison.Ordinal) || arg.EndsWith("/repack/Update-Window.ps1", StringComparison.Ordinal)
                        || arg is "update.ps1" or "Update-Window.ps1")
                        return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;   // cannot look: trust the lock (it stops counting after 6 hours)
        }
        return false;
    }

    private const string DeletedSuffix = " (deleted)";

    /// <summary>The program path without the " (deleted)" mark Linux adds once the file was replaced; null stays null.</summary>
    public static string? WithoutDeletedMark(string? path) =>
        path is not null && path.EndsWith(DeletedSuffix, StringComparison.Ordinal) ? path[..^DeletedSuffix.Length] : path;

    /// <summary>The size and write time of <paramref name="program"/>, or null when it cannot be read.</summary>
    public static (long Length, DateTime Written)? Stamp(string? program)
    {
        try
        {
            if (program is null || !File.Exists(program))
                return null;
            var info = new FileInfo(program);
            return (info.Length, info.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
