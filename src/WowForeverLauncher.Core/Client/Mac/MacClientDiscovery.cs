// By Ashendris, built on Revod's work on the native Mac client.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WowForeverLauncher.Core.Client.Mac;

/// <summary>A thin ARM64 Mach-O, parsed far enough for the offline discovery: header, segments, sections and UUID. No client code is executed.</summary>
internal sealed class ThinMachO
{
    public readonly ReadOnlyMemory<byte> Data;
    public uint Ncmds, Sizeofcmds;
    public byte[] Uuid;
    public readonly List<(long Vm, long Off, long Length)> Segments = [];
    public readonly Dictionary<(string Segment, string Section), (long Address, long FileOff, long Span, uint Flags)> Sections = [];

    public ThinMachO(ReadOnlyMemory<byte> data)
    {
        Data = data;
        if (data.Length < 32)
            throw new FormatException("Discovery requires a thin ARM64 Mach-O (not arm64e).");
        ReadOnlySpan<byte> head = data.Span;
        if (BinaryPrimitives.ReadUInt32LittleEndian(head) != 0xfeedfacf || BinaryPrimitives.ReadUInt32LittleEndian(head[4..]) != 0x100000c
            || BinaryPrimitives.ReadUInt32LittleEndian(head[8..]) != 0)
            throw new FormatException("Discovery requires a thin ARM64 Mach-O (not arm64e).");
        if (BinaryPrimitives.ReadUInt32LittleEndian(head[12..]) != 2)
            throw new FormatException("Discovery requires a Mach-O executable.");
        Ncmds = BinaryPrimitives.ReadUInt32LittleEndian(head[16..]);
        Sizeofcmds = BinaryPrimitives.ReadUInt32LittleEndian(head[20..]);
        if (Ncmds > 256 || Sizeofcmds > data.Length - 32)
            throw new FormatException("Invalid Mach-O command bounds.");
        int cursor = 32;
        for (uint i = 0; i < Ncmds; i++)
        {
            if (cursor + 8 > 32 + Sizeofcmds)
                throw new FormatException("Truncated load command header.");
            uint cmd = BinaryPrimitives.ReadUInt32LittleEndian(head[cursor..]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(head[(cursor + 4)..]);
            if (size < 8 || size % 8 != 0 || cursor + size > 32 + Sizeofcmds)
                throw new FormatException("Invalid load command.");
            if (cmd == 0x1b)
            {
                if (size != 24 || Uuid != null)
                    throw new FormatException("Ambiguous UUID.");
                Uuid = data.Slice(cursor + 8, 16).ToArray();
            }
            if (cmd == 0x19)
            {
                if (size < 72)
                    throw new FormatException("Truncated segment.");
                var nameBytes = data.Slice(cursor + 8, 16);
                int nul = Array.IndexOf(nameBytes.ToArray(), (byte)0);
                var name = Encoding.ASCII.GetString(nul < 0 ? nameBytes.ToArray() : nameBytes.Slice(0, nul).ToArray());
                long vm = (long)BinaryPrimitives.ReadUInt64LittleEndian(head[(cursor + 24)..]);
                long vsize = (long)BinaryPrimitives.ReadUInt64LittleEndian(head[(cursor + 32)..]);
                long off = (long)BinaryPrimitives.ReadUInt64LittleEndian(head[(cursor + 40)..]);
                long length = (long)BinaryPrimitives.ReadUInt64LittleEndian(head[(cursor + 48)..]);
                uint nsect = BinaryPrimitives.ReadUInt32LittleEndian(head[(cursor + 64)..]);
                if (size != 72 + 80 * nsect || off + length > data.Length || length > vsize)
                    throw new FormatException("Invalid segment bounds.");
                Segments.Add((vm, off, length));
                for (uint j = 0; j < nsect; j++)
                {
                    int pos = cursor + 72 + 80 * (int)j;
                    var sectionBytes = data.Slice(pos, 16);
                    var sectionArr = sectionBytes.ToArray();
                    nul = Array.IndexOf(sectionArr, (byte)0);
                    var section = Encoding.ASCII.GetString(nul < 0 ? sectionArr : sectionArr[..nul]);
                    long address = (long)BinaryPrimitives.ReadUInt64LittleEndian(head[(pos + 32)..]);
                    long span = (long)BinaryPrimitives.ReadUInt64LittleEndian(head[(pos + 40)..]);
                    uint fileoff = BinaryPrimitives.ReadUInt32LittleEndian(head[(pos + 48)..]);
                    uint flags = BinaryPrimitives.ReadUInt32LittleEndian(head[(pos + 64)..]);
                    if ((flags & 255) is not (1 or 12 or 18) && (fileoff < off || fileoff + span > off + length))
                        throw new FormatException("Section exceeds its file-backed segment.");
                    if (Sections.ContainsKey((name, section)))
                        throw new FormatException("Duplicate section.");
                    Sections[(name, section)] = (address, (long)fileoff, span, flags);
                }
            }
            cursor += (int)size;
        }
        if (cursor != 32 + Sizeofcmds || Uuid == null)
            throw new FormatException("Incomplete Mach-O header.");
    }

    public long Offset(long address, long length = 1)
    {
        var matches = Segments.Where(s => s.Vm <= address && address + length <= s.Vm + s.Length).ToList();
        if (matches.Count != 1)
            throw new FormatException("Unmapped or ambiguous address.");
        return matches[0].Off + address - matches[0].Vm;
    }

    public byte[] Content(long address, long length)
    {
        var off = Offset(address, length);
        return Data.Slice((int)off, (int)length).ToArray();
    }
}

/// <summary>
/// Bounded offline discovery for the known ARM64 unpacker/hook family. No client instructions are executed: the native helper only
/// transforms bytes. Unknown algorithms, changed hook semantics, ambiguous matches and out-of-range data fail closed.
/// </summary>
internal static class MacClientDiscovery
{
    public const int MaxCount = 1024;
    public const int MaxStride = 1024;

    /// <summary>
    /// The most bank/count/stride candidates that are reconstructed in full. The 64 KB sample only shows which ones are plausible: several
    /// can decode it alike and part later, so they are each reconstructed and validated. 0.1.44 stopped above 8 (client 71619 on macOS has
    /// 19). A wrong candidate is still refused: it must pass the full hook validation, every validated one must agree on the hook, and the
    /// hook compares the live bytes with these fingerprints before it patches anything.
    /// </summary>
    public const int MaxCandidates = 64;

    public sealed record Evidence(
        string SourceArm64Sha256, string DecodedSha256,
        long TextOffset, long TextSize, long BankOffset, long BankCount, long KeyStride,
        long Constructor, long Extractor, long FirstInit, long SecondInit,
        long InitArray, long InitCount,
        string RuntimeAcceptance = "not-tested", string DiscoveryFamily = "rolling-fnv-pre-swap-v1");

    // ---- byte transforms (the native helper's job, ported) ------------------------------------------------------------------

    private static uint Word(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

    private static long Signed(long value, int bits) => (value & (1L << (bits - 1))) != 0 ? value - (1L << bits) : value;

    private static long AdrpTarget(uint instruction, long address)
    {
        long immediate = ((instruction >> 29) & 3) | (((instruction >> 5) & 0x7ffff) << 2);
        return (address & ~4095L) + (Signed(immediate, 21) << 12);
    }

    private static void Block(ReadOnlySpan<byte> src, Span<byte> outBuf, ReadOnlySpan<byte> key, ulong salt)
    {
        var s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        int j = 0;
        for (int i = 0; i < 256; i++)
        {
            j = (j + s[i] + (key[i] ^ (byte)(salt >> ((i & 7) * 8)))) & 255;
            (s[i], s[j]) = (s[j], s[i]);
        }
        j = 0;
        for (int k = 0; k < src.Length; k++)
        {
            int i = (k + 1) & 255;
            byte prior = s[i];
            j = (j + prior) & 255;
            (s[i], s[j]) = (s[j], s[i]);
            outBuf[k] = (byte)(src[k] ^ prior);
        }
    }

    /// <summary>The 8-byte anchor at <paramref name="text"/>: the unpacker's first-block key, at file offset <paramref name="start"/>..<paramref name="end"/>.</summary>
    public static long FindKey(ReadOnlySpan<byte> source, long start, long end, long text)
    {
        byte[] expected = [0xfd, 0x7b, 0xbf, 0xa9, 0xfd, 0x03, 0x00, 0x91];
        var outBuf = new byte[8];
        long found = -1;
        for (long p = start; p + 256 <= end; p++)
        {
            Block(source.Slice((int)text, 8), outBuf, source.Slice((int)p, 256), 0);
            if (outBuf.SequenceEqual(expected))
            {
                if (found >= 0) return -2;
                found = p;
            }
        }
        return found;
    }

    /// <summary>Full-text reconstruction; 0 when the parameters exceed the artifact bounds, 1 on success.</summary>
    public static int Decode(ReadOnlySpan<byte> source, byte[] outBuf, long text, long length, long bank, long count, long stride)
    {
        long size = source.Length;
        if (count == 0 || stride < 256 || text > size || length > size - text || bank > size || count > (size - bank) / stride)
            return 0;
        ulong salt = 0;
        for (long p = text; p < text + length; p += 4096)
        {
            long n = text + length - p;
            if (n > 4096) n = 4096;
            long keyPos = bank + (p % count) * stride;
            Block(source.Slice((int)p, (int)n), outBuf.AsSpan((int)p, (int)n), source.Slice((int)keyPos, 256), salt);
            salt = 0xcbf29ce484222325;
            for (long i = 0; i < n; i++) salt = (salt ^ outBuf[p + i]) * 0x100000001b3;
        }
        return 1;
    }

    // ---- discovery ------------------------------------------------------------------------------------------------------------

    private static (List<long> Banks, long End) BankCandidates(ThinMachO macho)
    {
        var (address, offset, size, _) = macho.Sections[("__TEXT", "__INIT1")];
        var (const_, constoff, constsize, _) = macho.Sections[("__TEXT", "__const")];
        var candidates = new SortedSet<long>();
        for (long p = offset; p < offset + size - 4; p += 4)
        {
            uint a = Word(macho.Data.Span, (int)p);
            uint b = Word(macho.Data.Span, (int)p + 4);
            uint reg = a & 31;
            if ((a & 0x9f000000) == 0x90000000 && (b & 0xffc00000) == 0x91000000)
            {
                if ((b & 31) == reg && ((b >> 5) & 31) == reg)
                {
                    long target = AdrpTarget(a, address + p - offset) + ((b >> 10) & 4095);
                    if (const_ <= target && target < const_ + constsize)
                        candidates.Add(constoff + target - const_);
                }
            }
        }
        if (candidates.Count == 0)
            throw new FormatException("No supported key-bank address references in first initializer.");
        return (candidates.ToList(), constoff + constsize);
    }

    private static long MatchFunction(ReadOnlySpan<byte> data, ReadOnlySpan<byte> expected, string kind)
    {
        var matches = new List<long>();
        long pos = 0;
        while (true)
        {
            int found = IndexOf(data, expected.Slice(0, 16), (int)pos);
            if (found < 0) break;
            pos = found;
            if (pos % 4 == 0 && pos + expected.Length <= data.Length)
            {
                bool good = true;
                for (long n = 0; n < expected.Length; n += 4)
                {
                    uint old = Word(expected, (int)n);
                    uint new_ = Word(data, (int)(pos + n));
                    uint mask = 0xffffffff;
                    if ((old & 0xfc000000) == 0x94000000)
                        mask = 0xfc000000;   // BL address only
                    else if (kind == "constructor")
                    {
                        if ((old & 0x9f000000) == 0x90000000)
                            mask = 0x9f00001f;   // ADRP address, preserve destination
                        else if (n is 0x1b0 or 0x224 or 0x278 or 0x2a0)
                            mask = 0xffc003ff;   // reviewed ADRP/ADD address pairs
                        else if (n is 0x24 or 0x2b8 or 0x40)
                            mask = 0xffc003ff;   // GOT LDR / literal LDR Q address offset
                    }
                    if ((old & mask) != (new_ & mask))
                    {
                        good = false;
                        break;
                    }
                }
                if (good) matches.Add(pos);
            }
            pos += 4;
        }
        if (matches.Count != 1)
            throw new FormatException($"Expected one structurally matching {kind}; found {matches.Count}.");
        return matches[0];
    }

    private static int IndexOf(ReadOnlySpan<byte> data, ReadOnlySpan<byte> needle, int start)
    {
        for (int i = start; i + needle.Length <= data.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (data[i + j] != needle[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }

    private static (long Constructor, long Extractor) ValidateHooks(byte[] decoded, ReadOnlyMemory<byte> templateConstructor, ReadOnlyMemory<byte> templateExtractor)
    {
        var macho = new ThinMachO(decoded);
        var (textvm, textoff, textsize, _) = macho.Sections[("__TEXT", "__text")];
        var text = decoded.AsSpan((int)textoff, (int)textsize);
        var locations = new Dictionary<string, long>
        {
            ["constructor"] = textoff + MatchFunction(text, templateConstructor.Span, "constructor"),
            ["extractor"] = textoff + MatchFunction(text, templateExtractor.Span, "extractor"),
        };
        var addresses = new Dictionary<string, long>
        {
            ["constructor"] = textvm + locations["constructor"] - textoff,
            ["extractor"] = textvm + locations["extractor"] - textoff,
        };
        var c = locations["constructor"];
        uint call = Word(decoded, (int)(c + 0x11c));
        if ((call & 0xfc000000) != 0x94000000 || addresses["constructor"] + 0x11c + Signed(call & 0x3ffffff, 26) * 4 != addresses["extractor"])
            throw new FormatException("Constructor does not call the discovered extractor at the authorized call site.");
        // Every relocated call target must remain executable code, and paired stack-guard references map to real data.
        foreach (var (kind, off) in locations)
        {
            var expected = kind == "constructor" ? templateConstructor : templateExtractor;
            for (long n = 0; n < expected.Length; n += 4)
            {
                uint ins = Word(decoded, (int)(off + n));
                if ((ins & 0xfc000000) == 0x94000000)
                {
                    long target = addresses[kind] + n + Signed(ins & 0x3ffffff, 26) * 4;
                    macho.Offset(target, 4);
                    if (!(textvm <= target && target < textvm + textsize))
                        throw new FormatException("Relocated call leaves decoded executable section.");
                }
            }
        }
        uint a = Word(decoded, (int)(c + 0x3c));
        uint b = Word(decoded, (int)(c + 0x40));
        long literal = AdrpTarget(a, addresses["constructor"] + 0x3c) + ((b >> 10) & 4095) * 16;
        if (!macho.Content(literal, 16).SequenceEqual(Convert.FromHexString("00000000000000000f00000000000080")))
            throw new FormatException("Constructor vector literal changed.");

        long Pair(long n, int scale)
        {
            uint pa = Word(decoded, (int)(c + n));
            uint pb = Word(decoded, (int)(c + n + 4));
            long target = AdrpTarget(pa, addresses["constructor"] + n) + ((pb >> 10) & 4095) * scale;
            macho.Offset(target, 8);
            return target;
        }
        if (Pair(0x20, 8) != Pair(0x2b4, 8))
            throw new FormatException("Constructor stack guard address pair differs.");
        foreach (var n in new long[] { 0x1ac, 0x220, 0x274, 0x29c })
            Pair(n, 1);
        return (addresses["constructor"], addresses["extractor"]);
    }

    /// <summary>
    /// Runs the bounded discovery over <paramref name="source"/> (the thin ARM64 image, the arm64 slice). Throws <see cref="FormatException"/>
    /// with the failed condition on any structural or ambiguity failure.
    /// </summary>
    public static (byte[] Decoded, Evidence Evidence) Discover(ReadOnlyMemory<byte> source,
        ReadOnlyMemory<byte> templateConstructor, ReadOnlyMemory<byte> templateExtractor,
        Action<string>? report = null)
    {
        var macho = new ThinMachO(source);
        var (textvm, text, length, _) = macho.Sections[("__TEXT", "__text")];
        if (textvm != 0x100000000 + text || length < 65536)
            throw new FormatException("Unsupported encoded text mapping.");
        var (banks, end) = BankCandidates(macho);
        report?.Invoke($"Searching {banks.Count} initializer key-bank references (bounded to {MaxCount} keys, strides 256–{MaxStride}).");
        var keyPositions = new SortedSet<long>();
        foreach (var bank in banks)
        {
            long limit = Math.Min(end, bank + MaxCount * MaxStride);
            long found = FindKey(source.Span, bank, limit, text);
            if (found == -2) throw new FormatException("Ambiguous first-block key.");
            if (found >= 0) keyPositions.Add(found);
        }
        if (keyPositions.Count != 1)
            throw new FormatException("Known unpacker first-block anchor did not identify one key.");
        var key = keyPositions.Single();
        report?.Invoke($"First-block key identified at file offset 0x{key:x}; testing bank/stride/count candidates.");
        var candidates = new List<(long Bank, long Count, long Stride)>();
        var sample = source.ToArray();   // Decode rewrites the whole 64 KB sample each time, so one copy serves every test
        foreach (var bank in banks)
        {
            long delta = key - bank;
            if (delta < 0) continue;
            for (long stride = 256; stride <= MaxStride; stride++)
            {
                if (delta % stride != 0) continue;
                long slot = delta / stride;
                for (long count = Math.Max(1, slot + 1); count <= MaxCount; count++)
                {
                    if (text % count != slot || bank + count * stride > end) continue;
                    if (Decode(source.Span, sample, text, 65536, bank, count, stride) != 1)
                        throw new FormatException("Decoder parameters exceed artifact bounds.");
                    var sampleSpan = sample.AsSpan((int)text, 65536);
                    int rets = 0;
                    for (long p = 4096; p < 65536; p += 4)
                        if (sampleSpan.Slice((int)p, 4).SequenceEqual(Convert.FromHexString("c0035fd6")))
                            rets++;
                    if (rets >= 20)
                        candidates.Add((bank, count, stride));
                }
            }
        }
        if (candidates.Count == 0 || candidates.Count > MaxCandidates)
            throw new FormatException($"Unpacker discovery produced {candidates.Count} plausible candidates; refusing ambiguity.");
        if (candidates.Count > 1)
            report?.Invoke($"{candidates.Count} plausible candidates; each is reconstructed and validated.");
        // Candidates that pass validation are grouped by what the hook is built from (the two addresses and the decoded bytes it checks
        // at run time). One group: those candidates differ only in text the hook never uses, so the first is taken. Two or more: refused.
        (byte[] Decoded, (long Constructor, long Extractor) Addresses, long Bank, long Count, long Stride)? chosen = null;
        string? chosenPrint = null;
        int validated = 0;
        foreach (var (bank, count, stride) in candidates)
        {
            report?.Invoke($"Reconstructing full text: bank=0x{bank:x}, keys={count}, stride={stride}.");
            var decoded = source.ToArray();
            if (Decode(source.Span, decoded, text, length, bank, count, stride) != 1) continue;
            (long Constructor, long Extractor) addresses;
            try
            {
                addresses = ValidateHooks(decoded, templateConstructor, templateExtractor);
            }
            catch (FormatException error)
            {
                report?.Invoke($"Candidate refused: {error.Message}");
                continue;
            }
            validated++;
            var print = HookPrint(decoded, addresses);
            if (chosenPrint is null)
            {
                chosen = (decoded, addresses, bank, count, stride);
                chosenPrint = print;
            }
            else if (print != chosenPrint)
            {
                throw new FormatException("Expected one fully validated discovery; validated candidates disagree on the hook.");
            }
        }
        if (chosen is null)
            throw new FormatException("Expected one fully validated discovery; found 0.");
        if (validated > 1)
            report?.Invoke($"{validated} validated candidates give the same hook; using bank=0x{chosen.Value.Bank:x}, keys={chosen.Value.Count}, stride={chosen.Value.Stride}.");
        var (decodedFinal, addressesFinal, bankFinal, countFinal, strideFinal) = chosen.Value;
        var plain = new ThinMachO(decodedFinal);
        var (initvm, initoff, initsize, _) = macho.Sections[("__DATA_CONST", "__mod_init_func")];
        long first = (long)BinaryPrimitives.ReadUInt64LittleEndian(source.Span.Slice((int)initoff, 8));
        long second = (long)BinaryPrimitives.ReadUInt64LittleEndian(source.Span.Slice((int)initoff + 8, 8));
        // the initializer order must reference the original text section
        if (first != macho.Sections[("__TEXT", "__INIT1")].Address || !(textvm <= second && second < textvm + length) || initsize % 8 != 0)
            throw new FormatException("Unsupported initializer order.");
        var evidence = new Evidence(
            SourceArm64Sha256: Convert.ToHexString(SHA256.HashData(source.Span)).ToLowerInvariant(),
            DecodedSha256: Convert.ToHexString(SHA256.HashData(decodedFinal)).ToLowerInvariant(),
            TextOffset: text,
            TextSize: length,
            BankOffset: bankFinal,
            BankCount: countFinal,
            KeyStride: strideFinal,
            Constructor: addressesFinal.Constructor,
            Extractor: addressesFinal.Extractor,
            FirstInit: first,
            SecondInit: second,
            InitArray: initvm,
            InitCount: initsize / 8);
        report?.Invoke("Unique constructor, extractor, authorized call and literal checks passed.");
        return (decodedFinal, evidence);
    }

    /// <summary>What the hook is built from for one decoded text: the constructor and extractor addresses and the bytes <see cref="Header"/> pins.</summary>
    internal static string HookPrint(byte[] decoded, (long Constructor, long Extractor) addresses)
    {
        var plain = new ThinMachO(decoded);
        var bytes = plain.Content(addresses.Constructor, 748).Concat(plain.Content(addresses.Extractor, 180)).ToArray();
        return $"{addresses.Constructor:x}/{addresses.Extractor:x}/{Convert.ToHexString(SHA256.HashData(bytes))}";
    }

    public static string EvidenceToJson(Evidence evidence)
    {
        var record = new Dictionary<string, object?>
        {
            ["source_arm64_sha256"] = evidence.SourceArm64Sha256,
            ["decoded_sha256"] = evidence.DecodedSha256,
            ["text_offset"] = evidence.TextOffset,
            ["text_size"] = evidence.TextSize,
            ["bank_offset"] = evidence.BankOffset,
            ["bank_count"] = evidence.BankCount,
            ["key_stride"] = evidence.KeyStride,
            ["constructor"] = evidence.Constructor,
            ["extractor"] = evidence.Extractor,
            ["first_init"] = evidence.FirstInit,
            ["second_init"] = evidence.SecondInit,
            ["init_array"] = evidence.InitArray,
            ["init_count"] = evidence.InitCount,
            ["runtime_acceptance"] = evidence.RuntimeAcceptance,
            ["discovery_family"] = evidence.DiscoveryFamily,
        };
        return System.Text.Json.JsonSerializer.Serialize(record, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    public static Evidence EvidenceFromJson(string text)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        var root = doc.RootElement;
        return new Evidence(
            SourceArm64Sha256: root.GetProperty("source_arm64_sha256").GetString()!,
            DecodedSha256: root.GetProperty("decoded_sha256").GetString()!,
            TextOffset: root.GetProperty("text_offset").GetInt64(),
            TextSize: root.GetProperty("text_size").GetInt64(),
            BankOffset: root.GetProperty("bank_offset").GetInt64(),
            BankCount: root.GetProperty("bank_count").GetInt64(),
            KeyStride: root.GetProperty("key_stride").GetInt64(),
            Constructor: root.GetProperty("constructor").GetInt64(),
            Extractor: root.GetProperty("extractor").GetInt64(),
            FirstInit: root.GetProperty("first_init").GetInt64(),
            SecondInit: root.GetProperty("second_init").GetInt64(),
            InitArray: root.GetProperty("init_array").GetInt64(),
            InitCount: root.GetProperty("init_count").GetInt64(),
            RuntimeAcceptance: root.GetProperty("runtime_acceptance").GetString()!,
            DiscoveryFamily: root.GetProperty("discovery_family").GetString()!);
    }

    /// <summary>The client-profile.h the hook compiles against: exact runtime fingerprints, generated from the discovered evidence.</summary>
    public static string Header(ReadOnlyMemory<byte> source, byte[] decoded, Evidence evidence)
    {
        var original = new ThinMachO(source);
        var plain = new ThinMachO(decoded);
        var values = new (string Key, ulong Value)[]
        {
            ("IMAGE_BASE", 0x100000000),
            ("FIRST_INIT", (ulong)evidence.FirstInit),
            ("SECOND_INIT", (ulong)evidence.SecondInit),
            ("INIT_ARRAY", (ulong)evidence.InitArray),
            ("INIT_COUNT", (ulong)evidence.InitCount),
            ("CONSTRUCTOR", (ulong)evidence.Constructor),
            ("EXTRACTOR", (ulong)evidence.Extractor),
            ("AUTHORIZED_RETURN", (ulong)(evidence.Constructor + 0x120)),
            ("NCMDS", original.Ncmds),
            ("SIZEOFCMDS", original.Sizeofcmds),
        };
        var arrays = new (string Key, byte[] Bytes)[]
        {
            ("UUID", original.Uuid),
            ("FIRST_INIT_BYTES", original.Content(evidence.FirstInit, 32)),
            ("CONSTRUCTOR_BYTES", plain.Content(evidence.Constructor, 748)),
            ("EXTRACTOR_BYTES", plain.Content(evidence.Extractor, 180)),
        };
        var lines = new List<string> { "// Automatically discovered; exact runtime fingerprints remain mandatory.", "#include <stdint.h>" };
        lines.AddRange(values.Select(v => $"#define PROFILE_{v.Key} UINT64_C(0x{v.Value:x})"));
        lines.AddRange(arrays.Select(a => $"static const unsigned char PROFILE_{a.Key}[] = {{{string.Join(",", a.Bytes.Select(x => $"0x{x:x2}"))}}};"));
        return string.Join("\n", lines) + "\n";
    }
}
