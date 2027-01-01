using System.Runtime.InteropServices;
using System.Text;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Keys;

public enum PatchStatus
{
    /// <summary>The client has not built its key table yet (it does when the player logs in).</summary>
    Waiting,
    Applied,
    /// <summary>The client restored its table and the key was written again.</summary>
    Reapplied,
    /// <summary>More than one table found; nothing is written until there is exactly one.</summary>
    Several,
    /// <summary>A table was found but the write did not stick; trying again.</summary>
    Retry,
    /// <summary>The scan itself failed (process memory unreadable); trying again.</summary>
    Error,
    /// <summary>Still no table after a minute: the player is asked once more to press Log in.</summary>
    Late,
}

public sealed class KeyPatcherOptions
{
    // The full-check table appears when the player presses Login, not at a fixed time after the start, so the search waits for it: a
    // scan every ScanInterval, every SlowScanInterval after SlowAfter (a player who sits at the login screen for a long time). Once
    // the table is patched only its own 480 bytes are read, every GuardInterval, to put the key back if the game resets it.
    public TimeSpan ScanInterval { get; init; } = TimeSpan.FromMilliseconds(3000);
    public TimeSpan SlowScanInterval { get; init; } = TimeSpan.FromMilliseconds(10000);
    public TimeSpan SlowAfter { get; init; } = TimeSpan.FromSeconds(300);
    public TimeSpan GuardInterval { get; init; } = TimeSpan.FromMilliseconds(3000);

    /// <summary>Pause after a key was written again, and the guard pause for a table in mapped memory or one with certificate copies.</summary>
    public TimeSpan RewriteInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Pause after a failed search, several tables, or a write that did not stick.</summary>
    public TimeSpan ErrorInterval { get; init; } = TimeSpan.FromMilliseconds(2000);

    /// <summary>Certificate key mode: how often the written copies are re-read, and how often the whole memory is scanned again.</summary>
    public TimeSpan CertCheckInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan CertScanInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The full scan is run every <see cref="CertScanInterval"/> only this long after the last new copy was written (certificate key mode started, Log in, a realm change).</summary>
    public TimeSpan CertFastDuration { get; init; } = TimeSpan.FromSeconds(180);

    /// <summary>After <see cref="CertFastDuration"/> the full scan runs this often, on 2 threads, so a player in the game does not see a busy CPU.</summary>
    public TimeSpan CertSlowScanInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The local ports of the game's TCP connections (<see cref="Game.GameConnections.For"/>), read at most every
    /// <see cref="ConnectionCheckInterval"/>. A port not seen before means the game opened a connection (Log in, a realm change, a reconnect):
    /// the fast full scans run again for <see cref="CertFastDuration"/>. While they can be read, the slow full scans (every 10 s) do not run: a player in the world opens no new connection, so the game's whole memory is no
    /// longer read over and over for the whole session (30 Nov 2026). Null, or a reader that returns null: the clock as before.
    /// </summary>
    public Func<IReadOnlySet<int>?>? Connections { get; init; }

    public TimeSpan ConnectionCheckInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The connections are read this often inside the fast window instead (Log in, character list, realm join come seconds apart; the
    /// table is a cheap system call, no game memory is read).
    /// </summary>
    public TimeSpan ConnectionFastCheckInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The burst: this long after the first write, a write of new copies, or a new connection of the game, the copies are searched as
    /// fast as the search allows: the regions copies were found in before every <see cref="CertBurstCheckInterval"/>, the whole game
    /// back to back (<see cref="CertBurstScanInterval"/>). The game makes new copies when it connects and checks the server's
    /// signature with one within about a second; a full scan every 2 s missed that on about 3 logins in 4 (a player, 8 Dec 2026,
    /// disconnect 24 right after the world server accepted the login). Never longer than <see cref="CertFastDuration"/>.
    /// </summary>
    public TimeSpan CertBurstDuration { get; init; } = TimeSpan.FromSeconds(20);

    public TimeSpan CertBurstCheckInterval { get; init; } = TimeSpan.FromMilliseconds(50);

    public TimeSpan CertBurstScanInterval { get; init; } = TimeSpan.Zero;

    /// <summary>Pause between scans before the first write in certificate key mode: the copies appear when the player presses Log in.</summary>
    public TimeSpan CertWaitInterval { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>The backup search starts after this many empty full-check passes, and needs the same record in two passes in a row.</summary>
    public int BackupAfterScans { get; init; } = 2;

    /// <summary>A game that crashes (access violation) within this time of a backup write switches the backup off.</summary>
    public TimeSpan BackupCrashWindow { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Full path of key-anchors.txt: the game's own region keys, remembered every time the full check finds the table (see
    /// <see cref="KeyAnchorSearch"/>). Null switches the backup search and certificate key mode off.
    /// </summary>
    public string? AnchorsPath { get; init; }

    /// <summary>Other key-anchors.txt files (the repack's, the launcher's root) that fill in groups the first file lacks; the folder of the launcher and the keys built into it follow.</summary>
    public IReadOnlyList<string> AnchorFiles { get; init; } = [];

    /// <summary>True when the game ended with an access violation (0xC0000005), the crash a wrong key write causes. Asked once when the patcher stops.</summary>
    public Func<bool>? GameCrashed { get; init; }

    /// <summary>Notes for keyscan.txt (no key bytes), see <see cref="KeyScanWriter"/>.</summary>
    public Action<string>? Report { get; init; }
}

/// <summary>
/// Keeps the server's login key in the game's key table for as long as the game runs (the 0.1.36 original: hybrid of 0.1.25 and 0.1.26.x).
/// <para>
/// 0.1.26 to 0.1.26.2 wrote the key into every table-like block they found, including a numbers-only block (flag bytes 9/0) that is not
/// the key table; the game died about 20 s later with ACCESS_VIOLATION. 0.1.25 wrote one table only. This loop does what 0.1.25 did: only
/// a table that passes the full check (private memory) is ever written, exactly one of them, then it only keeps that one table
/// patched. Nothing numbers-only, nothing in mapped memory: under Wine/Proton a look-alike table sits in Wow.exe's own shared mapping, and
/// writing it makes the game's watchdog (Wow_loader.dll) crash the game about 30 s later, even when the bytes are put back.
/// </para>
/// <para>
/// Backup (<see cref="KeyAnchorSearch"/>): every time the full check finds the table, the game's own region keys in it are remembered.
/// When a new client build changes the table so that the full check finds nothing, the backup search looks for those remembered keys
/// and writes the key only into the one record it can prove. A client that works never reaches the backup. If the game crashes with an
/// access violation soon after a backup write, key-anchors.txt.off is written and the backup stays off until that file is deleted.
/// </para>
/// Certificate key mode (<see cref="CertKeys"/>): when there is no table and no key block, every copy of the 12 known keys in private
/// read/write memory becomes the server key (clients from 70425 keep them in certificates, unaligned). It is also used when the backup
/// search finds several blocks or fails, and next to a backup write: the certificate copies are searched every 2 s after it and, once
/// one is written, certificate key mode keeps every copy.
/// </summary>
public static class KeyPatcher
{
    /// <summary>Runs on its own thread until <paramref name="cancel"/> is cancelled (the game closed or the launcher ends).</summary>
    public static async Task RunAsync(IProcessMemory memory, int group, byte[] key, IProgress<PatchStatus> progress,
        CancellationToken cancel, KeyPatcherOptions? options = null)
    {
        if (group is < 1 or > KeyTable.Entries)
            throw new ArgumentOutOfRangeException(nameof(group));
        if (key.Length != KeyTable.KeyLength)
            throw new ArgumentException("The key must be 32 bytes.", nameof(key));
        var session = new Session(memory, group, key, progress, cancel, options ?? new KeyPatcherOptions());
        await Task.Run(session.Run, CancellationToken.None);
    }

    private sealed class Session(IProcessMemory memory, int group, byte[] key, IProgress<PatchStatus> progress, CancellationToken cancel, KeyPatcherOptions options)
    {
        private PatchStatus? _last;
        private readonly Action<string> _report = options.Report ?? (_ => { });

        // reading another process' memory can fail while the game closes; the scans run in parallel, which wraps what they throw
        private static bool IsMemoryError(Exception e) => e is IOException or UnauthorizedAccessException or AggregateException or ObjectDisposedException;
        private KeyAnchorSearch? _anchors;
        private string _info = "";

        // the game's connections (options.Connections): the ports seen so far, when they were last read, and when a new one appeared
        private HashSet<int>? _ports;
        private DateTime _portsReadAt = DateTime.MinValue;
        private DateTime _connectedAt = DateTime.MinValue;
        private bool _watching, _watchSaid, _connectionSeen;
        // the launcher log says when new connections open the fast scans and when they end, and how many came in between: a game that
        // kept opening connections would keep the fast scans going, and the log is where a player's report can show it
        private bool _fastSaid;
        private int _newInWindow;
        // the burst (options.CertBurstDuration) starts at the first write, at a write of new copies by a search, and at a new connection;
        // a copy the game only put back (Check) does not start one, so a game that keeps resetting its copies cannot keep it going
        private DateTime _burstFrom = DateTime.MinValue;
        private int _burstReports;

        /// <summary>
        /// Reads the game's connections (at most every ConnectionCheckInterval) and remembers when a new one appeared. True while the
        /// connections can be read and the game has one: the slow full scans are then left out.
        /// </summary>
        private bool WatchConnections(bool quick = false)
        {
            if (options.Connections is null)
                return false;
            var now = DateTime.UtcNow;
            if (now - _portsReadAt < (quick ? options.ConnectionFastCheckInterval : options.ConnectionCheckInterval))
                return _watching;
            _portsReadAt = now;
            IReadOnlySet<int>? ports;
            try
            {
                ports = options.Connections();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ExternalException or DllNotFoundException or EntryPointNotFoundException)
            {
                ports = null;
            }
            if (ports is null)
            {
                if (_watching || !_watchSaid)
                    Report("the game's connections cannot be read: the full scans keep their clock");
                _watchSaid = true;
                _watching = false;
                return false;
            }
            if (_ports is not null && ports.Any(p => !_ports.Contains(p)))
            {
                if (!_fastSaid)
                {
                    Report(FormattableString.Invariant($"the game opened a new connection: back-to-back scans for {options.CertBurstDuration.TotalSeconds:0} s,")
                        + FormattableString.Invariant($" then full scans every {options.CertScanInterval.TotalSeconds:0.#} s until none is new for {options.CertFastDuration.TotalSeconds:0} s"));
                    _fastSaid = true;
                    _newInWindow = 0;
                }
                _newInWindow++;
                _connectedAt = now;
            }
            else if (_fastSaid && now - _connectedAt >= options.CertFastDuration)
            {
                Report(FormattableString.Invariant(
                    $"no new connection for {options.CertFastDuration.TotalSeconds:0} s ({_newInWindow} new before that): the fast full scans end"));
                _fastSaid = false;
            }
            _ports = [.. ports];
            // no connection at all: the game has none yet, or its sockets are held elsewhere (a Wine build that keeps them in
            // wineserver); either way nothing proves the scans can wait, so they keep their clock until one is seen
            _watching = ports.Count > 0;
            if (_watching && !_connectionSeen)
            {
                Report("the full scans run after the game opens a connection (Log in, realm change, reconnect), not on a clock");
                _connectionSeen = true;
            }
            _watchSaid = true;
            return _watching;
        }

        /// <summary>The later of <paramref name="at"/> and the last new connection.</summary>
        private DateTime OrConnected(DateTime at) => at > _connectedAt ? at : _connectedAt;

        /// <summary>Inside the burst: a short while after the first write, a write of new copies or a new connection, and inside the fast window.</summary>
        private bool InBurst(DateTime fastFrom)
        {
            var now = DateTime.UtcNow;
            return now - OrConnected(fastFrom) < options.CertFastDuration && now - OrConnected(_burstFrom) < options.CertBurstDuration;
        }

        /// <summary>keyscan.txt: how long after the game's newest connection (or the write before) new copies were written, the first 10 times.</summary>
        private void ReportBurstWrite(string how, CertKeys certs)
        {
            if (_burstReports >= 10)
                return;
            _burstReports++;
            var from = OrConnected(_burstFrom);
            Report(FormattableString.Invariant($"new copies written by the {how} {(DateTime.UtcNow - from).TotalMilliseconds:0} ms after ")
                + (_connectedAt >= _burstFrom ? "the game's newest connection" : "the write before") + "; " + certs.Summary());
        }

        private void Status(PatchStatus status)
        {
            // the same "waiting" or "retry" is said once; a key written again is said every time
            if (status is PatchStatus.Applied or PatchStatus.Reapplied || status != _last)
                progress.Report(status);
            _last = status;
        }

        private void Report(string note) => _report(_info.Length == 0 ? note : note + Environment.NewLine + "  " + _info);

        /// <summary>True when cancelled during the pause.</summary>
        private bool Pause(TimeSpan time) => cancel.WaitHandle.WaitOne(time);

        private static bool OffNamesCrash(string? offPath)
        {
            try
            {
                return offPath is not null && File.Exists(offPath) && File.ReadAllText(offPath).Contains("0xC0000005", StringComparison.Ordinal);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        // Remembered keys: key-anchors.txt first, then the other files named in the options, the one next to the launcher, then the copy
        // built in. A launcher started alone (no repack folder) used to run the backup searches with no keys at all.
        private void LoadAnchors()
        {
            var path = options.AnchorsPath!;
            _anchors = KeyAnchorSearch.Load(path);
            int added = 0;
            var from = new StringBuilder();
            from.Append(_anchors.Known).Append(" from ").Append(File.Exists(path) ? path : path + " (missing)");
            var launcherDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var other in options.AnchorFiles.Append(Path.Combine(launcherDir, KeyAnchorSearch.FileName)))
            {
                if (_anchors.Known >= KeyAnchorSearch.Groups)
                    break;
                try
                {
                    if (!File.Exists(other) || string.Equals(Path.GetFullPath(other), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                        continue;
                    int n = _anchors.Merge(KeyAnchorSearch.Load(other));
                    if (n > 0)
                    {
                        added += n;
                        from.Append(", ").Append(n).Append(" from ").Append(other);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                }
            }
            if (_anchors.Known < KeyAnchorSearch.Groups)
            {
                int n = _anchors.Merge(KeyAnchorSearch.BuiltIn());
                if (n > 0)
                {
                    added += n;
                    from.Append(", ").Append(n).Append(" built into the launcher");
                }
            }
            if (added > 0)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
                if (!_anchors.Save(path))
                    from.Append(" (could not save to config)");
            }
            _info = $"remembered keys loaded: {_anchors.Known} of {KeyAnchorSearch.Groups} ({from}); our region group {group}"
                + (_anchors.KeyOf(group) is not null ? ", its key known" : ", its key NOT known") + "; launcher folder " + launcherDir;
        }

        private void Learn(long table)
        {
            if (_anchors is null || KeyTable.ReadTable(memory, table) is not { } bytes)
                return;
            if (_anchors.Learn(bytes, key) && !_anchors.Save(options.AnchorsPath!))
                Report("could not save " + Path.GetFileName(options.AnchorsPath));
        }

        public void Run()
        {
            if (options.AnchorsPath is not null)
                LoadAnchors();
            var offPath = options.AnchorsPath is null ? null : options.AnchorsPath + ".off";
            // an .off file from before 0.1.32 was also written after a normal close or an out-of-memory crash: only one that names the
            // access violation (0xC0000005) keeps the backup off
            bool backupOff = _anchors is null || OffNamesCrash(offPath);
            if (_anchors is not null && backupOff)
                Report($"the backup key search is off ({Path.GetFileName(offPath)} exists)");

            AnchorTable? backupTable = null, backupPending = null;
            var backupWrittenAt = DateTime.MinValue;
            bool backupSaid = false, backupSeveralSaid = false, certSaid = false, certActive = false, backupFindOff = false;
            CertKeys? certs = null;
            var certFull = DateTime.MinValue;
            var certNewAt = DateTime.MinValue;   // the last time certificate key mode started or wrote a new copy
            var tableScanAt = DateTime.MinValue;
            int emptyPasses = 0;
            var start = DateTime.UtcNow;
            int nextReport = 20;
            long table = 0;
            bool have = false, waitSaid = false, lateSaid = false, severalSaid = false;
            int waits = 0;

            while (!cancel.IsCancellationRequested)
            {
                // certificate key mode: the copies written are re-read 4 times a second (the game may put its key back). The full
                // scan that catches the new copies a new connection brings runs every 2 s only for CertFastDuration after the last
                // new copy was written (the login, a realm change), then every 10 s on 2 threads: 0.1.36 scanned every 2 s on all
                // cores for the whole session, which players saw as high CPU while playing.
                if (have && certActive)
                {
                    try
                    {
                        // a copy written again is said at once, before a full scan that can take a while on a big process
                        if (certs!.Check())
                        {
                            backupWrittenAt = certNewAt = DateTime.UtcNow;
                            Status(PatchStatus.Reapplied);
                        }
                        // a new connection of the game opens the fast scans again; while its connections are read, no slow scans.
                        // Inside the fast window the connections are read every 100 ms, so a new one starts the burst at once.
                        bool watching = WatchConnections(quick: DateTime.UtcNow - OrConnected(certNewAt) < options.CertFastDuration);
                        bool fast = DateTime.UtcNow - OrConnected(certNewAt) < options.CertFastDuration;
                        bool burst = InBurst(certNewAt);
                        // the burst: the regions earlier copies were in, many times a second (the game uses a new copy within a second)
                        if (burst && certs.HotPass())
                        {
                            ReportBurstWrite("quick search", certs);
                            backupWrittenAt = certNewAt = _burstFrom = DateTime.UtcNow;
                            Status(PatchStatus.Reapplied);
                        }
                        var fullEvery = burst ? options.CertBurstScanInterval : fast ? options.CertScanInterval : options.CertSlowScanInterval;
                        if ((fast || !watching) && DateTime.UtcNow - certFull >= fullEvery)
                        {
                            certFull = DateTime.UtcNow;
                            if (certs.Pass(light: !fast))
                            {
                                if (burst && certs.NewInLastPass > 0)
                                    ReportBurstWrite("full scan", certs);
                                backupWrittenAt = certNewAt = DateTime.UtcNow;
                                if (certs.NewInLastPass > 0)
                                    _burstFrom = certNewAt;
                                Status(PatchStatus.Reapplied);
                            }
                        }
                        Pause(burst ? options.CertBurstCheckInterval : options.CertCheckInterval);
                    }
                    catch (Exception e) when (IsMemoryError(e))
                    {
                        Report("the certificate key check failed: " + e.GetType().Name + ": " + e.Message);
                        Pause(options.CertCheckInterval);
                    }
                    continue;
                }
                if (have && backupTable is not null)
                {
                    // the backup record alone is not always enough: a client that also holds the keys in certificates checks those
                    // copies and ends the login with disconnect 24 (ForeverLauncher's notes). So after a backup write the certificate
                    // search runs every 2 s too, and once it writes a copy the certificate key mode takes over (it keeps every copy,
                    // the backup record included, since that now holds the server key).
                    // fast for CertFastDuration after the backup write, then every CertSlowScanInterval on 2 threads
                    bool backupWatching = WatchConnections();
                    bool certFast = DateTime.UtcNow - OrConnected(backupWrittenAt) < options.CertFastDuration;
                    if (certs is not null && (certFast || !backupWatching)
                        && DateTime.UtcNow - certFull >= (certFast ? options.CertScanInterval : options.CertSlowScanInterval))
                    {
                        certFull = DateTime.UtcNow;
                        bool certWrote = false;
                        try
                        {
                            certWrote = certs.Pass(light: !certFast);
                        }
                        catch (Exception e) when (IsMemoryError(e))
                        {
                            Report("the certificate key search after the backup write failed: " + e.GetType().Name + ": " + e.Message);
                            certs = null;
                        }
                        if (certWrote)
                        {
                            certActive = true;
                            backupTable = null;
                            backupWrittenAt = certNewAt = _burstFrom = DateTime.UtcNow;
                            Status(PatchStatus.Reapplied);
                            Report("the game also holds the keys outside the backup record: certificate key mode added; " + certs!.Summary());
                            continue;
                        }
                    }
                    var backupState = _anchors!.State(memory, backupTable, group, key);
                    if (backupState == TableState.Patched)
                    {
                        Pause(certs is not null ? options.RewriteInterval : options.GuardInterval);
                        continue;
                    }
                    if (backupState == TableState.Original)
                    {
                        if (KeyTable.WriteKey(memory, backupTable.Slot, key))
                            Status(PatchStatus.Reapplied);
                        Pause(options.RewriteInterval);
                        continue;
                    }
                    have = false;
                    backupTable = null;
                }
                if (have)
                {
                    var state = KeyTable.State(memory, table, group, key);
                    if (state == TableState.Patched)
                    {
                        Pause(options.GuardInterval);
                        continue;
                    }
                    if (state == TableState.Original)
                    {
                        if (KeyTable.Write(memory, table, group, key))
                            Status(PatchStatus.Reapplied);
                        Pause(options.RewriteInterval);
                        continue;
                    }
                    have = false;   // freed: the game made another table, found by the next pass
                }

                var found = new List<long>();
                // in certificate key mode the table search runs only every 2 s, so the certificate search stays fast
                bool tableScan = certs is null || DateTime.UtcNow - tableScanAt >= options.CertScanInterval;
                if (tableScan)
                    tableScanAt = DateTime.UtcNow;
                if (tableScan)
                {
                    try
                    {
                        // private memory only (see the class comment): the key goes into the table the game builds when Log in is pressed
                        foreach (var c in KeyTable.FindCandidates(memory, false, false, false, false))
                            if (c.Strict && !c.FileBacked && !c.Rejected && !c.Mapped)
                                found.Add(c.Address);
                    }
                    catch (Exception e) when (IsMemoryError(e))
                    {
                        if (waits++ == 0)
                            Report("the key search failed once, it keeps trying: " + e.GetType().Name + ": " + e.Message);
                        Status(PatchStatus.Error);
                        Pause(options.ErrorInterval);
                        continue;
                    }
                }

                if (found.Count == 1)
                {
                    emptyPasses = 0;
                    backupPending = null;
                    // remember the game's own keys of this table for the backup search, before ours goes in
                    if (_anchors is not null && KeyTable.State(memory, found[0], group, key) == TableState.Original)
                        Learn(found[0]);
                    if (KeyTable.Write(memory, found[0], group, key))
                    {
                        table = found[0];
                        have = true;
                        Status(PatchStatus.Applied);
                    }
                    else
                    {
                        Status(PatchStatus.Retry);
                        Pause(options.ErrorInterval);
                    }
                }
                else if (found.Count > 1)
                {
                    Status(PatchStatus.Several);
                    if (!severalSaid)
                    {
                        Report("more than one full-check table, nothing is written until there is one");
                        severalSaid = true;
                    }
                    Pause(options.ErrorInterval);
                }
                else
                {
                    emptyPasses++;
                    if (!backupOff && emptyPasses > options.BackupAfterScans)
                    {
                        AnchorSearchResult? br = null;
                        if (certs is null && !backupFindOff)
                        {
                            try
                            {
                                br = _anchors!.Find(memory, group, key);
                            }
                            catch (Exception e) when (IsMemoryError(e))
                            {
                                Report("the backup key search failed, certificate key mode instead: " + e.GetType().Name + ": " + e.Message);
                                backupFindOff = true;
                            }
                        }
                        if (br is { Tables.Count: 1 })
                        {
                            var t = br.Tables[0];
                            if (backupPending is not null && backupPending.Slot == t.Slot && backupPending.Stride == t.Stride)
                            {
                                if (t.AlreadyOurs || KeyTable.WriteKey(memory, t.Slot, key))
                                {
                                    backupTable = t;
                                    have = true;
                                    backupWrittenAt = DateTime.UtcNow;
                                    backupPending = null;
                                    certs ??= new CertKeys(memory, _anchors!, key);
                                    certFull = DateTime.MinValue;   // the certificate search runs on the next pass
                                    Status(PatchStatus.Applied);
                                    Report("the normal key search found no table; the key was written with the backup search: " + t + "; " + br.Summary());
                                    continue;
                                }
                                Status(PatchStatus.Retry);
                            }
                            else
                            {
                                backupPending = t;   // write only when the next pass sees the same record
                            }
                        }
                        else
                        {
                            // No table and no single evenly spaced block (none, several, or the backup search failed): from client 70425
                            // the keys sit in certificates, loose and unaligned (CertKeys, from ForeverLauncher). Every copy of every
                            // known key becomes the server key. Several blocks used to mean waiting forever with nothing written.
                            backupPending = null;
                            if (br is { Tables.Count: > 1 } && !backupSeveralSaid)
                            {
                                Report("backup search: more than one table, certificate key mode instead; " + br.Summary());
                                backupSeveralSaid = true;
                            }
                            if (certs is null)
                            {
                                certs = new CertKeys(memory, _anchors!, key);
                                Report($"no key table and no key block: certificate key mode (every copy of the {certs.KnownKeys} known keys)");
                            }
                            bool wrote = false;
                            try
                            {
                                wrote = certs.Pass();
                            }
                            catch (Exception e) when (IsMemoryError(e))
                            {
                                Report("the certificate key search failed: " + e.GetType().Name + ": " + e.Message);
                                backupOff = true;
                            }
                            if (wrote || (certs.Ours > 0 && certs.Originals == 0))
                            {
                                certActive = true;
                                have = true;
                                certNewAt = _burstFrom = DateTime.UtcNow;
                                certFull = DateTime.UtcNow;   // the pass that wrote (or found) the copies was the full scan
                                if (wrote)
                                    backupWrittenAt = DateTime.UtcNow;
                                Status(PatchStatus.Applied);
                                Report("the key was written with the certificate key mode; " + certs.Summary());
                                continue;
                            }
                            if (!certSaid && (int)(DateTime.UtcNow - start).TotalSeconds >= 20)
                            {
                                Report(certs.Summary() + (br is not null && !backupSaid ? "; " + br.Summary() : ""));
                                certSaid = true;
                                backupSaid = true;
                            }
                        }
                    }
                    if (!waitSaid)
                    {
                        Status(PatchStatus.Waiting);
                        waitSaid = true;
                    }
                    waits++;
                    int secs = (int)(DateTime.UtcNow - start).TotalSeconds;
                    if (nextReport <= secs)
                    {
                        Report($"no full-check key table after {waits} scans, {secs} s");
                        nextReport = nextReport < 60 ? 60 : secs + 300;
                    }
                    if (secs >= 60 && !lateSaid)
                    {
                        Status(PatchStatus.Late);
                        lateSaid = true;
                    }
                    // certificate key mode before the first write: the copies appear when the player presses Login and must be
                    // written before the login goes on, so the search runs again almost at once
                    Pause(certs is not null ? options.CertWaitInterval
                        : DateTime.UtcNow - start < options.SlowAfter ? options.ScanInterval : options.SlowScanInterval);
                }
            }

            // the game crashed (access violation) right after a backup write: the backup may have hit the wrong record, so it stays off
            if (backupWrittenAt != DateTime.MinValue && offPath is not null && options.GameCrashed?.Invoke() == true
                && DateTime.UtcNow - backupWrittenAt < options.BackupCrashWindow)
            {
                try
                {
                    File.WriteAllText(offPath, $"The game crashed (0xC0000005) {(int)(DateTime.UtcNow - backupWrittenAt).TotalSeconds} s after the backup key search wrote the key ({DateTime.Now:yyyy-MM-dd HH:mm}). Delete this file to try the backup again.{Environment.NewLine}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
                Report("the game closed soon after a backup write; the backup search is now off");
            }
        }
    }
}
