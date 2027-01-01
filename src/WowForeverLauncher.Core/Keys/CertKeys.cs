using System.Buffers.Binary;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Keys;

/// <summary>
/// Certificate key mode: every copy of the game's 12 region keys becomes the server's key.
/// <para>
/// Taken from ForeverLauncher's Patcher.cs (MIT License, Copyright (c) 2026 defexnicolas) through the original launcher's CertKeys.cs.
/// Its notes (measured 2026-10-16): from client 70425 the 12 keys sit in self-signed X.509 Ed25519 certificates (CN us, eu, kr, tw, cn,
/// events, ptr, beta, dev, qa, bl, qacn), 1-3 copies each, plus loose copies, none of them 4-byte aligned. Writing only the copy of the
/// region group ends in LOG_DISCONNECT reason 24. The client does not check the certificate signatures, so every copy of every known
/// key is overwritten with the server key.
/// </para>
/// Used when the key table check finds no table: clients like a player's 70862 EU (2026-11-10) never show one. Only private read/write
/// memory is read and written, and a copy is written only while it still holds the original key.
/// </summary>
public sealed class CertKeys
{
    private const int Chunk = 4 * 1024 * 1024, Overlap = 256, KeyLength = KeyTable.KeyLength, LightThreads = 2;
    // the quick search (HotPass) runs up to 20 times a second: a region bigger than this is left to the full scans
    private const long HotRegionMax = 64L * 1024 * 1024;

    private readonly IProcessMemory _memory;
    private byte[][] _needles;   // 0..n-1 the game's keys, n the server's key
    private readonly byte[] _ours;
    private readonly HashSet<long> _copies = [];   // places that hold (or held) the server key
    // the regions (by base address) a copy was ever found in: a new connection's copies are made by the same code, so they mostly land
    // there again, and these few regions can be searched many times a second while a full scan of the whole game takes most of a second
    private readonly HashSet<long> _hotRegions = [];

    public CertKeys(IProcessMemory memory, KeyAnchorSearch keys, ReadOnlySpan<byte> serverKey)
    {
        _memory = memory;
        _ours = serverKey.ToArray();
        var needles = new List<byte[]>();
        for (int group = 1; group <= KeyAnchorSearch.Groups; group++)
            if (keys.KeyOf(group) is { } key)
                needles.Add(key);
        needles.Add(_ours);
        _needles = [.. needles];
    }

    /// <summary>Original copies seen, and copies of ours seen, in the last <see cref="Pass"/>.</summary>
    public int Originals { get; private set; }

    public int Ours { get; private set; }

    /// <summary>Copies written since the start.</summary>
    public int Written { get; private set; }

    public int Regions { get; private set; }

    public long Bytes { get; private set; }

    public double Seconds { get; private set; }

    public int KnownKeys => _needles.Length - 1;

    /// <summary>Copies written by the last <see cref="Pass"/> or <see cref="HotPass"/> at places never written before (new copies, not a key the game put back).</summary>
    public int NewInLastPass { get; private set; }

    /// <summary>Regions a copy was found in so far, searched by <see cref="HotPass"/>.</summary>
    public int HotRegions { get { lock (_hotRegions) return _hotRegions.Count; } }

    public int Copies => _copies.Count;

    /// <summary>
    /// Full scan; every original copy found is written. True when something was written. <paramref name="light"/>: 2 threads instead of
    /// all cores (the slow scans while the player is in the game), so the scan never fills the CPU.
    /// </summary>
    public bool Pass(bool light = false)
    {
        var started = DateTime.UtcNow;
        var learned = new HashSet<string>();
        var hits = Scan(light, learned, hotOnly: false);
        if (Learn(learned))
            hits = Scan(light, null, hotOnly: false);   // the keys just learned also sit loose, outside their certificates
        Seconds = (DateTime.UtcNow - started).TotalSeconds;
        int originals = 0, oursNow = 0, written = 0, fresh = 0;
        foreach (var (address, needle) in hits)
        {
            if (needle == _needles.Length - 1)
            {
                oursNow++;
                _copies.Add(address);
                continue;
            }
            originals++;
            bool isNew = !_copies.Contains(address);
            if (WriteOver(address, _needles[needle]))
            {
                written++;
                if (isNew)
                    fresh++;
            }
        }
        NewInLastPass = fresh;
        Originals = originals;
        Ours = oursNow;
        Written += written;
        return written > 0;
    }

    /// <summary>
    /// The full scan limited to the regions a copy was found in before (<see cref="HotRegions"/>): every original copy there is written.
    /// True when a new copy was written (a key the game put back into a copy written before is written again too, but is not new). Run often right after Log in or a new connection, when the game makes new copies and uses one
    /// within a second: a full scan every 2 s was often too late (a player, 8 Dec 2026: about 3 logins in 4 ended in disconnect 24).
    /// The counts of the last full scan (<see cref="Originals"/>, <see cref="Bytes"/>, ...) are left as they are.
    /// </summary>
    public bool HotPass()
    {
        lock (_hotRegions)
            if (_hotRegions.Count == 0)
                return false;
        int written = 0, fresh = 0;
        foreach (var (address, needle) in Scan(false, null, hotOnly: true))
        {
            if (needle == _needles.Length - 1)
            {
                _copies.Add(address);
                continue;
            }
            bool isNew = !_copies.Contains(address);
            if (WriteOver(address, _needles[needle]))
            {
                written++;
                if (isNew)
                    fresh++;
            }
        }
        Written += written;
        NewInLastPass = fresh;
        return fresh > 0;
    }

    /// <summary>Cheap: re-reads the places written before; one the game put its key back into is written again.</summary>
    public bool Check()
    {
        bool wrote = false;
        Span<byte> now = stackalloc byte[KeyLength];
        foreach (var address in _copies.ToArray())
        {
            if (_memory.Read(address, now) != KeyLength)
            {
                _copies.Remove(address);
                continue;
            }
            if (now.SequenceEqual(_ours))
                continue;
            int match = -1;
            for (int i = 0; i < _needles.Length - 1 && match < 0; i++)
                if (now.SequenceEqual(_needles[i]))
                    match = i;
            if (match < 0)
            {
                _copies.Remove(address);   // freed and used for something else
                continue;
            }
            if (WriteOver(address, _needles[match]))
                wrote = true;
        }
        return wrote;
    }

    /// <summary>Region keys that were not known before and were read from the game's own region certificates (a game update that changed them).</summary>
    public int Learned { get; private set; }

    public string Summary() =>
        $"certificate key mode: {KnownKeys} known keys{(Learned > 0 ? $" ({Learned} learned from the game's certificates)" : "")}, {Originals} original copies and {Ours} of ours in the last scan, {Written} written in all ({Bytes / (1024 * 1024)} MB in {Regions} regions, {Seconds:0.0} s; {HotRegions} regions held a copy)";

    // An Ed25519 public key in X.509: SEQUENCE { SEQUENCE { OID 1.3.101.112 } BIT STRING (33 bytes, 0 unused bits) } and the 32 key bytes.
    private static readonly byte[] Ed25519KeyInfo = [0x30, 0x2A, 0x30, 0x05, 0x06, 0x03, 0x2B, 0x65, 0x70, 0x03, 0x21, 0x00];
    // commonName (2.5.4.3) as it is written before its string
    private static readonly byte[] CommonNameOid = [0x06, 0x03, 0x55, 0x04, 0x03];
    private static readonly string[] RegionNames = ["us", "eu", "kr", "tw", "cn", "events", "ptr", "beta", "dev", "qa", "bl", "qacn"];
    // how far before its key the certificate's subject name is looked for (the validity dates and the names come first)
    private const int NameWindow = 160;

    /// <summary>
    /// The key of an Ed25519 key info at <paramref name="at"/> when the certificate it sits in names one of the 12 regions (CN us, eu, ...),
    /// else null. Client 70959 (17 Nov 2026) no longer holds the 12 keys the launcher knew, so certificate key mode found nothing to replace
    /// and every login ended at once with 1016 (a player); the keys are now read from the certificates themselves.
    /// </summary>
    internal static byte[]? RegionKeyAt(ReadOnlySpan<byte> buffer, int at)
    {
        int keyStart = at + Ed25519KeyInfo.Length;
        if (keyStart + KeyLength > buffer.Length)
            return null;
        int from = Math.Max(0, at - NameWindow);
        var before = buffer[from..at];
        for (int i = before.IndexOf(CommonNameOid); i >= 0;)
        {
            int str = i + CommonNameOid.Length;
            if (str + 2 <= before.Length && before[str] is 0x0C or 0x13 && before[str + 1] is var len && len is > 0 and <= 6 && str + 2 + len <= before.Length)
            {
                var name = System.Text.Encoding.ASCII.GetString(before.Slice(str + 2, len));
                if (Array.IndexOf(RegionNames, name) >= 0)
                    return buffer.Slice(keyStart, KeyLength).ToArray();
            }
            int next = before[(i + 1)..].IndexOf(CommonNameOid);
            i = next < 0 ? -1 : i + 1 + next;
        }
        return null;
    }

    /// <summary>Adds the learned keys that are new (not one of the known ones, not the server's) to the needles; true when there was one.</summary>
    private bool Learn(HashSet<string> learned)
    {
        var ours = Convert.ToHexString(_ours);
        var known = _needles.Select(Convert.ToHexString).ToHashSet();
        var fresh = learned.Where(k => k != ours && !known.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (fresh.Count == 0)
            return false;
        _needles = [.. _needles[..^1], .. fresh.Select(Convert.FromHexString), _ours];
        Learned += fresh.Count;
        return true;
    }

    /// <summary>The 32 bytes at the address are written only if they still are the original key.</summary>
    private bool WriteOver(long address, byte[] original)
    {
        Span<byte> now = stackalloc byte[KeyLength];
        if (_memory.Read(address, now) != KeyLength || !now.SequenceEqual(original))
            return false;
        if (!KeyTable.WriteKey(_memory, address, _ours))
            return false;
        _copies.Add(address);
        return true;
    }

    /// <summary>
    /// Every place in private read/write memory that holds one of the needles, at any alignment. The 4-byte windows of each needle at
    /// shifts 0-3 are looked up at the aligned positions only, which still finds a needle that starts anywhere.
    /// </summary>
    private List<(long Address, int Needle)> Scan(bool light, HashSet<string>? learned, bool hotOnly)
    {
        var probes = new Dictionary<uint, List<(int Needle, int Shift)>>();
        var filter = new bool[65536];
        for (int k = 0; k < _needles.Length; k++)
        {
            for (int shift = 0; shift < 4; shift++)
            {
                uint word = BinaryPrimitives.ReadUInt32LittleEndian(_needles[k].AsSpan(shift));
                if (!probes.TryGetValue(word, out var list))
                    probes[word] = list = [];
                list.Add((k, shift));
                filter[word & 0xFFFF] = true;
            }
        }

        HashSet<long>? hot = null;
        if (hotOnly)
            lock (_hotRegions)
                hot = [.. _hotRegions];
        var regions = _memory.Regions().Where(r => r.Kind == RegionKind.Private && r.Writable && (hot is null || (hot.Contains(r.Base) && r.Size <= HotRegionMax))).ToList();
        var hits = new List<(long Address, int Needle)>();
        long total = 0;
        var parallel = new ParallelOptions();
        if (light)
            parallel.MaxDegreeOfParallelism = LightThreads;
        Parallel.ForEach(regions, parallel, () => new byte[Chunk], (region, _, buffer) =>
        {
            long offset = 0, scanned = 0;
            while (offset < region.Size)
            {
                int take = (int)Math.Min(Chunk, region.Size - offset);
                int valid = _memory.Read(region.Base + offset, buffer.AsSpan(0, take));
                if (valid > 0)
                {
                    scanned += valid;
                    // a match that starts in the overlap is left to the next chunk, so each one is found once
                    int limit = take < Chunk ? valid : Chunk - Overlap;
                    if (learned is not null)
                    {
                        // the game's region certificates: their keys are learned (found twice in an overlap is fine: it is a set; the overlap
                        // is long enough that a certificate cut at a chunk start is whole in the chunk before)
                        var span = buffer.AsSpan(0, valid);
                        for (int at = span.IndexOf(Ed25519KeyInfo); at >= 0;)
                        {
                            if (RegionKeyAt(span, at) is { } key)
                                lock (learned)
                                    learned.Add(Convert.ToHexString(key));
                            int next = span[(at + 1)..].IndexOf(Ed25519KeyInfo);
                            at = next < 0 ? -1 : at + 1 + next;
                        }
                    }
                    for (int i = 0; i + 4 <= valid; i += 4)
                    {
                        if (!filter[buffer[i] | buffer[i + 1] << 8])
                            continue;
                        if (!probes.TryGetValue(BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(i)), out var candidates))
                            continue;
                        foreach (var (needle, shift) in candidates)
                        {
                            var bytes = _needles[needle];
                            int start = i - shift;
                            if (start < 0 || start >= limit || start + bytes.Length > valid)
                                continue;
                            if (buffer.AsSpan(start, bytes.Length).SequenceEqual(bytes))
                            {
                                lock (hits)
                                    hits.Add((region.Base + offset + start, needle));
                                lock (_hotRegions)
                                    _hotRegions.Add(region.Base);
                            }
                        }
                    }
                }
                if (take < Chunk)
                    break;
                offset += Chunk - Overlap;
            }
            Interlocked.Add(ref total, scanned);
            return buffer;
        }, _ => { });
        if (!hotOnly)
        {
            Bytes = total;
            Regions = regions.Count;
        }
        hits.Sort((x, y) => x.Address.CompareTo(y.Address));
        return hits;
    }
}
