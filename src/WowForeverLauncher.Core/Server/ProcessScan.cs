using System.Runtime.InteropServices;
using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Server;

/// <summary>Decides, from what the system tells about processes (see <see cref="UnixProcesses"/>), whether a process is running a given server binary.</summary>
internal static partial class ProcessScan
{
    [LibraryImport("libc", EntryPoint = "realpath", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr RealPath(string path, IntPtr resolved);

    [LibraryImport("libc", EntryPoint = "free")]
    private static partial void Free(IntPtr ptr);

    /// <summary>The path with every symlink resolved, which is what the system shows as the program file of a process.</summary>
    public static string Canonical(string path)
    {
        var full = Path.GetFullPath(path);
        var resolved = RealPath(full, IntPtr.Zero);
        if (resolved == IntPtr.Zero)
            return full;
        try
        {
            return Marshal.PtrToStringUTF8(resolved) ?? full;
        }
        finally
        {
            Free(resolved);
        }
    }

    /// <summary>Shell scripts run as "interpreter script args"; a real server is a native executable that is its own program file.</summary>
    public static bool IsScript(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            return f.ReadByte() == '#' && f.ReadByte() == '!';
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Pids of the live processes that run exactly <paramref name="binaryPath"/>.</summary>
    public static List<int> FindPids(string binaryPath)
    {
        var target = Canonical(binaryPath);
        var script = IsScript(binaryPath);
        var found = new List<int>();
        foreach (var pid in UnixProcesses.AllPids())
            if (RunsBinary(pid, target, script))
                found.Add(pid);
        return found;
    }

    public static bool RunsBinary(int pid, string canonicalTarget, bool targetIsScript)
    {
        if (UnixProcesses.IsZombie(pid))
            return false;
        if (UnixProcesses.ExePath(pid) is { } exe && exe == canonicalTarget)
            return true;
        if (!targetIsScript)
            return false;
        var argv = UnixProcesses.Arguments(pid);
        return argv.Length > 1 && Canonical(Resolve(pid, argv[1])) == canonicalTarget;
    }

    private static string Resolve(int pid, string arg)
    {
        if (Path.IsPathRooted(arg))
            return arg;
        var cwd = UnixProcesses.WorkingDirectory(pid);
        return cwd is null ? arg : Path.Combine(cwd, arg);
    }
}
