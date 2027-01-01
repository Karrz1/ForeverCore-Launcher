using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace WowForeverLauncher.Core.Game;

/// <summary>A process as <c>proc_pidinfo(PROC_PIDTBSDINFO)</c> tells it.</summary>
/// <param name="Name">The kernel's name of the program (up to 32 characters; the 16-character <c>pbi_comm</c> when that is empty).</param>
public readonly record struct MacProcessInfo(int Pid, int ParentPid, uint Status, string Name)
{
    private const uint Zombie = 5;

    public bool IsZombie => Status == Zombie;
}

/// <summary>
/// What /proc gives on Linux, from libproc and sysctl on macOS: the process list, the parent, the zombie state, the program file, the
/// arguments and the working directory of any process the caller may inspect.
/// </summary>
[SupportedOSPlatform("macos")]
public static unsafe partial class MacProcessTree
{
    private const string Lib = "libSystem";

    private const int PidTBsdInfo = 3, PidVnodePathInfo = 9;
    private const int BsdInfoSize = 136, BsdInfoStatus = 4, BsdInfoParent = 16, BsdInfoComm = 48, BsdInfoName = 64;
    private const int CommLength = 16, NameLength = 32;
    // struct proc_vnodepathinfo: two struct vnode_info_path (a 152-byte struct vnode_info and a 1024-byte path); the first is the working directory.
    private const int VnodePathInfoSize = 2352, VnodePathOffset = 152;
    private const int PathBufferSize = 4096;
    private const int CtlKern = 1, KernProcArgs2 = 49;

    [LibraryImport(Lib, EntryPoint = "proc_listallpids")]
    private static partial int ListAllPids(int* buffer, int bytes);

    [LibraryImport(Lib, EntryPoint = "proc_pidinfo")]
    private static partial int PidInfo(int pid, int flavor, ulong argument, byte* buffer, int size);

    [LibraryImport(Lib, EntryPoint = "proc_pidpath")]
    private static partial int PidPath(int pid, byte* buffer, uint size);

    [LibraryImport(Lib, EntryPoint = "sysctl")]
    private static partial int Sysctl(int* name, uint nameLength, byte* old, nuint* oldLength, byte* replacement, nuint replacementLength);

    public static IEnumerable<int> AllPids()
    {
        int count = ListAllPids(null, 0);
        if (count <= 0)
            return [];
        // Processes can start between the two calls: room for some more.
        var pids = new int[count + 64];
        fixed (int* buffer = pids)
            count = ListAllPids(buffer, pids.Length * sizeof(int));
        return count <= 0 ? [] : pids.Take(Math.Min(count, pids.Length)).Where(p => p > 0);
    }

    /// <summary>Null when the process does not exist (or may not be inspected).</summary>
    public static MacProcessInfo? InfoOf(int pid)
    {
        Span<byte> info = stackalloc byte[BsdInfoSize];
        fixed (byte* buffer = info)
            if (PidInfo(pid, PidTBsdInfo, 0, buffer, BsdInfoSize) != BsdInfoSize)
                return null;
        var name = CString(info.Slice(BsdInfoName, NameLength));
        if (name.Length == 0)
            name = CString(info.Slice(BsdInfoComm, CommLength));
        return new MacProcessInfo(pid, (int)BinaryPrimitives.ReadUInt32LittleEndian(info[BsdInfoParent..]), BinaryPrimitives.ReadUInt32LittleEndian(info[BsdInfoStatus..]), name);
    }

    public static bool IsZombie(int pid) => InfoOf(pid) is { IsZombie: true };

    /// <summary>The process exists and has not exited (a zombie is waiting to be reaped).</summary>
    public static bool IsAlive(int pid) => InfoOf(pid) is { IsZombie: false };

    /// <summary>The file the process runs, symlinks resolved; null when the system does not tell.</summary>
    public static string? ExePath(int pid)
    {
        byte* buffer = stackalloc byte[PathBufferSize];
        int length = PidPath(pid, buffer, PathBufferSize);
        return length > 0 ? Encoding.UTF8.GetString(buffer, length) : null;
    }

    /// <summary>The working directory; null when the system does not tell.</summary>
    public static string? WorkingDirectory(int pid)
    {
        var info = new byte[VnodePathInfoSize];
        fixed (byte* buffer = info)
            if (PidInfo(pid, PidVnodePathInfo, 0, buffer, VnodePathInfoSize) != VnodePathInfoSize)
                return null;
        var path = CString(info.AsSpan(VnodePathOffset));
        return path.Length > 0 ? path : null;
    }

    /// <summary>The program path and the arguments (argv) the process was started with; null when the system does not tell.</summary>
    public static (string ExecPath, string[] Arguments)? ProcessArguments(int pid)
    {
        int* name = stackalloc int[3] { CtlKern, KernProcArgs2, pid };
        nuint length = 0;
        if (Sysctl(name, 3, null, &length, null, 0) != 0 || length == 0)
            return null;
        var data = new byte[(int)length + 4096];
        fixed (byte* buffer = data)
        {
            length = (nuint)data.Length;
            if (Sysctl(name, 3, buffer, &length, null, 0) != 0)
                return null;
        }
        return ParseProcessArguments(data.AsSpan(0, (int)length));
    }

    public static string[] Arguments(int pid) => ProcessArguments(pid)?.Arguments ?? [];

    /// <summary>
    /// The KERN_PROCARGS2 block: the argument count (int), the program path, NUL padding, then argc NUL-terminated arguments (the environment
    /// follows and is not read).
    /// </summary>
    internal static (string ExecPath, string[] Arguments)? ParseProcessArguments(ReadOnlySpan<byte> data)
    {
        if (data.Length < sizeof(int))
            return null;
        int argc = BinaryPrimitives.ReadInt32LittleEndian(data);
        var rest = data[sizeof(int)..];
        int end = rest.IndexOf((byte)0);
        if (argc < 0 || end < 0)
            return null;
        var execPath = Encoding.UTF8.GetString(rest[..end]);
        rest = rest[end..];
        while (!rest.IsEmpty && rest[0] == 0)
            rest = rest[1..];
        var arguments = new List<string>(Math.Min(argc, 256));
        for (int i = 0; i < argc && !rest.IsEmpty; i++)
        {
            end = rest.IndexOf((byte)0);
            if (end < 0)
                end = rest.Length;
            arguments.Add(Encoding.UTF8.GetString(rest[..end]));
            rest = rest[Math.Min(end + 1, rest.Length)..];
        }
        return (execPath, arguments.ToArray());
    }

    private static string CString(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
