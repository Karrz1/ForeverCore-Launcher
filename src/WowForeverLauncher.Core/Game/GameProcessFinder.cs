using System.Diagnostics;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Game;

/// <summary>Finds a running game by its executable name and wraps it as an <see cref="IGameProcess"/>.</summary>
public abstract class GameProcessFinder
{
    public static GameProcessFinder Create()
    {
        if (OperatingSystem.IsLinux())
            return new LinuxGameProcessFinder();
        if (OperatingSystem.IsMacOS())
            return new MacGameProcessFinder();
        return new WindowsGameProcessFinder();
    }

    public abstract IEnumerable<int> Find(string exeName);
    public abstract IGameProcess Open(int pid);
}

/// <summary>
/// A process is the game when its own program is the game executable: /proc/&lt;pid&gt;/comm (kernel-cut to 15 characters, and set by
/// compatibility layers to the Windows executable's name) or the file name behind /proc/&lt;pid&gt;/exe. A wrapper that merely carries the
/// game's path in its arguments is not the game. Only descendants of the launcher are considered, which includes processes adopted
/// through <see cref="ChildSubreaper"/>.
/// </summary>
internal sealed class LinuxGameProcessFinder : GameProcessFinder
{
    public override IEnumerable<int> Find(string exeName)
    {
        var comm = exeName.Length > 15 ? exeName[..15] : exeName;
        foreach (var pid in LinuxProcessTree.Descendants(Environment.ProcessId))
        {
            if (pid == Environment.ProcessId)
                continue;
            if (string.Equals(ReadComm(pid), comm, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExeName(pid), exeName, StringComparison.OrdinalIgnoreCase))
                yield return pid;
        }
    }

    private static string? ReadComm(int pid)
    {
        try { return File.ReadAllText($"/proc/{pid}/comm").Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? ExeName(int pid)
    {
        try { return Path.GetFileName(new FileInfo($"/proc/{pid}/exe").LinkTarget); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public override IGameProcess Open(int pid) => new LinuxGameProcess(pid);
}

internal sealed class WindowsGameProcessFinder : GameProcessFinder
{
    public override IEnumerable<int> Find(string exeName)
        => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName)).Select(p => p.Id);

    public override IGameProcess Open(int pid)
    {
        var process = Process.GetProcessById(pid);
        return new OsGameProcess(process, () => new WindowsProcessMemory(pid));
    }
}
