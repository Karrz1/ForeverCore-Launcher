namespace WowForeverLauncher.Core.Game;

/// <summary>Walks /proc to find the Wine process of the game among the descendants of the process the launcher started.</summary>
public static class LinuxProcessTree
{
    public static int? ParentOf(int pid)
    {
        var stat = ReadStat(pid);
        return stat?.Ppid;
    }

    public static bool IsZombie(int pid) => ReadStat(pid) is { State: 'Z' or 'X' };

    private readonly record struct Stat(char State, int Ppid);

    private static Stat? ReadStat(int pid)
    {
        try
        {
            // "pid (comm) S ppid ..." where comm may contain spaces and parentheses: split after the last ')'.
            var text = File.ReadAllText($"/proc/{pid}/stat");
            var rest = text[(text.LastIndexOf(')') + 2)..].Split(' ');
            return new Stat(rest[0][0], int.Parse(rest[1]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public static string CommandLine(int pid)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/cmdline").Replace('\0', ' ').Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>The file behind /proc/&lt;pid&gt;/exe; null when it cannot be read.</summary>
    public static string? ExePath(int pid)
    {
        try
        {
            var link = new FileInfo($"/proc/{pid}/exe").LinkTarget;
            // A binary replaced by an update shows as "/path (deleted)" until the process restarts.
            return link?.EndsWith(" (deleted)", StringComparison.Ordinal) == true ? link[..^10] : link;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The arguments of the process (argv); empty when they cannot be read.</summary>
    public static string[] Arguments(int pid)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/cmdline").Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static string? WorkingDirectory(int pid)
    {
        try
        {
            return new FileInfo($"/proc/{pid}/cwd").LinkTarget;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static IEnumerable<int> AllPids()
    {
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
            if (int.TryParse(Path.GetFileName(dir), out var pid))
                yield return pid;
    }

    /// <summary>pid and every process below it.</summary>
    public static HashSet<int> Descendants(int root)
    {
        var parents = new Dictionary<int, int>();
        foreach (var pid in AllPids())
            if (ParentOf(pid) is { } ppid)
                parents[pid] = ppid;
        var result = new HashSet<int> { root };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var (pid, ppid) in parents)
                if (result.Contains(ppid) && result.Add(pid))
                    grew = true;
        }
        return result;
    }

    /// <summary>First descendant of <paramref name="root"/> whose command line contains <paramref name="needle"/> (case-insensitive).</summary>
    public static int? FindDescendant(int root, string needle)
    {
        foreach (var pid in Descendants(root))
            if (pid != root && CommandLine(pid).Contains(needle, StringComparison.OrdinalIgnoreCase))
                return pid;
        return null;
    }
}
