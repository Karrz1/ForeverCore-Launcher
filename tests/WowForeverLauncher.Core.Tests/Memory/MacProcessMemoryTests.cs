using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Tests.Memory;

[SupportedOSPlatform("macos")]
public class MacProcessMemoryTests
{
    private const int ProtNone = 0, ProtRead = 1, ProtWrite = 2, MapPrivate = 2, MapAnon = 0x1000;
    private const byte SmCow = 1, SmPrivate = 2, SmEmpty = 3, SmShared = 4, SmTrueShared = 5, SmPrivateAliased = 6, SmSharedAliased = 7;
    private const int VmProtExecute = 4;

    [DllImport("libc", EntryPoint = "mmap")] private static extern nint Mmap(nint address, nuint length, int protection, int flags, int fd, long offset);
    [DllImport("libc", EntryPoint = "mprotect")] private static extern int Mprotect(nint address, nuint length, int protection);
    [DllImport("libc", EntryPoint = "munmap")] private static extern int Munmap(nint address, nuint length);

    [Theory]
    [InlineData(SmPrivate, 0, false, 0u, RegionKind.Private, false)]
    [InlineData(SmCow, 0, false, 0u, RegionKind.Private, false)]
    [InlineData(SmEmpty, 0, false, 0u, RegionKind.Private, false)]
    [InlineData(SmPrivateAliased, 0, false, 0u, RegionKind.Private, false)]
    [InlineData(SmShared, 0, false, 0u, RegionKind.Mapped, false)]
    [InlineData(SmTrueShared, 0, false, 0u, RegionKind.Mapped, false)]
    [InlineData(SmSharedAliased, 0, false, 0u, RegionKind.Mapped, false)]
    // file behind the region: an image unless it is a shared view of a data file
    [InlineData(SmCow, 0, true, 0u, RegionKind.Other, false)]
    [InlineData(SmPrivate, 0, true, 0u, RegionKind.Other, false)]
    [InlineData(SmShared, 0, true, 0u, RegionKind.Mapped, true)]
    [InlineData(SmTrueShared, 0, true, 0u, RegionKind.Mapped, true)]
    [InlineData(SmShared, VmProtExecute, true, 0u, RegionKind.Other, false)]
    [InlineData(SmTrueShared, 0, true, 1u, RegionKind.Other, false)]
    public void Regions_are_classified_by_share_mode_and_file(byte shareMode, int maxProtection, bool hasFile, uint depth, RegionKind kind, bool fileBacked)
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Assert.Equal((kind, fileBacked), MacProcessMemory.Classify(shareMode, maxProtection, hasFile, depth));
    }

    [Fact]
    public void A_refused_task_for_pid_tells_the_player_what_to_do()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        var failure = MacProcessMemory.Failure(4242, 5);

        Assert.IsType<UnauthorizedAccessException>(failure);
        Assert.Contains("KERN_FAILURE (5)", failure.Message);
        Assert.Contains("4242", failure.Message);
        Assert.Contains("root", failure.Message);
        Assert.Contains("com.apple.security.cs.debugger", failure.Message);
        Assert.Contains("hardened", failure.Message);
        Assert.IsType<IOException>(MacProcessMemory.Failure(4242, 4));
        Assert.Contains("(4)", MacProcessMemory.Failure(4242, 4).Message);
        Assert.Contains("returned 46", MacProcessMemory.Failure(4242, 46).Message);
    }

    [Fact]
    public void A_process_that_does_not_exist_cannot_be_opened()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Assert.False(MacProcessMemory.CanOpen(int.MaxValue));
        var failure = Record.Exception(() => new MacProcessMemory(int.MaxValue));
        Assert.True(failure is IOException or UnauthorizedAccessException);
    }

    [Fact]
    public unsafe void Reads_and_writes_the_memory_of_the_current_process()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        const int size = 1 << 20;
        byte* block = (byte*)NativeMemory.AlignedAlloc(size, 16384);
        try
        {
            for (int i = 0; i < size; i++)
                block[i] = (byte)(i * 31 + 7);
            Assert.True(MacProcessMemory.CanOpen(Environment.ProcessId));
            using var memory = new MacProcessMemory(Environment.ProcessId);
            long address = (long)block;

            var region = Assert.Single(memory.Regions(), r => r.Base <= address && address < r.Base + r.Size);
            Assert.Equal(RegionKind.Private, region.Kind);
            Assert.True(region.Writable);
            Assert.False(region.FileBacked);

            var read = new byte[4096];
            Assert.Equal(read.Length, memory.Read(address + 100, read));
            for (int i = 0; i < read.Length; i++)
                Assert.Equal((byte)((i + 100) * 31 + 7), read[i]);

            byte[] data = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03];
            Assert.True(memory.Write(address + 5000, data));
            Assert.True(new ReadOnlySpan<byte>(block + 5000, data.Length).SequenceEqual(data));
            Assert.Equal(unchecked((byte)(5007 * 31 + 7)), block[5007]);   // the neighbours stay as they were

            Assert.Equal(0, memory.Read(address, []));
            Assert.True(memory.Write(address, []));
        }
        finally
        {
            NativeMemory.AlignedFree(block);
        }
    }

    [Fact]
    public unsafe void A_read_only_page_is_written_through_and_stays_read_only()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        nuint page = (nuint)Environment.SystemPageSize;
        nint block = Mmap(0, page * 2, ProtRead | ProtWrite, MapPrivate | MapAnon, -1, 0);
        Assert.NotEqual(-1, block);
        try
        {
            new Span<byte>((void*)block, (int)(page * 2)).Fill(0x11);
            Assert.Equal(0, Mprotect(block, page, ProtRead));
            using var memory = new MacProcessMemory(Environment.ProcessId);

            Assert.True(memory.Write(block + 10, [1, 2, 3, 4]));

            Assert.Equal([0x11, 0x11, 1, 2, 3, 4, 0x11, 0x11], new ReadOnlySpan<byte>((byte*)block + 8, 8).ToArray());
            var region = Assert.Single(memory.Regions(), r => r.Base == block && r.Size == (long)page);
            Assert.False(region.Writable);
        }
        finally
        {
            Munmap(block, page * 2);
        }
    }

    [Fact]
    public unsafe void A_read_stops_at_the_first_unreadable_page_and_a_write_lifts_the_protection_only_for_itself()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        nuint page = (nuint)Environment.SystemPageSize;
        nint block = Mmap(0, page * 3, ProtRead | ProtWrite, MapPrivate | MapAnon, -1, 0);
        Assert.NotEqual(-1, block);
        try
        {
            new Span<byte>((void*)block, (int)(page * 3)).Fill(0x22);
            Assert.Equal(0, Mprotect(block + (nint)page, page, ProtNone));
            using var memory = new MacProcessMemory(Environment.ProcessId);

            var buffer = new byte[(int)page * 3];
            Assert.Equal((int)page, memory.Read(block, buffer));
            Assert.All(buffer.Take((int)page), b => Assert.Equal(0x22, b));
            Assert.Equal(0, memory.Read(block + (nint)page, buffer));
            Assert.True(memory.Write(block + (nint)page - 2, [1, 2, 3, 4]));
            Assert.Equal([0x22, 1, 2], new ReadOnlySpan<byte>((byte*)block + (int)page - 3, 3).ToArray());
            Assert.Equal(0, memory.Read(block + (nint)page, buffer));   // unreadable again
            Assert.DoesNotContain(memory.Regions(), r => r.Base <= block + (nint)page && block + (nint)page < r.Base + r.Size);
            Assert.False(memory.Write(8, [1]));   // nothing is mapped there
        }
        finally
        {
            Munmap(block, page * 3);
        }
    }
}
