using WowForeverLauncher.Core.Keys;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Tests;

public sealed class KeyAnchorSearchTests : IDisposable
{
    private static readonly byte[] OurKey = Convert.FromHexString("02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69");
    private const int Group = 8;
    private readonly string _dir = Directory.CreateTempSubdirectory("anchors").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static byte[] OriginalKey(int group) => Enumerable.Range(0, 32).Select(i => (byte)(group * 17 + i * 7 + 1)).ToArray();

    private static KeyAnchorSearch Learned()
    {
        var search = new KeyAnchorSearch();
        Assert.True(search.Learn(KeyTableTests.MakeTable(), OurKey));
        return search;
    }

    /// <summary>A key table with the given record size, the keys the search remembers (from MakeTable) at the usual offsets within each record.</summary>
    private static byte[] TableWithStride(KeyAnchorSearch known, int stride)
    {
        var t = new byte[stride * 12];
        for (int g = 1; g <= 12; g++)
        {
            BitConverter.TryWriteBytes(t.AsSpan((g - 1) * stride), (uint)g);
            known.KeyOf(g)!.CopyTo(t, (g - 1) * stride + 4);
        }
        return t;
    }

    private static FakeMemory MemoryWith(byte[] table, int regionSize = 0x4000)
    {
        var data = new byte[regionSize];
        table.CopyTo(data, 0x100);
        var mem = new FakeMemory();
        mem.Add(0x2000_0000, data);
        return mem;
    }

    [Fact]
    public void LearnRemembersAllRecordsOnce()
    {
        var search = Learned();
        Assert.Equal(12, search.Known);
        Assert.False(search.Learn(KeyTableTests.MakeTable(), OurKey));
        Assert.Equal(KeyTableTests.MakeTable().AsSpan(4 + 40 * 7, 32).ToArray(), search.KeyOf(8));
    }

    [Fact]
    public void LearnSkipsOurKeyAndZeroKeys()
    {
        var table = KeyTableTests.MakeTable();
        OurKey.CopyTo(table, 7 * 40 + 4);
        Array.Clear(table, 2 * 40 + 4, 32);
        var search = new KeyAnchorSearch();
        search.Learn(table, OurKey);
        Assert.Equal(10, search.Known);
        Assert.Null(search.KeyOf(8));
        Assert.Null(search.KeyOf(3));
    }

    [Fact]
    public void LearnHandlesShortTables()
    {
        var search = new KeyAnchorSearch();
        search.Learn(KeyTableTests.MakeTable().AsSpan(0, 100), OurKey);
        Assert.Equal(2, search.Known);
    }

    [Fact]
    public void SaveLoadRoundTripAndFormat()
    {
        var path = Path.Combine(_dir, "key-anchors.txt");
        var search = Learned();
        Assert.True(search.Save(path));
        var lines = File.ReadAllLines(path);
        Assert.StartsWith("# ", lines[0]);
        Assert.Equal(14, lines.Length);
        Assert.Equal("8 " + Convert.ToHexStringLower(search.KeyOf(8)!), lines.Single(l => l.StartsWith("8 ")));
        Assert.False(File.Exists(path + ".tmp"));

        var loaded = KeyAnchorSearch.Load(path);
        Assert.Equal(12, loaded.Known);
        for (int g = 1; g <= 12; g++)
            Assert.Equal(search.KeyOf(g), loaded.KeyOf(g));
    }

    [Fact]
    public void LoadSkipsBadLinesAndReadsUpperCaseHex()
    {
        var path = Path.Combine(_dir, "a.txt");
        var good = Convert.ToHexString(OriginalKey(3));
        File.WriteAllLines(path,
        [
            "# comment", "", "3 " + good, "13 " + good, "0 " + good, "4 abc", "5 " + new string('0', 64), "6 " + new string('z', 64),
            "7 " + good + " extra", "x " + good, "\t9\t" + good,
        ]);
        var loaded = KeyAnchorSearch.Load(path);
        Assert.Equal(2, loaded.Known);
        Assert.Equal(OriginalKey(3), loaded.KeyOf(3));
        Assert.Equal(OriginalKey(3), loaded.KeyOf(9));
    }

    [Fact]
    public void LoadOfMissingFileOrNullIsEmpty()
    {
        Assert.Equal(0, KeyAnchorSearch.Load(Path.Combine(_dir, "none.txt")).Known);
        Assert.Equal(0, KeyAnchorSearch.Load(null).Known);
    }

    [Fact]
    public void SaveReplacesReadOnlyFileAndFailsWithoutFolder()
    {
        var path = Path.Combine(_dir, "ro.txt");
        File.WriteAllText(path, "old");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.True(Learned().Save(path));
        Assert.StartsWith("# ", File.ReadAllLines(path)[0]);
        Assert.False(Learned().Save(Path.Combine(_dir, "missing", "k.txt")));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(48)]
    [InlineData(64)]
    [InlineData(256)]
    public void FindsTableWithUnknownRecordSize(int stride)
    {
        var search = Learned();
        var mem = MemoryWith(TableWithStride(search, stride));
        var result = search.Find(mem, Group, OurKey);
        var table = Assert.Single(result.Tables);
        Assert.Equal(stride, table.Stride);
        Assert.Equal(table.Base + (long)(Group - 1) * stride, table.Slot);
        Assert.False(table.AlreadyOurs);
        Assert.Equal(12, table.Voters.Count);
        Assert.Equal(TableState.Original, search.State(mem, table, Group, OurKey));
    }

    [Fact]
    public void WriteThenFindAgainReportsAlreadyOurs()
    {
        var search = Learned();
        var mem = MemoryWith(TableWithStride(search, 48));
        var table = Assert.Single(search.Find(mem, Group, OurKey).Tables);
        Assert.True(search.Write(mem, table, Group, OurKey));
        Assert.Equal(TableState.Patched, search.State(mem, table, Group, OurKey));

        var again = Assert.Single(search.Find(mem, Group, OurKey).Tables);
        Assert.True(again.AlreadyOurs);
        Assert.Equal(table.Slot, again.Slot);
        Assert.True(search.Write(mem, again, Group, OurKey));
    }

    [Fact]
    public void TwoTablesAreBothReported()
    {
        var search = Learned();
        var table = TableWithStride(search, 48);
        var data = new byte[0x4000];
        table.CopyTo(data, 0x100);
        table.CopyTo(data, 0x1000);
        var mem = new FakeMemory();
        mem.Add(0x3000_0000, data);
        var result = search.Find(mem, Group, OurKey);
        Assert.Equal(2, result.Tables.Count);
        Assert.NotEqual(result.Tables[0].Slot, result.Tables[1].Slot);
    }

    [Fact]
    public void FindsTableAcrossChunkBorder()
    {
        var search = Learned();
        var table = TableWithStride(search, 48);
        const int chunk = 8 * 1024 * 1024;
        var data = new byte[chunk + 0x10000];
        // The record of group 3 starts 8 bytes before the border; its key straddles it.
        table.CopyTo(data, chunk - 2 * 48 - 8 - 4);
        var mem = new FakeMemory();
        mem.Add(0x4000_0000, data);
        var found = Assert.Single(search.Find(mem, Group, OurKey).Tables);
        Assert.Equal(0x4000_0000L + chunk - 2 * 48 - 12 + 4, found.Base);   // Base is the address of group 1's key
    }

    [Fact]
    public void IgnoresMappedAndReadOnlyRegions()
    {
        var search = Learned();
        var table = TableWithStride(search, 48);
        var data = new byte[0x1000];
        table.CopyTo(data, 0x40);
        var mem = new FakeMemory();
        mem.Add(0x1000_0000, data, RegionKind.Mapped);
        mem.Add(0x2000_0000, data, RegionKind.Private, writable: false);
        mem.Add(0x3000_0000, data, RegionKind.Other);
        var result = search.Find(mem, Group, OurKey);
        Assert.Empty(result.Tables);
        Assert.Equal(0, result.Hits);
    }

    [Fact]
    public void RejectsBlockWithForeignKeyInAnotherGroupsSlot()
    {
        var search = Learned();
        var table = TableWithStride(search, 48);
        search.KeyOf(3)!.CopyTo(table, 4 * 48 + 4);   // group 5's slot holds group 3's key
        var mem = MemoryWith(table);
        Assert.Empty(search.Find(mem, Group, OurKey).Tables);
    }

    [Fact]
    public void SlotThatHoldsNeitherOriginalNorOurKeyIsNotUsable()
    {
        var search = Learned();
        var table = TableWithStride(search, 48);
        new Random(3).NextBytes(table.AsSpan(7 * 48 + 4, 32));
        var result = search.Find(MemoryWith(table), Group, OurKey);
        Assert.Empty(result.Tables);
        Assert.Equal(1, result.Blocks);
        Assert.Equal(1, result.NoSlot);
        Assert.Equal("backup search: 11 remembered key copies, 1 blocks with 3+ in place, 1 without our group's key in its place, 0 usable", result.Summary());
    }

    [Fact]
    public void NeedsThreeOtherVoters()
    {
        var search = Learned();
        var table = TableWithStride(search, 48);
        for (int g = 1; g <= 12; g++)
            if (g is not (Group or 1 or 2))
                Array.Clear(table, (g - 1) * 48 + 4, 32);
        Assert.Empty(search.Find(MemoryWith(table), Group, OurKey).Tables);
    }

    [Fact]
    public void NeedsFourKnownGroupsAndTheWantedOne()
    {
        var few = new KeyAnchorSearch();
        var table = KeyTableTests.MakeTable();
        few.Learn(table.AsSpan(0, 3 * 40), OurKey);
        Assert.Equal(AnchorSearchResult.Empty, few.Find(new FakeMemory(), Group, OurKey));

        var search = Learned();
        Assert.Equal(AnchorSearchResult.Empty, search.Find(new FakeMemory(), 0, OurKey));
        Assert.Equal(AnchorSearchResult.Empty, search.Find(new FakeMemory(), 13, OurKey));

        var noWanted = new KeyAnchorSearch();
        var withoutEight = KeyTableTests.MakeTable();
        Array.Clear(withoutEight, 7 * 40 + 4, 32);
        noWanted.Learn(withoutEight, OurKey);
        Assert.Equal(AnchorSearchResult.Empty, noWanted.Find(new FakeMemory(), Group, OurKey));
    }

    [Fact]
    public void StateIsInvalidWhenAVoterChanged()
    {
        var search = Learned();
        var mem = MemoryWith(TableWithStride(search, 48));
        var table = Assert.Single(search.Find(mem, Group, OurKey).Tables);
        mem.Write(table.Base + 4, new byte[32].Select(_ => (byte)9).ToArray());
        Assert.Equal(TableState.Invalid, search.State(mem, table, Group, OurKey));
    }

    [Fact]
    public void StateIsInvalidWhenMemoryIsGone()
    {
        var search = Learned();
        var table = new AnchorTable(0x1000, 48, [1, 2, 3], 0x1000 + 7 * 48, false);
        Assert.Equal(TableState.Invalid, search.State(new FakeMemory(), table, Group, OurKey));
    }
}
