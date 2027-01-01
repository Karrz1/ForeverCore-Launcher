using System.Buffers.Binary;
using System.Text;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Keys;

/// <summary>A key table located by <see cref="KeyAnchorSearch"/>: the 12 keys lie <see cref="Stride"/> bytes apart, group 1's key at <see cref="Base"/>.</summary>
/// <param name="Voters">Groups whose remembered key was found at its place in this table.</param>
/// <param name="Slot">Address of the key of the searched group.</param>
/// <param name="AlreadyOurs">The slot already holds the key the launcher wants written.</param>
public sealed record AnchorTable(long Base, int Stride, IReadOnlyList<int> Voters, long Slot, bool AlreadyOurs)
{
    public override string ToString() => $"0x{Base:x} record size {Stride}, {Voters.Count} remembered keys in place";
}

/// <param name="Hits">Distinct addresses in the process holding a remembered key (or the launcher's key).</param>
/// <param name="Blocks">Candidate tables with at least <see cref="KeyAnchorSearch.MinVotes"/> remembered keys in place and no foreign key where one belongs.</param>
/// <param name="NoSlot">Candidate tables whose slot for the wanted group holds neither the original key nor ours.</param>
public sealed record AnchorSearchResult(IReadOnlyList<AnchorTable> Tables, int Hits, int Blocks, int NoSlot)
{
    public static AnchorSearchResult Empty { get; } = new([], 0, 0, 0);

    public string Summary() =>
        $"backup search: {Hits} remembered key copies, {Blocks} blocks with {KeyAnchorSearch.MinVotes}+ in place, {NoSlot} without our group's key in its place, {Tables.Count} usable";
}

/// <summary>
/// Backup search for the key table, used when <see cref="KeyTable.FindAll"/> finds nothing (a client build whose record layout the
/// normal test does not know). It remembers the game's own region keys (<see cref="Learn"/>, persisted in key-anchors.txt) and looks
/// for them in the process: copies of different groups lying a fixed, multiple-of-4 stride apart are a table, and the record of the
/// wanted group sits at the same stride.
/// </summary>
public sealed class KeyAnchorSearch
{
    public const string FileName = "key-anchors.txt";
    public const int Groups = KeyTable.Entries, KeyLength = KeyTable.KeyLength, MinVotes = 3, MinStride = 36, MaxStride = 256;
    private const int ChunkSize = 8 * 1024 * 1024;
    private const int MinKnownGroups = 4;

    private readonly byte[]?[] _keys = new byte[]?[Groups + 1];

    private readonly record struct Hit(long Address, int Group);

    /// <summary>Number of groups (1..12) whose key is remembered.</summary>
    public int Known => _keys.Skip(1).Count(k => k is not null);

    /// <summary>The remembered key of the group (1..12), or null.</summary>
    public byte[]? KeyOf(int group) => group is >= 1 and <= Groups ? _keys[group] : null;

    // The same 12 public region keys as the shipped repack key-anchors.txt (taken from a client that logs in, 2026-11-10). A launcher
    // run without the repack next to it never found that file and started with no remembered keys, so it carries them itself.
    private static readonly string[] BuiltInKeys =
    [
        "9b0671c815dff513bfd4a2b26ae1f84ec9106841b2fb620db65f6ade7c21ad06",
        "112451b9843c2799e4750aa3d9b9afabf536a645b863c4adb2078b932b354e04",
        "a6b858485748bf38be193517ab90f8de169eff0989ea9360db346a378b0ffe15",
        "50ffdeb807f8ff73a299a16000aa6575c5945be875adfc8795374ed3415249ac",
        "9f842d078755647c008e5fe3e12b839a981de02a1f520cb2545cc04cd2323e0e",
        "b8cc75864d8ef461d8dd6aa7425e2c63c24d3982066b8d773a1549bfe24e05ee",
        "76bb7bbdd9f34e124a4573c3aa227e3c87cc603506697d054f6fdec342e56ebf",
        "1fd6dd8fa0ec30d39e3f72e755b8a045bde0f70449dc71008b767c2eaa89fb9f",
        "15d618bd7db577bd9a8d45769c59e4fc631633bf447398a4b489b4c26fbc03ad",
        "b34ec592d2ac4993f5ffc85b15c3da9078694051cb224345592af7136d796c99",
        "9e91586dd4b115ab0568b21959e181f6545910bc5e2f30b8975ca09d7bc3efce",
        "769c824a1dadd19aeefa420414d1732daf44537f98aa229fc5477bca55f9d59a",
    ];

    /// <summary>The 12 region keys the launcher ships with (group 1 first), as hex strings.</summary>
    public static IReadOnlyList<string> BuiltInRegionKeys => BuiltInKeys;

    /// <summary>The 12 region keys the launcher ships with (group 1 first).</summary>
    public static KeyAnchorSearch BuiltIn()
    {
        var search = new KeyAnchorSearch();
        for (int group = 1; group <= Groups; group++)
            search._keys[group] = TryParseKey(BuiltInKeys[group - 1]);
        return search;
    }

    /// <summary>Fills in the groups this one does not know yet from <paramref name="other"/> (a known group is kept); returns how many were added.</summary>
    public int Merge(KeyAnchorSearch? other)
    {
        if (other is null)
            return 0;
        int added = 0;
        for (int group = 1; group <= Groups; group++)
        {
            if (_keys[group] is null && other._keys[group] is { } key)
            {
                _keys[group] = key;
                added++;
            }
        }
        return added;
    }

    /// <summary>Reads the remembered keys; a missing or unreadable file, and any malformed line in it, is skipped.</summary>
    public static KeyAnchorSearch Load(string? path)
    {
        var search = new KeyAnchorSearch();
        try
        {
            if (path is null || !File.Exists(path))
                return search;
            foreach (var line in File.ReadLines(path))
            {
                var text = line.Trim();
                if (text.Length == 0 || text[0] == '#')
                    continue;
                var parts = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !int.TryParse(parts[0], out var group) || group is < 1 or > Groups || parts[1].Length != KeyLength * 2)
                    continue;
                if (TryParseKey(parts[1]) is { } key)
                    search._keys[group] = key;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return search;
    }

    private static byte[]? TryParseKey(string hex)
    {
        try
        {
            var key = Convert.FromHexString(hex);
            return key.AsSpan().ContainsAnyExcept((byte)0) ? key : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Writes the remembered keys (replacing the file atomically); false when the file cannot be written.</summary>
    public bool Save(string path)
    {
        try
        {
            var text = new StringBuilder();
            text.AppendLine("# The game's own region keys, remembered by the launcher when it found the key table. Public keys of the game,");
            text.AppendLine("# not the server's key. Used only when the normal key table search finds nothing (a new client build).");
            for (int group = 1; group <= Groups; group++)
                if (_keys[group] is { } key)
                    text.Append(group).Append(' ').AppendLine(Convert.ToHexStringLower(key));

            var temp = path + ".tmp";
            ClearReadOnly(temp);
            File.WriteAllText(temp, text.ToString(), Encoding.ASCII);
            ClearReadOnly(path);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Remembers the keys of a key table that has just been found. Records holding <paramref name="ourKey"/> (already patched) or all
    /// zeros are not the game's own and are skipped. Returns true when something new was remembered.
    /// </summary>
    public bool Learn(ReadOnlySpan<byte> table, ReadOnlySpan<byte> ourKey)
    {
        bool changed = false;
        for (int group = 1; group <= Groups; group++)
        {
            int offset = (group - 1) * KeyTable.EntrySize + KeyTable.KeyOffset;
            if (offset + KeyLength > table.Length)
                break;
            var key = table.Slice(offset, KeyLength);
            if (!key.ContainsAnyExcept((byte)0) || key.SequenceEqual(ourKey) || (_keys[group] is { } have && key.SequenceEqual(have)))
                continue;
            _keys[group] = key.ToArray();
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Searches the process' private read/write memory for tables of remembered keys and reports those whose record of
    /// <paramref name="group"/> can take <paramref name="ourKey"/>. Needs at least 4 remembered groups, one of them the wanted one.
    /// </summary>
    public AnchorSearchResult Find(IProcessMemory memory, int group, ReadOnlySpan<byte> ourKey)
    {
        if (Known < MinKnownGroups || group is < 1 or > Groups || _keys[group] is null)
            return AnchorSearchResult.Empty;

        var ours = ourKey.ToArray();
        var byHead = new Dictionary<uint, List<int>>();
        var firstByte = new bool[256];
        for (int g = 0; g <= Groups; g++)
        {
            var key = g == 0 ? ours : _keys[g];
            if (key is null)
                continue;
            var head = BinaryPrimitives.ReadUInt32LittleEndian(key);
            if (!byHead.TryGetValue(head, out var list))
                byHead[head] = list = [];
            list.Add(g);
            firstByte[key[0]] = true;
        }

        var hits = new Dictionary<long, Hit>();
        ScanPrivateMemory(memory, (baseAddress, buffer) =>
        {
            for (int i = 0; i + KeyLength <= buffer.Length; i += 4)
            {
                if (!firstByte[buffer[i]] || !byHead.TryGetValue(BinaryPrimitives.ReadUInt32LittleEndian(buffer[i..]), out var candidates))
                    continue;
                foreach (var g in candidates)
                {
                    if (buffer.Slice(i, KeyLength).SequenceEqual(g == 0 ? ours : _keys[g]))
                    {
                        hits.TryAdd(baseAddress + i, new Hit(baseAddress + i, g));
                        break;
                    }
                }
            }
        });

        var sorted = hits.Values.OrderBy(h => h.Address).ToList();
        var candidatesByStart = new HashSet<(long Base, int Stride)>();
        for (int a = 0; a < sorted.Count; a++)
        {
            if (sorted[a].Group == 0)
                continue;
            for (int b = a + 1; b < sorted.Count; b++)
            {
                long distance = sorted[b].Address - sorted[a].Address;
                if (distance > (Groups - 1) * MaxStride)
                    break;
                int groupGap = sorted[b].Group - sorted[a].Group;
                if (sorted[b].Group == 0 || groupGap <= 0 || distance % groupGap != 0)
                    continue;
                long stride = distance / groupGap;
                if (stride is >= MinStride and <= MaxStride && stride % 4 == 0)
                    candidatesByStart.Add((sorted[a].Address - (sorted[a].Group - 1) * stride, (int)stride));
            }
        }

        int blocks = 0, noSlot = 0;
        var usable = new List<AnchorTable>();
        foreach (var (start, stride) in candidatesByStart)
        {
            var voters = new List<int>();
            bool foreign = false;
            for (int g = 1; g <= Groups; g++)
            {
                if (!hits.TryGetValue(start + (long)(g - 1) * stride, out var hit))
                    continue;
                if (hit.Group == g)
                    voters.Add(g);
                else if (hit.Group != 0)
                    foreign = true;
            }
            if (foreign || voters.Count(v => v != group) < MinVotes)
                continue;

            blocks++;
            long slot = start + (long)(group - 1) * stride;
            if (!hits.TryGetValue(slot, out var atSlot) || (atSlot.Group != group && atSlot.Group != 0))
            {
                noSlot++;
                continue;
            }
            usable.Add(new AnchorTable(start, stride, voters, slot, atSlot.Group == 0));
        }

        var distinct = usable.GroupBy(t => t.Slot).Select(g => g.MaxBy(t => t.Voters.Count)!).ToList();
        return new AnchorSearchResult(distinct, hits.Count, blocks, noSlot);
    }

    /// <summary>Checks a table found by <see cref="Find"/> still looks the same: all voters' keys in place, and the wanted record holds the original key (Original) or <paramref name="ourKey"/> (Patched).</summary>
    public TableState State(IProcessMemory memory, AnchorTable table, int group, ReadOnlySpan<byte> ourKey)
    {
        Span<byte> buffer = stackalloc byte[KeyLength];
        foreach (var voter in table.Voters)
        {
            if (voter == group)
                continue;
            if (memory.Read(table.Base + (long)(voter - 1) * table.Stride, buffer) != KeyLength || !buffer.SequenceEqual(_keys[voter]))
                return TableState.Invalid;
        }
        if (memory.Read(table.Slot, buffer) != KeyLength)
            return TableState.Invalid;
        if (buffer.SequenceEqual(ourKey))
            return TableState.Patched;
        return _keys[group] is { } original && buffer.SequenceEqual(original) ? TableState.Original : TableState.Invalid;
    }

    /// <summary>Writes <paramref name="ourKey"/> into the table's slot and reads it back.</summary>
    public bool Write(IProcessMemory memory, AnchorTable table, int group, ReadOnlySpan<byte> ourKey)
        => (table.AlreadyOurs || memory.Write(table.Slot, ourKey)) && State(memory, table, group, ourKey) == TableState.Patched;

    private delegate void ChunkVisitor(long baseAddress, ReadOnlySpan<byte> data);

    /// <summary>Visits the private writable regions in chunks that overlap by one key so a key on a chunk border is not missed.</summary>
    private static void ScanPrivateMemory(IProcessMemory memory, ChunkVisitor visit)
    {
        var chunk = new byte[ChunkSize];
        foreach (var region in memory.Regions())
        {
            if (region.Kind != RegionKind.Private || !region.Writable)
                continue;
            for (long offset = 0; offset < region.Size;)
            {
                int want = (int)Math.Min(ChunkSize, region.Size - offset);
                int got = memory.Read(region.Base + offset, chunk.AsSpan(0, want));
                if (got < KeyLength)
                    break;
                visit(region.Base + offset, chunk.AsSpan(0, got));
                if (offset + got >= region.Size)
                    break;
                offset += Math.Max(4, (got - KeyLength) & ~3);
            }
        }
    }

    private static void ClearReadOnly(string file)
    {
        try
        {
            if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
