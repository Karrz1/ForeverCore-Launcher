using System.Runtime.InteropServices;

namespace WowForeverLauncher.Core.Game;

/// <summary>
/// Wrapper tools (compatibility layers, containers, launch scripts) often start the game through a daemon or a short-lived parent, which
/// leaves the game orphaned: init adopts it and it leaves the launcher's process tree. Under kernel.yama.ptrace_scope = 1 the launcher may
/// only write to /proc/&lt;pid&gt;/mem of its own descendants. Making the launcher a "child subreaper" has orphans adopted by the launcher
/// instead, so the game stays a descendant whatever started it.
/// </summary>
public static partial class ChildSubreaper
{
    private const int PrSetChildSubreaper = 36;

    [LibraryImport("libc", EntryPoint = "prctl", SetLastError = true)]
    private static partial int Prctl(int option, nuint arg2, nuint arg3, nuint arg4, nuint arg5);

    private static bool _enabled;

    /// <summary>Children that .NET itself started and waits for (their exit status must not be stolen).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> Keep = new();

    public static bool Enable()
    {
        if (!OperatingSystem.IsLinux())
            return false;
        if (!_enabled)
            _enabled = Prctl(PrSetChildSubreaper, 1, 0, 0, 0) == 0;
        return _enabled;
    }

    [LibraryImport("libc", EntryPoint = "waitpid", SetLastError = true)]
    private static partial int WaitPid(int pid, out int status, int options);

    private const int WNoHang = 1;

    /// <summary>
    /// Reaps adopted zombies (exited processes the launch command left behind) so they do not pile up. Only pids that are zombies and children of this process are
    /// waited on, so .NET's own <see cref="System.Diagnostics.Process"/> exit handling is not disturbed.
    /// </summary>
    public static void ReapAdoptedZombies()
    {
        if (!_enabled)
            return;
        int self = Environment.ProcessId;
        foreach (var pid in LinuxProcessTree.AllPids())
            if (!Keep.ContainsKey(pid) && LinuxProcessTree.ParentOf(pid) == self && LinuxProcessTree.IsZombie(pid))
                _ = WaitPid(pid, out _, WNoHang);
    }
}
