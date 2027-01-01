using WowForeverLauncher.Core.Keys;
using WowForeverLauncher.Core.Memory;
using System.Runtime.CompilerServices;

namespace WowForeverLauncher.Core.Tests;

/// <summary>An in-memory "process": regions backed by byte arrays.</summary>
internal sealed class FakeMemory : IProcessMemory
{
    private readonly List<(MemoryRegion Region, byte[] Data)> _regions = new();
    public void Add(long baseAddress, byte[] data, RegionKind kind = RegionKind.Private, bool writable = true, bool fileBacked = false)
        => _regions.Add((new MemoryRegion(baseAddress, data.Length, kind, writable, fileBacked), data));
    public IEnumerable<MemoryRegion> Regions() => _regions.Select(r => r.Region).ToList();
    public int Read(long address, Span<byte> buffer)
    {
        foreach (var (r, d) in _regions)
            if (address >= r.Base && address < r.Base + r.Size)
            {
                int n = (int)Math.Min(buffer.Length, r.Base + r.Size - address);
                d.AsSpan((int)(address - r.Base), n).CopyTo(buffer);
                return n;
            }
        return 0;
    }
    public bool Write(long address, ReadOnlySpan<byte> data)
    {
        foreach (var (r, d) in _regions)
            if (address >= r.Base && address + data.Length <= r.Base + r.Size)
            {
                data.CopyTo(d.AsSpan((int)(address - r.Base)));
                return true;
            }
        return false;
    }
    public void Dispose() { }
}

public class KeyTableTests
{
    private static readonly byte[] ServerKey = Convert.FromHexString("02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69");
    private static readonly byte[] Flags = [1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 1, 1];

    /// <summary>A populated table: random-looking keys, flags 1 except record 9, byte 37 as given.</summary>
    internal static byte[] MakeTable(byte byte37 = 0, int seed = 7)
    {
        var rng = new Random(seed);
        var t = new byte[KeyTable.BlockSize];
        for (int i = 0; i < KeyTable.Entries; i++)
        {
            BitConverter.TryWriteBytes(t.AsSpan(i * 40), (uint)(i + 1));
            rng.NextBytes(t.AsSpan(i * 40 + 4, 32));
            t[i * 40 + 36] = Flags[i];
            t[i * 40 + 37] = byte37;
        }
        return t;
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]       // the Wine/Proton client
    [InlineData(127, true)]
    [InlineData(2, false)]
    [InlineData(200, false)]
    public void Byte37(byte value, bool expected) => Assert.Equal(expected, KeyTable.Looks(MakeTable(value), allowByte37One: true));

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]      // Windows: only a Wine/Proton client has 1 here (0.1.36)
    [InlineData(127, true)]
    public void Byte37OnWindows(byte value, bool expected) => Assert.Equal(expected, KeyTable.Looks(MakeTable(value), allowByte37One: false));

    [Fact]
    public void RejectsTheOidLookalike()
    {
        // The read-only OID table in Wow.exe has numbers 1..12 but every flag is 1 and byte 38 differs; here: record 9 flag wrong and a zero key.
        var t = MakeTable();
        t[8 * 40 + 36] = 5;
        Assert.False(KeyTable.Looks(t));
        t = MakeTable();
        t.AsSpan(3 * 40 + 4, 32).Clear();
        Assert.False(KeyTable.Looks(t));
    }

    [Fact]
    public void FindsTablesInPrivateMemoryOnly()
    {
        var mem = new FakeMemory();
        var heap = new byte[64 * 1024];
        MakeTable().CopyTo(heap, 4096 + 8);
        mem.Add(0x10000, heap);
        var mapped = new byte[8192];
        MakeTable(seed: 9).CopyTo(mapped, 64);
        mem.Add(0x900000, mapped, RegionKind.Mapped);
        Assert.Equal([0x10000L + 4096 + 8], KeyTable.FindAll(mem));
    }

    [Fact]
    public void FindsTableOnChunkBorder()
    {
        var mem = new FakeMemory();
        var big = new byte[9 * 1024 * 1024];
        MakeTable().CopyTo(big, 8 * 1024 * 1024 - 100);   // straddles the 8 MiB read boundary
        mem.Add(0x40000000, big);
        Assert.Single(KeyTable.FindAll(mem));
    }

    [Fact]
    public void WriteSetsOnlyTheKeyOfTheGroup()
    {
        var mem = new FakeMemory();
        var heap = new byte[8192];
        var table = MakeTable();
        table.CopyTo(heap, 256);
        mem.Add(0x1000, heap);
        Assert.Equal(TableState.Original, KeyTable.State(mem, 0x1000 + 256, 8, ServerKey));
        Assert.True(KeyTable.Write(mem, 0x1000 + 256, 8, ServerKey));
        Assert.Equal(TableState.Patched, KeyTable.State(mem, 0x1000 + 256, 8, ServerKey));
        var after = heap.AsSpan(256, KeyTable.BlockSize);
        Assert.True(after.Slice(7 * 40 + 4, 32).SequenceEqual(ServerKey));
        for (int i = 0; i < KeyTable.Entries; i++)
            if (i != 7)
                Assert.True(after.Slice(i * 40, 40).SequenceEqual(table.AsSpan(i * 40, 40)), $"record {i + 1} changed");
        Assert.True(after.Slice(7 * 40, 4).SequenceEqual(table.AsSpan(7 * 40, 4)) && after.Slice(7 * 40 + 36, 4).SequenceEqual(table.AsSpan(7 * 40 + 36, 4)));
    }

    [Fact]
    public async Task PatcherWaitsForTheTableThenKeepsTheKey()
    {
        var mem = new FakeMemory();
        var heap = new byte[16384];
        mem.Add(0x1000, heap);
        var statuses = new List<PatchStatus>();
        var progress = new Progress<PatchStatus>(statuses.Add);
        var opts = new KeyPatcherOptions { ScanInterval = TimeSpan.FromMilliseconds(10), GuardInterval = TimeSpan.FromMilliseconds(10) };
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, 8, ServerKey, new SyncProgress(statuses), cts.Token, opts);

        await Task.Delay(100);
        Assert.Equal([PatchStatus.Waiting], statuses);            // login not pressed yet: the real table does not exist

        var table = MakeTable();
        table.CopyTo(heap, 512);                                   // the client builds its table
        await WaitFor(() => statuses.Contains(PatchStatus.Applied));
        Assert.True(heap.AsSpan(512 + 7 * 40 + 4, 32).SequenceEqual(ServerKey));

        table.CopyTo(heap, 512);                                   // the client restores its table
        await WaitFor(() => statuses.Contains(PatchStatus.Reapplied));
        Assert.True(heap.AsSpan(512 + 7 * 40 + 4, 32).SequenceEqual(ServerKey));

        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task PatcherNeverWritesMappedMemory()
    {
        var mem = new FakeMemory();
        var mapped = new byte[8192];
        MakeTable().CopyTo(mapped, 64);
        var snapshot = mapped.ToArray();
        mem.Add(0x5000, mapped, RegionKind.Mapped);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource(200);
        await KeyPatcher.RunAsync(mem, 8, ServerKey, new SyncProgress(statuses), cts.Token,
            new KeyPatcherOptions { ScanInterval = TimeSpan.FromMilliseconds(10), GuardInterval = TimeSpan.FromMilliseconds(10) });
        Assert.Equal(snapshot, mapped);
        Assert.DoesNotContain(PatchStatus.Applied, statuses);
    }

    private sealed class SyncProgress(List<PatchStatus> sink) : IProgress<PatchStatus>
    {
        public void Report(PatchStatus value) { lock (sink) sink.Add(value); }
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition(), "timed out");
    }
}

public class LinuxProcessMemoryTests
{
    [Fact]
    public void ParsesMapsLines()
    {
        Assert.True(LinuxProcessMemory.TryParseMapsLine("71634000-71635000 rw-p 00000000 00:00 0 ", out var anon));
        Assert.Equal(new MemoryRegion(0x71634000, 0x1000, RegionKind.Private, true), anon);
        Assert.True(LinuxProcessMemory.TryParseMapsLine("5ad7000-5ad9000 rw-s 00000000 00:01 123   /memfd:wine-mapping (deleted)", out var memfd));
        Assert.Equal(RegionKind.Mapped, memfd.Kind);
        Assert.True(LinuxProcessMemory.TryParseMapsLine("555500000000-555500200000 rw-p 00000000 00:00 0   [heap]", out var heap));
        Assert.Equal(RegionKind.Private, heap.Kind);
        Assert.True(LinuxProcessMemory.TryParseMapsLine("7f00-7f10 r--p 00000000 08:01 5 /usr/lib/libc.so.6", out var lib));
        Assert.Equal(RegionKind.Other, lib.Kind);
        Assert.False(LinuxProcessMemory.TryParseMapsLine("7f00-7f10 ---p 00000000 00:00 0", out _));
    }

    [Fact]
    public unsafe void FindsAndPatchesATableInItsOwnProcess()
    {
        if (!OperatingSystem.IsLinux())
            return;
        var key = Convert.FromHexString("02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69");
        var buffer = GC.AllocateArray<byte>(1 << 20, pinned: true);
        KeyTableTests.MakeTable(seed: 21).CopyTo(buffer, 4096 + 4);
        using var mem = new LinuxProcessMemory(Environment.ProcessId);
        long address = (long)Unsafe.AsPointer(ref buffer[4096 + 4]);
        Assert.Contains(address, KeyTable.FindAll(mem));
        Assert.True(KeyTable.Write(mem, address, 8, key));
        Assert.True(buffer.AsSpan(4096 + 4 + 7 * 40 + 4, 32).SequenceEqual(key));
    }
}
