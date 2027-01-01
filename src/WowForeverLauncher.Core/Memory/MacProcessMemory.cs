using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WowForeverLauncher.Core.Memory;

/// <summary>
/// Reads and writes another process' memory through its Mach task port. <c>task_for_pid</c> succeeds for a process of the same user only
/// when the launcher runs as root or is signed with the <c>com.apple.security.cs.debugger</c> entitlement (the system then asks the player
/// once to allow debugging), and only when the target allows it: a Wine build with the hardened runtime does not. The addresses are the
/// guest addresses of the Wine process; under Rosetta 2 they are plain addresses of the process' own (x86_64) address space.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed unsafe partial class MacProcessMemory : IProcessMemory
{
    private const string Lib = "libSystem";

    private const int KernSuccess = 0;
    private const int KernInvalidArgument = 4;
    private const int KernFailure = 5;
    private const int KernProtectionFailure = 2;

    private const int VmProtRead = 1, VmProtWrite = 2, VmProtExecute = 4, VmProtCopy = 0x10;
    private const byte ShareShared = 4, ShareTrueShared = 5, ShareSharedAliased = 7;

    /// <summary>VM_REGION_SUBMAP_INFO_V2: the layout every macOS since 10.15 fills in; later versions only append fields.</summary>
    private const uint SubmapInfoCount = 19;
    private const uint MaxNesting = 8;
    private const int PathBufferSize = 4096;
    private const int FallbackChunk = 0x1000;

    /// <summary>vm_region_submap_info_data_64_t from &lt;mach/vm_region.h&gt;, which is declared inside <c>#pragma pack(push, 4)</c>.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SubmapInfo
    {
        public int Protection, MaxProtection;
        public uint Inheritance;
        public ulong Offset;
        public uint UserTag, PagesResident, PagesSharedNowPrivate, PagesSwappedOut, PagesDirtied, RefCount;
        public ushort ShadowDepth;
        public byte ExternalPager, ShareMode;
        public int IsSubmap, Behavior;
        public uint ObjectId;
        public ushort UserWiredCount, Flags;
        public uint PagesReusable;
        public ulong ObjectIdFull;
        public uint PagesWired;
        public ushort WireTag, Padding;
    }

    [LibraryImport(Lib, EntryPoint = "mach_task_self")]
    private static partial uint MachTaskSelf();

    [LibraryImport(Lib, EntryPoint = "task_for_pid")]
    private static partial int TaskForPid(uint target, int pid, out uint task);

    [LibraryImport(Lib, EntryPoint = "mach_port_deallocate")]
    private static partial int PortDeallocate(uint task, uint name);

    [LibraryImport(Lib, EntryPoint = "mach_vm_region_recurse")]
    private static partial int RegionRecurse(uint task, ref ulong address, out ulong size, ref uint depth, out SubmapInfo info, ref uint count);

    [LibraryImport(Lib, EntryPoint = "mach_vm_read_overwrite")]
    private static partial int ReadOverwrite(uint task, ulong address, ulong size, ulong data, out ulong done);

    [LibraryImport(Lib, EntryPoint = "mach_vm_write")]
    private static partial int VmWrite(uint task, ulong address, nint data, uint count);

    [LibraryImport(Lib, EntryPoint = "mach_vm_protect")]
    private static partial int VmProtect(uint task, ulong address, ulong size, int setMaximum, int protection);

    [LibraryImport(Lib, EntryPoint = "proc_regionfilename")]
    private static partial int RegionFileName(int pid, ulong address, byte* buffer, uint size);

    private readonly int _pid;
    private uint _task;

    public MacProcessMemory(int pid)
    {
        _pid = pid;
        var result = TaskForPid(MachTaskSelf(), pid, out _task);
        if (result != KernSuccess)
            throw Failure(pid, result);
    }

    /// <summary>True when the task port of <paramref name="pid"/> can be had, that is when the key patch can work.</summary>
    public static bool CanOpen(int pid)
    {
        if (TaskForPid(MachTaskSelf(), pid, out var task) != KernSuccess)
            return false;
        _ = PortDeallocate(MachTaskSelf(), task);
        return true;
    }

    internal static Exception Failure(int pid, int result)
    {
        var message = Describe(pid, result);
        return result is KernFailure or KernProtectionFailure ? new UnauthorizedAccessException(message) : new IOException(message);
    }

    /// <summary>The text for the player: what the kernel code means and what to do about it. KERN_FAILURE is what a refused task_for_pid returns.</summary>
    internal static string Describe(int pid, int result) => result switch
    {
        KernFailure => $"Could not open process {pid} for memory access: task_for_pid returned KERN_FAILURE (5). "
            + "macOS only allows it when the launcher runs as root (start it with sudo) or its binary is signed with the com.apple.security.cs.debugger entitlement "
            + "(allow the Developer Tools prompt when macOS asks). The Wine build may also be hardened, which makes the game process not debuggable: "
            + "use a Wine build without the hardened runtime, or one re-signed with the com.apple.security.get-task-allow entitlement.",
        KernProtectionFailure => $"Could not open process {pid} for memory access: task_for_pid returned KERN_PROTECTION_FAILURE (2). "
            + "The process is protected; run the launcher as root or with the com.apple.security.cs.debugger entitlement.",
        KernInvalidArgument => $"Could not open process {pid} for memory access: task_for_pid returned KERN_INVALID_ARGUMENT (4). The process is gone.",
        _ => $"Could not open process {pid} for memory access: task_for_pid returned {result}.",
    };

    public IEnumerable<MemoryRegion> Regions()
    {
        ulong address = 0;
        uint depth = 0;
        while (TryQuery(address, ref depth, out var start, out var size, out var info))
        {
            if (info.IsSubmap != 0)
            {
                // A submap (the shared library cache) stands for the regions inside it: ask again at the same place, one level deeper.
                if (++depth > MaxNesting)
                    yield break;
                address = start;
                continue;
            }
            if (size == 0 || start + size < start)
                yield break;
            address = start + size;
            if ((info.Protection & VmProtRead) == 0 || size > long.MaxValue || start > long.MaxValue)
                continue;
            var (kind, fileBacked) = Classify(info.ShareMode, info.MaxProtection, HasFile(start), depth);
            yield return new MemoryRegion((long)start, (long)size, kind, (info.Protection & VmProtWrite) != 0, fileBacked);
        }
    }

    /// <summary>
    /// A region with no file behind it is private memory unless it is shared (then it is a mapping, the kind Wine uses for some of its heap).
    /// A region backed by a file is a library or executable image (Other), except a shared, never-executable view of a data file, which is a
    /// file view that must not be written.
    /// </summary>
    internal static (RegionKind Kind, bool FileBacked) Classify(byte shareMode, int maxProtection, bool hasFile, uint depth)
    {
        bool shared = shareMode is ShareShared or ShareTrueShared or ShareSharedAliased;
        if (!hasFile)
            return (shared ? RegionKind.Mapped : RegionKind.Private, false);
        if (shared && depth == 0 && (maxProtection & VmProtExecute) == 0)
            return (RegionKind.Mapped, true);
        return (RegionKind.Other, false);
    }

    private bool HasFile(ulong address)
    {
        byte* buffer = stackalloc byte[PathBufferSize];
        return RegionFileName(_pid, address, buffer, PathBufferSize) > 0;
    }

    private bool TryQuery(ulong address, ref uint depth, out ulong start, out ulong size, out SubmapInfo info)
    {
        start = address;
        uint count = SubmapInfoCount;
        info = default;
        return RegionRecurse(_task, ref start, out size, ref depth, out info, ref count) == KernSuccess;
    }

    /// <summary>The leaf region that holds <paramref name="address"/>, looking through submaps.</summary>
    private bool TryQueryLeaf(ulong address, out ulong start, out ulong size, out SubmapInfo info)
    {
        uint depth = 0;
        while (TryQuery(address, ref depth, out start, out size, out info))
        {
            if (info.IsSubmap == 0)
                return true;
            if (++depth > MaxNesting)
                break;
            address = start;
        }
        start = size = 0;
        info = default;
        return false;
    }

    public int Read(long address, Span<byte> buffer)
    {
        if (buffer.IsEmpty || address < 0)
            return 0;
        fixed (byte* target = buffer)
        {
            if (ReadOverwrite(_task, (ulong)address, (ulong)buffer.Length, (ulong)target, out var done) == KernSuccess)
                return (int)done;
            // Part of the range is unreadable: hand back what comes before it, like pread does.
            int total = 0;
            while (total < buffer.Length)
            {
                ulong at = (ulong)address + (ulong)total;
                int chunk = (int)Math.Min(FallbackChunk - (at % FallbackChunk), (ulong)(buffer.Length - total));
                if (ReadOverwrite(_task, at, (ulong)chunk, (ulong)(target + total), out done) != KernSuccess || done == 0)
                    break;
                total += (int)done;
            }
            return total;
        }
    }

    public bool Write(long address, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return true;
        if (address < 0)
            return false;
        fixed (byte* source = data)
        {
            if (VmWrite(_task, (ulong)address, (nint)source, (uint)data.Length) == KernSuccess)
                return true;
            return WriteThroughProtection((ulong)address, source, data.Length);
        }
    }

    /// <summary>
    /// A write to a read-only page fails. Makes the pages of the range writable (as a private copy, so a page shared with a file is never
    /// changed on disk), writes, and puts the old protection back.
    /// </summary>
    private bool WriteThroughProtection(ulong address, byte* source, int length)
    {
        ulong end = address + (ulong)length;
        var unlocked = new List<(ulong Address, ulong Size, int Protection)>();
        bool ok = true;
        for (ulong at = address; at < end;)
        {
            if (!TryQueryLeaf(at, out var start, out var size, out var info) || start > at)
            {
                ok = false;
                break;
            }
            ulong pieceEnd = Math.Min(end, start + size);
            if ((info.Protection & VmProtWrite) == 0)
            {
                if (VmProtect(_task, at, pieceEnd - at, 0, VmProtRead | VmProtWrite | VmProtCopy) != KernSuccess)
                {
                    ok = false;
                    break;
                }
                unlocked.Add((at, pieceEnd - at, info.Protection));
            }
            at = pieceEnd;
        }
        if (ok)
            ok = VmWrite(_task, address, (nint)source, (uint)length) == KernSuccess;
        foreach (var (at, size, protection) in unlocked)
            _ = VmProtect(_task, at, size, 0, protection);
        return ok;
    }

    public void Dispose()
    {
        var task = Interlocked.Exchange(ref _task, 0);
        if (task != 0)
            _ = PortDeallocate(MachTaskSelf(), task);
    }
}
