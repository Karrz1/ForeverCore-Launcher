using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Keys;

public enum TableState { Invalid, Original, Patched }

/// <summary>A place that looks like the key table. Only <see cref="Strict"/> private ones are ever written (mapped no-file ones as a Wine fallback).</summary>
/// <param name="Strict">Passes the full layout check (flag and padding bytes too).</param>
/// <param name="Mapped">In mapped (shared) memory rather than private memory.</param>
/// <param name="FileBacked">In a view of a file on disk: never written.</param>
/// <param name="Rejected">Numbers-only block that is not plausible (pointer-like flag bytes): a function pointer table, never written.</param>
public readonly record struct KeyTableCandidate(long Address, bool Strict, bool Mapped, bool FileBacked, bool Rejected);

/// <summary>
/// The client's login key table: 12 records of 40 bytes (u32 number 1..12, 32-byte Ed25519 public key, flag byte, 3 more bytes).
/// The server announces a region group; the client verifies SMSG_ENTER_ENCRYPTED_MODE with the key of that record.
/// </summary>
public static class KeyTable
{
    public const int Entries = 12, EntrySize = 40, BlockSize = Entries * EntrySize, KeyOffset = 4, KeyLength = 32;
    private const int ChunkSize = 8 * 1024 * 1024;

    /// <summary>Layout test for the populated table with the Wine rule of this machine, see <see cref="WineDetector.GameUnderWine"/>.</summary>
    public static bool Looks(ReadOnlySpan<byte> b) => Looks(b, WineDetector.GameUnderWine);

    /// <summary>
    /// Layout test for the populated table: numbers 1..12, flag byte 0 or 1 in every record (at least 6 of them 1: other blocks with
    /// all flags 0 are game data), two zero padding bytes, byte 37 equal to 0 or 0x7f (also 1 for a Wine/Proton client: the real table
    /// there has it), a key that is not all zero.
    /// </summary>
    public static bool Looks(ReadOnlySpan<byte> b, bool allowByte37One)
    {
        if (b.Length < BlockSize)
            return false;
        int ones = 0;
        for (int i = 0; i < Entries; i++)
        {
            var r = b.Slice(i * EntrySize, EntrySize);
            if (BitConverter.ToUInt32(r) != (uint)(i + 1))
                return false;
            if (r[36] > 1)
                return false;
            if (r[36] == 1)
                ones++;
            if (r[38] != 0 || r[39] != 0)
                return false;
            if (r[37] != 0 && r[37] != 0x7f && !(r[37] == 1 && allowByte37One))
                return false;
            if (!r.Slice(KeyOffset, KeyLength).ContainsAnyExcept((byte)0))
                return false;
        }
        return ones >= 6;
    }

    /// <summary>Numbers 1..12 and a non-empty key part: the table by its numbering alone.</summary>
    public static bool LooksByNumbers(ReadOnlySpan<byte> b)
    {
        if (b.Length < BlockSize)
            return false;
        for (int i = 0; i < Entries; i++)
        {
            var r = b.Slice(i * EntrySize, EntrySize);
            if (BitConverter.ToUInt32(r) != (uint)(i + 1) || !r.Slice(KeyOffset, KeyLength).ContainsAnyExcept((byte)0))
                return false;
        }
        return true;
    }

    /// <summary>
    /// A block that passes only the numbers check is not necessarily the key table: the game also holds a table of function pointers with
    /// the same numbering (its flag bytes are the pointer bytes, 0xf6 0x7f ...), and writing the key into that one breaks the game right
    /// after the login. The key table's flag and padding bytes are small values: byte 36 and 38 below 16, byte 37 and 39 zero.
    /// </summary>
    public static bool Plausible(ReadOnlySpan<byte> b)
    {
        for (int i = 0; i < Entries; i++)
        {
            var r = b.Slice(i * EntrySize, EntrySize);
            if (r[36] >= 16 || r[37] != 0 || r[38] >= 16 || r[39] != 0)
                return false;
        }
        return true;
    }

    /// <summary>Addresses of every populated key table in the process' private read/write memory. Mapped regions are never searched.</summary>
    public static List<long> FindAll(IProcessMemory memory)
    {
        var found = new List<long>();
        foreach (var c in FindCandidates(memory, includeMapped: false, includeFileBacked: false, includeNumbersOnly: false, includeRejected: false))
            found.Add(c.Address);
        return found;
    }

    /// <summary>
    /// Every candidate table with where it lives, private memory first. <paramref name="includeMapped"/> adds shared memory that is not a
    /// file (the heap under Wine, slow: large), <paramref name="includeFileBacked"/> adds file views (diagnostics only, never written),
    /// <paramref name="includeNumbersOnly"/> the blocks that pass only the numbers check, <paramref name="includeRejected"/> those of
    /// them that are not plausible tables (diagnostics only).
    /// </summary>
    public static List<KeyTableCandidate> FindCandidates(IProcessMemory memory, bool includeMapped, bool includeFileBacked, bool includeNumbersOnly,
        bool includeRejected, bool? allowByte37One = null)
    {
        bool byte37 = allowByte37One ?? WineDetector.GameUnderWine;
        var found = new List<KeyTableCandidate>();
        var chunk = new byte[ChunkSize];
        foreach (var region in memory.Regions())
        {
            if (!region.Writable)
                continue;
            bool isPrivate = region.Kind == RegionKind.Private;
            if (!isPrivate && !(region.Kind == RegionKind.Mapped && includeMapped && (!region.FileBacked || includeFileBacked)))
                continue;
            bool mapped = !isPrivate;
            for (long offset = 0; offset < region.Size;)
            {
                int want = (int)Math.Min(ChunkSize, region.Size - offset);
                int got = memory.Read(region.Base + offset, chunk.AsSpan(0, want));
                if (got < BlockSize)
                    break;
                var span = chunk.AsSpan(0, got);
                for (int i = 0; i + BlockSize <= got; i += 4)
                {
                    if (span[i] != 1 || span[i + 1] != 0 || span[i + EntrySize] != 2)
                        continue;
                    var block = span.Slice(i, BlockSize);
                    long address = region.Base + offset + i;
                    if (Looks(block, byte37))
                    {
                        found.Add(new KeyTableCandidate(address, true, mapped, region.FileBacked, false));
                        i += BlockSize - 4;
                    }
                    else if (includeNumbersOnly && LooksByNumbers(block))
                    {
                        bool rejected = !Plausible(block);
                        if (!rejected || includeRejected)
                            found.Add(new KeyTableCandidate(address, false, mapped, region.FileBacked, rejected));
                    }
                }
                if (offset + got >= region.Size)
                    break;
                offset += got - BlockSize + 4;   // overlap so a table on a chunk border is found; always moves forward
            }
        }
        return found;
    }

    public static long KeyAddress(long table, int group) => table + (long)(group - 1) * EntrySize + KeyOffset;

    public static TableState State(IProcessMemory memory, long table, int group, ReadOnlySpan<byte> key)
    {
        Span<byte> block = stackalloc byte[BlockSize];
        if (memory.Read(table, block) != BlockSize || (!Looks(block) && !LooksByNumbers(block)))
            return TableState.Invalid;
        return block.Slice((group - 1) * EntrySize + KeyOffset, KeyLength).SequenceEqual(key) ? TableState.Patched : TableState.Original;
    }

    /// <summary>The 480 bytes of a table the layout check found (for <see cref="KeyAnchorSearch.Learn"/>), or null.</summary>
    public static byte[]? ReadTable(IProcessMemory memory, long table) => ReadBytes(memory, table, BlockSize);

    /// <summary>The key of a region group's record.</summary>
    public static byte[]? ReadKey(IProcessMemory memory, long address) => ReadBytes(memory, address, KeyLength);

    private static byte[]? ReadBytes(IProcessMemory memory, long address, int length)
    {
        var bytes = new byte[length];
        return memory.Read(address, bytes) == length ? bytes : null;
    }

    /// <summary>Exactly 32 bytes at <paramref name="address"/>, read back to confirm.</summary>
    public static bool WriteKey(IProcessMemory memory, long address, ReadOnlySpan<byte> key)
    {
        if (!memory.Write(address, key))
            return false;
        Span<byte> back = stackalloc byte[KeyLength];
        return memory.Read(address, back) == KeyLength && back.SequenceEqual(key);
    }

    /// <summary>Writes the server key into the record of the region group and reads it back.</summary>
    public static bool Write(IProcessMemory memory, long table, int group, ReadOnlySpan<byte> key)
        => memory.Write(KeyAddress(table, group), key) && State(memory, table, group, key) == TableState.Patched;
}
