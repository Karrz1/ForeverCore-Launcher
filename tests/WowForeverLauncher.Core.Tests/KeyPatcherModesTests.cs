using WowForeverLauncher.Core.Keys;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Tests;

/// <summary>The 0.1.36 behaviour of the key patcher: backup search, certificate key mode, crash guard, key scan report.</summary>
public sealed class KeyPatcherModesTests : IDisposable
{
    private static readonly byte[] ServerKey = Convert.FromHexString("02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69");
    private const int Group = 8;
    private readonly string _dir = Directory.CreateTempSubdirectory("keypatcher").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string AnchorsPath => Path.Combine(_dir, "key-anchors.txt");

    private static KeyPatcherOptions Fast(string? anchors = null, Func<bool>? crashed = null, Action<string>? report = null,
        TimeSpan? certScan = null) => new()
    {
        ScanInterval = TimeSpan.FromMilliseconds(10),
        GuardInterval = TimeSpan.FromMilliseconds(10),
        RewriteInterval = TimeSpan.FromMilliseconds(10),
        ErrorInterval = TimeSpan.FromMilliseconds(10),
        CertCheckInterval = TimeSpan.FromMilliseconds(10),
        CertScanInterval = certScan ?? TimeSpan.FromMilliseconds(20),
        CertWaitInterval = TimeSpan.FromMilliseconds(10),
        AnchorsPath = anchors,
        GameCrashed = crashed,
        Report = report,
    };

    private sealed class Sink(List<PatchStatus> list) : IProgress<PatchStatus>
    {
        public void Report(PatchStatus value) { lock (list) list.Add(value); }
    }

    private static async Task WaitFor(Func<bool> condition, int milliseconds = 5000)
    {
        for (int i = 0; i < milliseconds / 10 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition(), "timed out");
    }

    private static bool Has(List<PatchStatus> list, PatchStatus s) { lock (list) return list.Contains(s); }

    // ---- the table candidates -----------------------------------------------------------------------------------------------

    [Fact]
    public void PointerTableIsRejectedAndNeverCounted()
    {
        var table = KeyTableTests.MakeTable();
        for (int i = 0; i < 12; i++)
        {
            table[i * 40 + 36] = 0xf6;
            table[i * 40 + 37] = 0x7f;
        }
        Assert.False(KeyTable.Looks(table, true));
        Assert.True(KeyTable.LooksByNumbers(table));
        Assert.False(KeyTable.Plausible(table));
        var mem = new FakeMemory();
        var heap = new byte[8192];
        table.CopyTo(heap, 64);
        mem.Add(0x1000, heap);
        Assert.Empty(KeyTable.FindCandidates(mem, false, false, true, false));
        var rejected = Assert.Single(KeyTable.FindCandidates(mem, false, false, true, true));
        Assert.True(rejected.Rejected);
        Assert.False(rejected.Strict);
        Assert.Empty(KeyTable.FindAll(mem));
    }

    [Fact]
    public void NumbersOnlyTableWithSmallFlagsIsPlausible()
    {
        var table = KeyTableTests.MakeTable(byte37: 0);
        for (int i = 0; i < 12; i++)
            table[i * 40 + 36] = 9;   // not a key table by flags (all > 1) but plausible by size
        Assert.False(KeyTable.Looks(table, true));
        Assert.True(KeyTable.Plausible(table));
        var mem = new FakeMemory();
        mem.Add(0x1000, table.Concat(new byte[64]).ToArray());
        var c = Assert.Single(KeyTable.FindCandidates(mem, false, false, true, false));
        Assert.False(c.Strict);
        Assert.False(c.Rejected);
    }

    [Fact]
    public void MappedTablesAreCandidatesOnlyOnRequestAndNeverFileViews()
    {
        var mem = new FakeMemory();
        var noFile = new byte[4096];
        KeyTableTests.MakeTable(seed: 3).CopyTo(noFile, 16);
        mem.Add(0x10000, noFile, RegionKind.Mapped);
        var view = new byte[4096];
        KeyTableTests.MakeTable(seed: 4).CopyTo(view, 16);
        mem.Add(0x20000, view, RegionKind.Mapped, fileBacked: true);
        Assert.Empty(KeyTable.FindCandidates(mem, false, false, false, false));
        var one = Assert.Single(KeyTable.FindCandidates(mem, true, false, false, false));
        Assert.True(one.Mapped);
        Assert.False(one.FileBacked);
        Assert.Equal(0x10000L + 16, one.Address);
        Assert.Equal(2, KeyTable.FindCandidates(mem, true, true, false, false).Count);
    }

    // ---- Wine/Proton: the look-alike table in mapped memory is never written --------------------------------------------------

    [Fact]
    public async Task MappedTableIsLeftAloneAndThePrivateOneTakesTheKey()
    {
        var mem = new FakeMemory();
        var mapped = new byte[8192];
        var table = KeyTableTests.MakeTable(seed: 11);
        table.CopyTo(mapped, 128);
        var snapshot = mapped.ToArray();
        mem.Add(0x50000, mapped, RegionKind.Mapped);
        var heap = new byte[16384];
        mem.Add(0x1000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Fast());

        await Task.Delay(300);                                    // several scans with only the mapped look-alike around
        Assert.Equal(snapshot, mapped);
        lock (statuses) Assert.DoesNotContain(PatchStatus.Applied, statuses);

        var real = KeyTableTests.MakeTable(seed: 12);
        real.CopyTo(heap, 512);                                   // the real table is made when Log in is pressed
        await WaitFor(() => heap.AsSpan(512 + 7 * 40 + 4, 32).SequenceEqual(ServerKey));
        Assert.Equal(snapshot, mapped);
        cts.Cancel();
        await run;
    }

    // ---- certificate key mode --------------------------------------------------------------------------------------------------

    private static byte[] BuiltIn(int group) => KeyAnchorSearch.BuiltIn().KeyOf(group)!;

    [Fact]
    public async Task CertificateKeyModeWritesEveryCopyAtAnyAlignmentAndKeepsThem()
    {
        var heap = new byte[32768];
        int[] places = [101, 1003, 2050, 9001];
        int[] groups = [1, 5, 8, 12];
        for (int i = 0; i < places.Length; i++)
            BuiltIn(groups[i]).CopyTo(heap, places[i]);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var statuses = new List<PatchStatus>();
        var notes = new List<string>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Fast(AnchorsPath, report: n => { lock (notes) notes.Add(n); }));

        await WaitFor(() => Has(statuses, PatchStatus.Applied));
        foreach (var place in places)
            Assert.True(heap.AsSpan(place, 32).SequenceEqual(ServerKey), $"copy at {place}");
        Assert.True(File.Exists(AnchorsPath));   // the keys built into the launcher were saved
        lock (notes)
            Assert.Contains(notes, n => n.Contains("certificate key mode"));

        BuiltIn(5).CopyTo(heap, 1003);                           // the game puts its key back
        await WaitFor(() => heap.AsSpan(1003, 32).SequenceEqual(ServerKey));
        // the status is said just after the write, from the patcher's thread
        await WaitFor(() => Has(statuses, PatchStatus.Reapplied));
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task WithoutAnchorsPathNothingElseIsTried()
    {
        var heap = new byte[8192];
        BuiltIn(3).CopyTo(heap, 101);
        var snapshot = heap.ToArray();
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource(300);
        await KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Fast());
        Assert.Equal(snapshot, heap);
        Assert.Equal([PatchStatus.Waiting], statuses);
    }

    // ---- backup search ---------------------------------------------------------------------------------------------------------

    /// <summary>12 records of 48 bytes holding the built-in keys: the layout check fails (stride), the backup search finds it.</summary>
    private static byte[] OddTable()
    {
        var t = new byte[48 * 12];
        for (int g = 1; g <= 12; g++)
        {
            BitConverter.TryWriteBytes(t.AsSpan((g - 1) * 48), (uint)g);
            BuiltIn(g).CopyTo(t, (g - 1) * 48 + 4);
        }
        return t;
    }

    [Fact]
    public async Task BackupSearchWritesTheProvenRecordAfterTwoPassesAndKeepsIt()
    {
        var heap = new byte[16384];
        var table = OddTable();
        table.CopyTo(heap, 0x100);
        var mem = new FakeMemory();
        mem.Add(0x3000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Fast(AnchorsPath));

        await WaitFor(() => Has(statuses, PatchStatus.Applied));
        await WaitFor(() => heap.AsSpan(0x100 + 7 * 48 + 4, 32).SequenceEqual(ServerKey));

        BuiltIn(Group).CopyTo(heap, 0x100 + 7 * 48 + 4);         // the client restores its key
        await WaitFor(() => heap.AsSpan(0x100 + 7 * 48 + 4, 32).SequenceEqual(ServerKey));
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task BackupAndCertificateWritesTouchOnlyKeyBytes()
    {
        var heap = new byte[16384];
        var table = OddTable();
        table.CopyTo(heap, 0x100);
        var mem = new FakeMemory();
        mem.Add(0x3000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        // the certificate search that follows a backup write is stopped here by a very long interval after its first pass: it is run
        // once on the pass after the write, which is the original's order (backup record, then every other copy)
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Fast(AnchorsPath, certScan: TimeSpan.FromHours(1)));
        await WaitFor(() => Has(statuses, PatchStatus.Applied));
        await WaitFor(() => heap.AsSpan(0x100 + 7 * 48 + 4, 32).SequenceEqual(ServerKey));
        cts.Cancel();
        await run;
        // the record's number and the bytes around the key are the game's own
        Assert.True(heap.AsSpan(0x100 + 7 * 48, 4).SequenceEqual(table.AsSpan(7 * 48, 4)));
        Assert.True(heap.AsSpan(0x100 + 7 * 48 + 36, 12).SequenceEqual(table.AsSpan(7 * 48 + 36, 12)));
    }

    [Fact]
    public async Task ACrashRightAfterABackupWriteSwitchesTheBackupOff()
    {
        var heap = new byte[16384];
        OddTable().CopyTo(heap, 0x100);
        var mem = new FakeMemory();
        mem.Add(0x3000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Fast(AnchorsPath, crashed: () => true, certScan: TimeSpan.FromHours(1)));
        await WaitFor(() => Has(statuses, PatchStatus.Applied));
        cts.Cancel();
        await run;
        Assert.Contains("0xC0000005", File.ReadAllText(AnchorsPath + ".off"));

        // the next run leaves the memory alone
        var fresh = new byte[16384];
        OddTable().CopyTo(fresh, 0x100);
        var snapshot = fresh.ToArray();
        var mem2 = new FakeMemory();
        mem2.Add(0x3000_0000, fresh);
        using var cts2 = new CancellationTokenSource(300);
        await KeyPatcher.RunAsync(mem2, Group, ServerKey, new Sink([]), cts2.Token, Fast(AnchorsPath));
        Assert.Equal(snapshot, fresh);
    }

    [Fact]
    public async Task AClosedGameWithoutAnAccessViolationLeavesTheBackupOn()
    {
        var heap = new byte[16384];
        OddTable().CopyTo(heap, 0x100);
        var mem = new FakeMemory();
        mem.Add(0x3000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Fast(AnchorsPath, crashed: () => false, certScan: TimeSpan.FromHours(1)));
        await WaitFor(() => Has(statuses, PatchStatus.Applied));
        cts.Cancel();
        await run;
        Assert.False(File.Exists(AnchorsPath + ".off"));
    }

    // ---- remembered keys -------------------------------------------------------------------------------------------------------

    [Fact]
    public void BuiltInKeysAreTheTwelveShippedOnesAndMergeOnlyFillsGaps()
    {
        var builtIn = KeyAnchorSearch.BuiltIn();
        Assert.Equal(12, builtIn.Known);
        Assert.Equal("9b0671c815dff513bfd4a2b26ae1f84ec9106841b2fb620db65f6ade7c21ad06", Convert.ToHexStringLower(builtIn.KeyOf(1)!));
        Assert.Equal("769c824a1dadd19aeefa420414d1732daf44537f98aa229fc5477bca55f9d59a", Convert.ToHexStringLower(builtIn.KeyOf(12)!));

        var mine = new KeyAnchorSearch();
        mine.Learn(KeyTableTests.MakeTable(), ServerKey);
        var own3 = mine.KeyOf(3)!.ToArray();
        Assert.Equal(0, mine.Merge(builtIn));   // all known already
        var partial = new KeyAnchorSearch();
        Assert.Equal(12, partial.Merge(builtIn));
        Assert.Equal(0, partial.Merge(null));
        Assert.Equal(own3, mine.KeyOf(3));
    }

    // ---- keyscan.txt -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void KeyScanReportNamesNoKeyBytesAndWriterFallsBackToTheNextFolder()
    {
        var heap = new byte[8192];
        var table = KeyTableTests.MakeTable(seed: 5);
        table.CopyTo(heap, 64);
        var mem = new FakeMemory();
        mem.Add(0x1000, heap);
        var report = KeyScan.Report(mem);
        Assert.Contains("Memory regions listed: 1", report);
        Assert.Contains("1:1/0/0/0", report);   // record 1 flags
        Assert.Contains("full-check", report);
        for (int g = 0; g < 12; g++)
            Assert.DoesNotContain(Convert.ToHexString(table.AsSpan(g * 40 + 4, 32)), report, StringComparison.OrdinalIgnoreCase);

        var blocked = Path.Combine(_dir, "blocked");
        File.WriteAllText(blocked, "a file, not a folder");
        var good = Path.Combine(_dir, "logs");
        var writer = new KeyScanWriter([blocked, good], mem, "Launcher: test");
        writer.Write("no table yet");
        var text = File.ReadAllText(Path.Combine(good, "keyscan.txt"));
        Assert.Contains("no table yet", text);
        Assert.Contains("Launcher: test", text);
        Assert.Equal(Path.Combine(good, "keyscan.txt"), writer.LastPath);
    }
}
