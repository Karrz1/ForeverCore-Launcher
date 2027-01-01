namespace WowForeverLauncher.Core.Game;

/// <summary>
/// Looks at other processes on the Unix systems the server controllers run on: /proc on Linux, libproc and sysctl on macOS
/// (<see cref="LinuxProcessTree"/>, <see cref="MacProcessTree"/>). Every call answers "unknown" (null, empty) for a process that
/// cannot be inspected.
/// </summary>
internal static class UnixProcesses
{
    public static IEnumerable<int> AllPids() => OperatingSystem.IsMacOS() ? MacProcessTree.AllPids() : LinuxProcessTree.AllPids();

    public static bool IsZombie(int pid) => OperatingSystem.IsMacOS() ? MacProcessTree.IsZombie(pid) : LinuxProcessTree.IsZombie(pid);

    /// <summary>The process exists and has not exited.</summary>
    public static bool IsAlive(int pid) =>
        OperatingSystem.IsMacOS() ? MacProcessTree.IsAlive(pid) : Directory.Exists($"/proc/{pid}") && !LinuxProcessTree.IsZombie(pid);

    public static string? ExePath(int pid) => OperatingSystem.IsMacOS() ? MacProcessTree.ExePath(pid) : LinuxProcessTree.ExePath(pid);

    public static string[] Arguments(int pid) => OperatingSystem.IsMacOS() ? MacProcessTree.Arguments(pid) : LinuxProcessTree.Arguments(pid);

    public static string? WorkingDirectory(int pid) =>
        OperatingSystem.IsMacOS() ? MacProcessTree.WorkingDirectory(pid) : LinuxProcessTree.WorkingDirectory(pid);

    public static string CommandLine(int pid) => OperatingSystem.IsMacOS() ? string.Join(' ', MacProcessTree.Arguments(pid)) : LinuxProcessTree.CommandLine(pid);
}
