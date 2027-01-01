using System.Text;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Keys;

/// <summary>
/// Read-only diagnostics for keyscan.txt: what the key search saw in the game's memory when no table showed up (after about 20 s and
/// 60 s) or more than one did. Only record numbers, flag bytes and sizes are written, never key bytes, names or addresses of the player.
/// </summary>
public static class KeyScan
{
    private const int Chunk = 8 * 1024 * 1024, Window = 12 * 80;

    /// <summary>How much memory was readable, the places that come closest to the table (record 1 at the start) with the first check that failed, how the memory is split by kind, and every candidate table.</summary>
    public static string Report(IProcessMemory memory) => Scan(memory) + Landscape(memory);

    /// <summary>A record layout other than 40 bytes shows up in the stride line.</summary>
    public static string Scan(IProcessMemory memory)
    {
        var report = new StringBuilder();
        long regions = 0, rwRegions = 0, rwBytes = 0, readFails = 0, candidates = 0;
        int[] strides = [40, 44, 48, 56, 64, 72, 80];
        var strideHits = new long[strides.Length];
        var near = new List<string>();
        var rows40 = new List<string>();
        int bestScore = -1;
        bool byte37 = WineDetector.GameUnderWine;
        var buffer = new byte[Chunk];
        foreach (var region in memory.Regions())
        {
            regions++;
            if (region.Kind != RegionKind.Private || !region.Writable)
                continue;
            rwRegions++;
            rwBytes += region.Size;
            for (long pos = 0; pos < region.Size;)
            {
                int take = (int)Math.Min(Chunk, region.Size - pos);
                int n = memory.Read(region.Base + pos, buffer.AsSpan(0, take));
                if (n == 0)
                {
                    readFails++;
                    break;
                }
                var buf = buffer.AsSpan(0, n);
                for (int i = 0; i + Window <= n; i += 4)
                {
                    if (buf[i] != 1 || buf[i + 1] != 0 || buf[i + 2] != 0 || buf[i + 3] != 0)
                        continue;
                    for (int s = 0; s < strides.Length; s++)
                    {
                        bool ids = true;
                        for (int e = 1; e < KeyTable.Entries && ids; e++)
                        {
                            int o = i + e * strides[s];
                            ids = buf[o] == e + 1 && buf[o + 1] == 0 && buf[o + 2] == 0 && buf[o + 3] == 0;
                        }
                        if (ids)
                            strideHits[s]++;
                        // the 40-byte places in full (flag and padding bytes, key set or empty): the table the launcher patches
                        if (ids && s == 0 && rows40.Count < 4)
                            rows40.Add($"  0x{region.Base + pos + i:X}: record:bytes36/37/38/39: " + Rows40(buf, i));
                    }
                    if (buf[i + KeyTable.EntrySize] != 2)
                        continue;
                    candidates++;
                    // how far the 40-byte layout holds, and why it stops
                    var (score, why) = Check(buf, i, byte37);
                    if (score >= bestScore && near.Count < 200)
                    {
                        var f = new StringBuilder();
                        for (int e = 0; e < KeyTable.Entries; e++)
                        {
                            int o = i + e * KeyTable.EntrySize;
                            f.Append(e == 0 ? "" : " ").Append(buf[o]).Append('/').Append(buf[o + 36]).Append('/').Append(buf[o + 37]);
                        }
                        if (score > bestScore)
                            near.Clear();
                        bestScore = score;
                        near.Add($"  0x{region.Base + pos + i:X}: {score} of 12 records pass; {why}; number/flag/byte37: {f}");
                    }
                }
                if (pos + take >= region.Size)
                    break;
                pos += Math.Max(4, take - Window);
            }
        }
        report.AppendLine($"Memory regions listed: {regions}, private read/write: {rwRegions} ({rwBytes / (1024 * 1024)} MB)");
        report.AppendLine($"Read failures: {readFails}");
        report.AppendLine($"Places starting with record 1 then record 2 at +40: {candidates}");
        report.AppendLine("Records 1-12 in a row, by record size: " + string.Join(", ", strides.Select((s, i) => $"{s} bytes: {strideHits[i]}")));
        report.AppendLine("Records 1-12 at 40 bytes:");
        foreach (var line in rows40)
            report.AppendLine(line);
        if (rows40.Count == 0)
            report.AppendLine("  none");
        report.AppendLine($"Closest matches (best {Math.Max(bestScore, 0)} of 12):");
        foreach (var line in near.Take(8))
            report.AppendLine(line);
        if (near.Count == 0)
            report.AppendLine("  none");
        return report.ToString();
    }

    private static string Rows40(ReadOnlySpan<byte> buf, int i)
    {
        var f = new StringBuilder();
        for (int e = 0; e < KeyTable.Entries; e++)
        {
            int o = i + e * KeyTable.EntrySize;
            bool keySet = buf.Slice(o + 4, 32).ContainsAnyExcept((byte)0);
            f.Append(e == 0 ? "" : " ").Append(e + 1).Append(':').Append(buf[o + 36]).Append('/').Append(buf[o + 37]).Append('/')
                .Append(buf[o + 38]).Append('/').Append(buf[o + 39]).Append(keySet ? "" : "/nokey");
        }
        return f.ToString();
    }

    private static (int Score, string Why) Check(ReadOnlySpan<byte> buf, int i, bool byte37One)
    {
        int score = 0;
        string why = "all 12 records pass";
        for (int e = 0; e < KeyTable.Entries; e++)
        {
            int o = i + e * KeyTable.EntrySize;
            uint id = BitConverter.ToUInt32(buf.Slice(o, 4));
            if (id != (uint)(e + 1))
                return (score, $"record {e + 1}: number {id}");
            if (buf[o + 36] > 1)
                return (score, $"record {e + 1}: flag {buf[o + 36]} (expected 0 or 1)");
            if (buf[o + 38] != 0 || buf[o + 39] != 0)
                return (score, $"record {e + 1}: padding {buf[o + 38]},{buf[o + 39]}");
            if (buf[o + 37] != 0 && buf[o + 37] != 0x7f && !(buf[o + 37] == 1 && byte37One))
                return (score, $"record {e + 1}: byte 37 = {buf[o + 37]}");
            if (!buf.Slice(o + 4, 32).ContainsAnyExcept((byte)0))
                return (score, $"record {e + 1}: key all zero");
            score++;
        }
        return (score, why);
    }

    /// <summary>How the listed read/write memory is split by kind, and every candidate table with its kind. No key bytes.</summary>
    public static string Landscape(IProcessMemory memory)
    {
        var report = new StringBuilder();
        var kinds = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var region in memory.Regions())
        {
            var kind = region.Kind switch
            {
                RegionKind.Private => "private",
                RegionKind.Mapped => region.FileBacked ? "mapped (file)" : "mapped (no file)",
                _ => "other",
            } + (region.Writable ? " read/write" : " read-only");
            kinds[kind] = kinds.GetValueOrDefault(kind) + region.Size;
        }
        report.AppendLine("Readable memory by kind (private and shared mappings only, the game's image is not listed):");
        foreach (var (kind, size) in kinds)
            report.AppendLine($"  {kind}: {size >> 20} MB");
        var all = new List<KeyTableCandidate>();
        try
        {
            all = KeyTable.FindCandidates(memory, includeMapped: true, includeFileBacked: true, includeNumbersOnly: true, includeRejected: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            report.AppendLine($"Candidate search failed: {e.GetType().Name}: {e.Message}");
        }
        report.AppendLine($"Candidate tables (private and mapped read/write memory): {all.Count}");
        foreach (var c in all)
        {
            var what = c.Strict ? " full-check" : c.Rejected ? " numbers-only, NOT a key table (pointer-like flag bytes), never written" : " numbers-only";
            var where = c.Mapped ? ", mapped" + (c.FileBacked ? " (file, never written)" : " (no file)") : ", private";
            report.AppendLine($"  0x{c.Address:x}{what}{where}");
        }
        return report.ToString();
    }
}

/// <summary>
/// Appends <see cref="KeyScan.Report"/> to keyscan.txt, in the first folder that can be written (the log folder, then the temp folder). The
/// player sends the file when asked. Pass <see cref="Write"/> as <see cref="KeyPatcherOptions.Report"/>.
/// </summary>
public sealed class KeyScanWriter(IReadOnlyList<string> directories, IProcessMemory memory, string header)
{
    public const string FileName = "keyscan.txt";

    private readonly object _gate = new();

    /// <summary>The path the last note went to, or null.</summary>
    public string? LastPath { get; private set; }

    public void Write(string note)
    {
        var text = new StringBuilder();
        text.AppendLine($"WoW Forever launcher key scan, {DateTime.Now:yyyy-MM-dd HH:mm:ss}: {note}");
        if (header.Length > 0)
            text.AppendLine(header);
        try
        {
            text.Append(KeyScan.Report(memory));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            text.AppendLine($"Scan failed: {e.GetType().Name}: {e.Message}");
        }
        text.AppendLine();
        lock (_gate)
        {
            foreach (var directory in directories)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    var path = Path.Combine(directory, FileName);
                    File.AppendAllText(path, text.ToString());
                    LastPath = path;
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
