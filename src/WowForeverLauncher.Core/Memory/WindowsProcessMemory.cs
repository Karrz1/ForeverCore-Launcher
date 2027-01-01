using System.Runtime.InteropServices;
using System.Text;

namespace WowForeverLauncher.Core.Memory;

/// <summary>kernel32 ReadProcessMemory/WriteProcessMemory, as the original launcher does on Windows.</summary>
public sealed class WindowsProcessMemory : IProcessMemory
{
    private const uint AccessQueryVmReadWriteOperation = 0x0400 | 0x0010 | 0x0020 | 0x0008;
    private const uint MemCommit = 0x1000, MemPrivate = 0x20000, MemMapped = 0x40000, PageReadWrite = 0x04;
    private const long MaxUserAddress = 0x7FFFFFFF0000;

    [StructLayout(LayoutKind.Sequential)]
    private struct Mbi
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public nint RegionSize;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint VirtualQueryEx(nint h, nint addr, out Mbi mbi, nint len);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern unsafe bool ReadProcessMemory(nint h, nint addr, byte* buf, nint size, out nint read);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern unsafe bool WriteProcessMemory(nint h, nint addr, byte* buf, nint size, out nint written);

    [DllImport("psapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetMappedFileName(nint h, nint addr, StringBuilder name, uint size);

    private readonly nint _handle;

    public WindowsProcessMemory(int pid)
    {
        _handle = OpenProcess(AccessQueryVmReadWriteOperation, false, pid);
        if (_handle == 0)
            throw new IOException($"Could not open process {pid} (error {Marshal.GetLastWin32Error()}).");
    }

    public IEnumerable<MemoryRegion> Regions()
    {
        long address = 0;
        var size = (nint)Marshal.SizeOf<Mbi>();
        while (address < MaxUserAddress && VirtualQueryEx(_handle, (nint)address, out var mbi, size) != 0)
        {
            long length = mbi.RegionSize;
            if (length <= 0)
                yield break;
            if (mbi.State == MemCommit && mbi.Protect == PageReadWrite)
            {
                var kind = mbi.Type switch { MemPrivate => RegionKind.Private, MemMapped => RegionKind.Mapped, _ => RegionKind.Other };
                yield return new MemoryRegion(mbi.BaseAddress, length, kind, true, kind == RegionKind.Mapped && FileBacked(mbi.BaseAddress));
            }
            address = (long)mbi.BaseAddress + length;
        }
    }

    /// <summary>The section behind the address is a file on disk: a write there could change a game file.</summary>
    private bool FileBacked(nint address)
    {
        try
        {
            return GetMappedFileName(_handle, address, new StringBuilder(260), 260) != 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;
        }
    }

    public unsafe int Read(long address, Span<byte> buffer)
    {
        fixed (byte* p = buffer)
            return ReadProcessMemory(_handle, (nint)address, p, buffer.Length, out var read) ? (int)read : 0;
    }

    public unsafe bool Write(long address, ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
            return WriteProcessMemory(_handle, (nint)address, p, data.Length, out var written) && written == data.Length;
    }

    public void Dispose() => CloseHandle(_handle);
}
