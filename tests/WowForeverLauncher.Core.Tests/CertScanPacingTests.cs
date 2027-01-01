using WowForeverLauncher.Core.Keys;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Tests;

/// <summary>0.1.37: the full certificate-key search is fast only for a while after a new copy was written, then slow and on 2 threads.</summary>
public sealed class CertScanPacingTests : IDisposable
{
    private static readonly byte[] ServerKey = Convert.FromHexString("02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69");
    private const int Group = 8;
    private readonly string _dir = Directory.CreateTempSubdirectory("certpacing").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static byte[] BuiltIn(int group) => KeyAnchorSearch.BuiltIn().KeyOf(group)!;

    private KeyPatcherOptions Options(TimeSpan fastDuration, TimeSpan slowScan, Func<IReadOnlySet<int>?>? connections = null,
        Action<string>? report = null, TimeSpan? burst = null, TimeSpan? burstFullScan = null, TimeSpan? fastScan = null) => new()
    {
        Connections = connections,
        Report = report,
        ConnectionCheckInterval = TimeSpan.FromMilliseconds(10),
        ConnectionFastCheckInterval = TimeSpan.FromMilliseconds(10),
        CertBurstDuration = burst ?? TimeSpan.FromSeconds(20),
        CertBurstCheckInterval = TimeSpan.FromMilliseconds(10),
        CertBurstScanInterval = burstFullScan ?? TimeSpan.Zero,
        ScanInterval = TimeSpan.FromMilliseconds(10),
        GuardInterval = TimeSpan.FromMilliseconds(10),
        RewriteInterval = TimeSpan.FromMilliseconds(10),
        ErrorInterval = TimeSpan.FromMilliseconds(10),
        CertCheckInterval = TimeSpan.FromMilliseconds(10),
        CertScanInterval = fastScan ?? TimeSpan.FromMilliseconds(20),
        CertWaitInterval = TimeSpan.FromMilliseconds(10),
        CertFastDuration = fastDuration,
        CertSlowScanInterval = slowScan,
        AnchorsPath = Path.Combine(_dir, "key-anchors.txt"),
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

    [Fact]
    public void DefaultsAre180SecondsFastThenTenSeconds()
    {
        var options = new KeyPatcherOptions();
        Assert.Equal(TimeSpan.FromSeconds(2), options.CertScanInterval);
        Assert.Equal(TimeSpan.FromSeconds(180), options.CertFastDuration);
        Assert.Equal(TimeSpan.FromSeconds(10), options.CertSlowScanInterval);
        Assert.Equal(TimeSpan.FromMilliseconds(250), options.CertCheckInterval);
    }

    [Fact]
    public async Task AfterTheFastWindowANewCopyWaitsForTheSlowScanButWrittenCopiesAreStillKept()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        BuiltIn(5).CopyTo(heap, 1003);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Options(TimeSpan.Zero, TimeSpan.FromHours(1)));

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey) && heap.AsSpan(1003, 32).SequenceEqual(ServerKey));

        BuiltIn(3).CopyTo(heap, 9001);   // a new copy: only a full scan can find it, and the next one is an hour away
        BuiltIn(1).CopyTo(heap, 101);    // the game puts a written copy back: the cheap re-check still fixes it
        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        await Task.Delay(300);
        Assert.True(heap.AsSpan(9001, 32).SequenceEqual(BuiltIn(3)), "the slow scan must not have run yet");
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task InsideTheFastWindowANewCopyIsFoundQuickly()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Options(TimeSpan.FromHours(1), TimeSpan.FromHours(1)));

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        BuiltIn(3).CopyTo(heap, 9001);
        await WaitFor(() => heap.AsSpan(9001, 32).SequenceEqual(ServerKey));
        cts.Cancel();
        await run;
    }

    // a player, 0.1.40: the slow full scan every 10 s for the whole session, on top of the fast ones. While the game's connections can be
    // read, a full scan runs only in the fast window after a new copy or a new connection (Log in, realm change, reconnect).
    [Fact]
    public async Task WhileTheConnectionsAreReadNoSlowScanRunsAndANewConnectionOpensTheFastScansAgain()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var ports = new HashSet<int> { 50001 };
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var options = Options(TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(20), () => { lock (ports) return new HashSet<int>(ports); });
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, options);

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        await Task.Delay(600);   // past the fast window
        BuiltIn(3).CopyTo(heap, 9001);
        await Task.Delay(400);   // the clock alone would have scanned 20 times by now
        Assert.True(heap.AsSpan(9001, 32).SequenceEqual(BuiltIn(3)), "no full scan without a new connection");

        lock (ports) ports.Add(50002);   // Log in: a new connection
        await WaitFor(() => heap.AsSpan(9001, 32).SequenceEqual(ServerKey));
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task WhenTheConnectionsCannotBeReadTheFullScansKeepTheirClock()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token, Options(TimeSpan.Zero, TimeSpan.FromMilliseconds(20), () => null));

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        BuiltIn(3).CopyTo(heap, 9001);
        await WaitFor(() => heap.AsSpan(9001, 32).SequenceEqual(ServerKey));   // the slow scan on its clock
        cts.Cancel();
        await run;
    }

    // a Wine build may keep the sockets in wineserver: the game process then shows none, and nothing says the scans can wait
    [Fact]
    public async Task AGameWithNoConnectionSeenKeepsTheClock()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var statuses = new List<PatchStatus>();
        using var cts = new CancellationTokenSource();
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink(statuses), cts.Token,
            Options(TimeSpan.Zero, TimeSpan.FromMilliseconds(20), () => new HashSet<int>()));

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        BuiltIn(3).CopyTo(heap, 9001);
        await WaitFor(() => heap.AsSpan(9001, 32).SequenceEqual(ServerKey));
        cts.Cancel();
        await run;
    }

    // a player, 0.1.40.2: a busy CPU in the game. The log says when new connections open the fast scans and when they end, and how many
    // new ones came in between, so a game that keeps opening connections (and so keeps the fast scans going) shows in a player's log.
    [Fact]
    public async Task TheLogSaysWhenNewConnectionsOpenTheFastScansAndWhenTheyEnd()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var ports = new HashSet<int> { 50001 };
        var notes = new List<string>();
        using var cts = new CancellationTokenSource();
        var options = Options(TimeSpan.FromMilliseconds(300), TimeSpan.FromHours(1), () => { lock (ports) return new HashSet<int>(ports); },
            note => { lock (notes) notes.Add(note); });
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink([]), cts.Token, options);
        int Count(string text) { lock (notes) return notes.Count(n => n.Contains(text, StringComparison.Ordinal)); }

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        await Task.Delay(100);
        lock (ports) ports.Add(50002);
        await Task.Delay(50);
        lock (ports) ports.Add(50003);
        await WaitFor(() => Count("no new connection for") == 1);
        Assert.Equal(1, Count("the game opened a new connection"));   // once per window, not once per connection
        Assert.Equal(1, Count("(2 new before that)"));

        lock (ports) ports.Add(50004);   // a reconnect later: a new window, said again
        await WaitFor(() => Count("no new connection for") == 2);
        Assert.Equal(2, Count("the game opened a new connection"));
        Assert.Equal(1, Count("(1 new before that)"));
        cts.Cancel();
        await run;
    }

    [Fact]
    public void ConnectionsAreCheckedOnceASecondByDefault() => Assert.Equal(TimeSpan.FromSeconds(1), new KeyPatcherOptions().ConnectionCheckInterval);

    [Fact]
    public void LightPassFindsAndWritesTheSameCopiesAsTheFullPass()
    {
        var keys = KeyAnchorSearch.BuiltIn();
        var mem = new FakeMemory();
        var regions = new List<byte[]>();
        for (int r = 0; r < 6; r++)
        {
            var data = new byte[65536];
            BuiltIn(r + 1).CopyTo(data, 77 + r * 1000);
            regions.Add(data);
            mem.Add(0x1000_0000 + r * 0x10_0000L, data);
        }
        var certs = new CertKeys(mem, keys, ServerKey);
        Assert.True(certs.Pass(light: true));
        Assert.Equal(6, certs.Written);
        for (int r = 0; r < 6; r++)
            Assert.True(regions[r].AsSpan(77 + r * 1000, 32).SequenceEqual(ServerKey));
        Assert.False(certs.Pass());   // nothing left to write
        Assert.Equal(6, certs.Ours);
    }

    /// <summary>A region certificate's subject and key as the game holds it: ... CN=name ... Ed25519 key info, key.</summary>
    private static byte[] RegionCert(string name, byte[] key)
    {
        var cert = new List<byte> { 0x30, 0x82, 0x01, 0x00, 0x30, 0x81, 0xF0, 0xA0, 0x03, 0x02, 0x01, 0x02 };
        cert.AddRange(new byte[40]);   // serial, algorithm, issuer, validity: stand-ins
        cert.AddRange([0x30, (byte)(11 + name.Length), 0x31, (byte)(9 + name.Length), 0x30, (byte)(7 + name.Length), 0x06, 0x03, 0x55, 0x04, 0x03, 0x0C, (byte)name.Length]);
        cert.AddRange(System.Text.Encoding.ASCII.GetBytes(name));
        cert.AddRange([0x30, 0x2A, 0x30, 0x05, 0x06, 0x03, 0x2B, 0x65, 0x70, 0x03, 0x21, 0x00]);
        cert.AddRange(key);
        return [.. cert];
    }

    [Fact]
    public void NewRegionKeysAreLearnedFromTheGamesCertificatesAndEveryCopyIsWritten()
    {
        // client 70959: none of the known keys is in memory, the region certificates hold new ones (a player, 19 Nov)
        var keys = KeyAnchorSearch.BuiltIn();
        var newUs = Enumerable.Range(1, 32).Select(i => (byte)(i * 7)).ToArray();
        var newEu = Enumerable.Range(1, 32).Select(i => (byte)(i * 11 + 3)).ToArray();
        var data = new byte[65536];
        var us = RegionCert("us", newUs);
        var eu = RegionCert("eu", newEu);
        us.CopyTo(data, 101);
        eu.CopyTo(data, 5003);
        newUs.CopyTo(data, 20001);   // a loose copy outside a certificate
        var other = RegionCert("example.com", Enumerable.Repeat((byte)0x5A, 32).ToArray());
        other.CopyTo(data, 30001);   // some other Ed25519 certificate: never touched
        var mem = new FakeMemory();
        mem.Add(0x2000_0000, data);

        var certs = new CertKeys(mem, keys, ServerKey);
        Assert.True(certs.Pass());
        Assert.Equal(2, certs.Learned);
        Assert.Equal(3, certs.Written);
        Assert.True(data.AsSpan(101 + us.Length - 32, 32).SequenceEqual(ServerKey));
        Assert.True(data.AsSpan(5003 + eu.Length - 32, 32).SequenceEqual(ServerKey));
        Assert.True(data.AsSpan(20001, 32).SequenceEqual(ServerKey));
        Assert.True(data.AsSpan(30001 + other.Length - 32, 32).SequenceEqual(Enumerable.Repeat((byte)0x5A, 32).ToArray()));
        Assert.Contains("2 learned", certs.Summary());
        Assert.False(certs.Pass());
    }

    [Fact]
    public void TheServersOwnCertificateKeyIsNeverLearned()
    {
        var data = new byte[8192];
        RegionCert("us", ServerKey).CopyTo(data, 64);
        var mem = new FakeMemory();
        mem.Add(0x3000_0000, data);
        var certs = new CertKeys(mem, KeyAnchorSearch.BuiltIn(), ServerKey);
        Assert.False(certs.Pass());
        Assert.Equal(0, certs.Learned);
        Assert.Equal(1, certs.Ours);
    }

    [Fact]
    public void TheBurstDefaultsAre20SecondsOfBackToBackScans()
    {
        var options = new KeyPatcherOptions();
        Assert.Equal(TimeSpan.FromSeconds(20), options.CertBurstDuration);
        Assert.Equal(TimeSpan.FromMilliseconds(50), options.CertBurstCheckInterval);
        Assert.Equal(TimeSpan.Zero, options.CertBurstScanInterval);
        Assert.Equal(TimeSpan.FromMilliseconds(100), options.ConnectionFastCheckInterval);
        Assert.True(options.CertBurstDuration < options.CertFastDuration);
    }

    // a player, 8 Dec 2026: the world server accepted the login and the game left with disconnect 24 on about 3 logins in 4. The game
    // makes new copies when it connects and uses one within a second; the next full scan was up to 2 s away. In the burst the regions
    // earlier copies were in are searched many times a second, with no full scan needed.
    [Fact]
    public async Task InTheBurstANewCopyInARegionThatHeldOneIsWrittenWithoutAFullScan()
    {
        var heap = new byte[32768];
        var other = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        mem.Add(0x7100_0000, other);
        using var cts = new CancellationTokenSource();
        var notes = new List<string>();
        // full scans an hour apart, in the burst and after it: only the quick search can find the new copy
        var options = Options(TimeSpan.FromHours(1), TimeSpan.FromHours(1), report: note => { lock (notes) notes.Add(note); },
            burst: TimeSpan.FromHours(1), burstFullScan: TimeSpan.FromHours(1), fastScan: TimeSpan.FromHours(1));
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink([]), cts.Token, options);

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        BuiltIn(3).CopyTo(heap, 9001);    // a new copy where the game made one before
        BuiltIn(4).CopyTo(other, 2001);   // and one in a region that never held one
        await WaitFor(() => heap.AsSpan(9001, 32).SequenceEqual(ServerKey));
        await Task.Delay(200);
        Assert.True(other.AsSpan(2001, 32).SequenceEqual(BuiltIn(4)), "only the regions that held a copy are searched between full scans");
        lock (notes)
            Assert.Contains(notes, n => n.Contains("new copies written by the quick search", StringComparison.Ordinal));
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task AfterTheBurstTheQuickSearchStopsAndANewConnectionStartsItAgain()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var ports = new HashSet<int> { 50001 };
        using var cts = new CancellationTokenSource();
        var options = Options(TimeSpan.FromHours(1), TimeSpan.FromHours(1), () => { lock (ports) return new HashSet<int>(ports); },
            burst: TimeSpan.FromMilliseconds(200), burstFullScan: TimeSpan.FromHours(1), fastScan: TimeSpan.FromHours(1));
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink([]), cts.Token, options);

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        await Task.Delay(500);   // past the burst
        BuiltIn(3).CopyTo(heap, 9001);
        await Task.Delay(300);
        Assert.True(heap.AsSpan(9001, 32).SequenceEqual(BuiltIn(3)), "no quick search after the burst");

        lock (ports) ports.Add(50002);   // the realm join: a new connection starts the burst
        await WaitFor(() => heap.AsSpan(9001, 32).SequenceEqual(ServerKey));
        cts.Cancel();
        await run;
    }

    // the game putting its key back into a copy already written (the cheap re-check) is not new copies and starts no burst
    [Fact]
    public async Task AKeyThatTheGamePutsBackDoesNotKeepTheBurstGoing()
    {
        var heap = new byte[32768];
        BuiltIn(1).CopyTo(heap, 101);
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        using var cts = new CancellationTokenSource();
        var options = Options(TimeSpan.FromHours(1), TimeSpan.FromHours(1),
            burst: TimeSpan.FromMilliseconds(200), burstFullScan: TimeSpan.FromHours(1), fastScan: TimeSpan.FromHours(1));
        var run = KeyPatcher.RunAsync(mem, Group, ServerKey, new Sink([]), cts.Token, options);

        await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(100);
            BuiltIn(1).CopyTo(heap, 101);   // put back every 100 ms
            await WaitFor(() => heap.AsSpan(101, 32).SequenceEqual(ServerKey));
        }
        BuiltIn(3).CopyTo(heap, 9001);
        await Task.Delay(300);
        Assert.True(heap.AsSpan(9001, 32).SequenceEqual(BuiltIn(3)), "the burst ended 200 ms after the first write");
        cts.Cancel();
        await run;
    }

    [Fact]
    public void TheQuickSearchDoesNothingBeforeAnyCopyWasFound()
    {
        var heap = new byte[4096];
        var mem = new FakeMemory();
        mem.Add(0x7000_0000, heap);
        var certs = new CertKeys(mem, KeyAnchorSearch.BuiltIn(), ServerKey);
        Assert.False(certs.HotPass());
        Assert.Equal(0, certs.HotRegions);
        BuiltIn(2).CopyTo(heap, 77);
        Assert.True(certs.Pass());
        Assert.Equal(1, certs.HotRegions);
        BuiltIn(6).CopyTo(heap, 1201);
        Assert.True(certs.HotPass());
        Assert.True(heap.AsSpan(1201, 32).SequenceEqual(ServerKey));
        Assert.Equal(2, certs.Written);
    }
}
