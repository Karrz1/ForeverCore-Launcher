using System.Diagnostics;

namespace WowForeverLauncher.Core.Game;

/// <summary>Tells whether a game of the player's is already running anywhere on this machine (the original refuses to start a second one).</summary>
public static class RunningGame
{
    /// <summary>The Windows programs, and on macOS also the native client's program (Wine runs the former there).</summary>
    public static readonly IReadOnlyList<string> ProgramNames = OperatingSystem.IsMacOS() ? ["Wow.exe", "WowB.exe", "World of Warcraft"] : ["Wow.exe", "WowB.exe"];

    /// <summary>
    /// True when a process named like one of <paramref name="programs"/> (default: <see cref="ProgramNames"/>) exists. On Windows by process name;
    /// on Linux every process counts, not just the launcher's own children: a game left over from an earlier launcher run is still running
    /// (the name is the kernel's 15-character <c>comm</c>, which Wine sets to the Windows program's name, or the file behind <c>exe</c>);
    /// on macOS every process counts too, and a Wine loader that carries the program in its arguments is the game (see <see cref="MacGameProcessFinder.Matches"/>).
    /// </summary>
    public static bool IsRunning(IEnumerable<string>? programs = null)
    {
        var names = (programs ?? ProgramNames).ToList();
        if (OperatingSystem.IsWindows())
        {
            foreach (var name in names)
            {
                var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name));
                foreach (var p in processes)
                    p.Dispose();
                if (processes.Length > 0)
                    return true;
            }
            return false;
        }
        if (OperatingSystem.IsMacOS())
            return MacGameProcessFinder.FindAny(names).Any();
        return IsRunningInProc(names, "/proc");
    }

    /// <summary>The Linux scan of <paramref name="procRoot"/> (/proc; tests give a folder laid out like it).</summary>
    internal static bool IsRunningInProc(IEnumerable<string>? programs, string procRoot)
    {
        var names = (programs ?? ProgramNames).ToList();
        var comms = names.Select(n => n.Length > 15 ? n[..15] : n).ToList();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(procRoot))
            {
                if (!int.TryParse(Path.GetFileName(dir), out _))
                    continue;
                if (Matches(dir, comms, names))
                    return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return false;
    }

    private static bool Matches(string procDir, List<string> comms, List<string> names)
    {
        try
        {
            var comm = File.ReadAllText(Path.Combine(procDir, "comm")).Trim();
            if (comms.Any(c => string.Equals(c, comm, StringComparison.OrdinalIgnoreCase)))
                return !IsGone(procDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        try
        {
            var target = Path.GetFileName(new FileInfo(Path.Combine(procDir, "exe")).LinkTarget);
            if (target is not null && names.Any(n => string.Equals(n, target, StringComparison.OrdinalIgnoreCase)))
                return !IsGone(procDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return false;
    }

    /// <summary>A zombie (or dead) process is not a running game; its state letter follows the program name in <c>stat</c>.</summary>
    private static bool IsGone(string procDir)
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(procDir, "stat"));
            var rest = text[(text.LastIndexOf(')') + 2)..];
            return rest.Length > 0 && rest[0] is 'Z' or 'X';
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
