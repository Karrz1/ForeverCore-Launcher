using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using WowForeverLauncher.Core.Client.Mac;

namespace WowForeverLauncher.Core.Tests.Client.Mac;

/// <summary>
/// The offline discovery over a small made-up ARM64 image encoded the way the client's unpacker is (no client file in the tests):
/// the right key bank is found and validated, and a candidate whose hook does not validate is refused.
/// </summary>
public sealed class MacClientDiscoveryTests
{
    private const long Base = 0x100000000;
    private const int TextOff = 0x4000, TextLen = 0x40000, Init1Off = 0x44000, ConstOff = 0x45000, ConstLen = 0x20000,
        DataOff = 0x65000, FileLen = 0x66000, CtorAt = 0x30000, ExtAt = 0x32000;

    private static (byte[] Ctor, byte[] Ext) Templates()
    {
        var path = Path.Combine(FindRepo(), "src", "WowForeverLauncher.Core", "Resources", "mac-client", "hook-template.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return (Convert.FromHexString(doc.RootElement.GetProperty("constructor").GetString()!),
            Convert.FromHexString(doc.RootElement.GetProperty("extractor").GetString()!));
    }

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "WowForeverLauncher.Core")))
            dir = dir.Parent;
        return dir!.FullName;
    }

    private static uint W(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));
    private static void Put(byte[] b, int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), v);
    private static void Put64(byte[] b, int o, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(o), v);

    private static uint Adrp(uint keep, long pc, long target)
    {
        long imm = ((target & ~4095L) - (pc & ~4095L)) >> 12;
        return (keep & 0x9f00001f) | (uint)((imm & 3) << 29) | (uint)(((imm >> 2) & 0x7ffff) << 5);
    }

    private static uint Lo12(uint keep, long target, int scale) => (keep & 0xffc003ff) | (uint)(((target & 4095) / scale) << 10);

    private static void Name(byte[] b, int o, string s) => Encoding.ASCII.GetBytes(s).CopyTo(b, o);

    private static void Section(byte[] b, int o, string sect, string seg, long addr, long size, int off)
    {
        Name(b, o, sect); Name(b, o + 16, seg); Put64(b, o + 32, (ulong)addr); Put64(b, o + 40, (ulong)size); Put(b, o + 48, (uint)off);
    }

    private static void Segment(byte[] b, int o, string name, long vm, long off, long len, uint nsect)
    {
        Put(b, o, 0x19); Put(b, o + 4, 72 + 80 * nsect); Name(b, o + 8, name);
        Put64(b, o + 24, (ulong)vm); Put64(b, o + 32, (ulong)len); Put64(b, o + 40, (ulong)off); Put64(b, o + 48, (ulong)len); Put(b, o + 64, nsect);
    }

    private static void Block(ReadOnlySpan<byte> src, Span<byte> dst, ReadOnlySpan<byte> key, ulong salt)
    {
        var s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        int j = 0;
        for (int i = 0; i < 256; i++) { j = (j + s[i] + (key[i] ^ (byte)(salt >> ((i & 7) * 8)))) & 255; (s[i], s[j]) = (s[j], s[i]); }
        j = 0;
        for (int k = 0; k < src.Length; k++) { int i = (k + 1) & 255; byte prior = s[i]; j = (j + prior) & 255; (s[i], s[j]) = (s[j], s[i]); dst[k] = (byte)(src[k] ^ prior); }
    }

    /// <summary>The image: plain text with the two hook functions, encoded with <paramref name="count"/> keys of <paramref name="stride"/> bytes.</summary>
    private static (byte[] Image, byte[] Plain) Build(int count, int stride, bool breakExtractor = false)
    {
        var (ctor, ext) = Templates();
        var rng = new Random(71619);
        var b = new byte[FileLen];
        rng.NextBytes(b.AsSpan(TextOff, TextLen));
        for (int p = TextOff; p < TextOff + TextLen; p += 32) Put(b, p, 0xd65f03c0);   // RET every 32 bytes
        Convert.FromHexString("fd7bbfa9fd030091").CopyTo(b, TextOff);
        long ctorVm = Base + TextOff + CtorAt, extVm = Base + TextOff + ExtAt;
        long guard = Base + DataOff + 0x200, literal = Base + DataOff + 0x100, other = Base + DataOff + 0x300;
        ctor = (byte[])ctor.Clone(); ext = (byte[])ext.Clone();
        for (int n = 0; n < ctor.Length; n += 4)
            if ((W(ctor, n) & 0xfc000000) == 0x94000000)
                Put(ctor, n, 0x94000000 | (n == 0x11c ? (uint)(((extVm - (ctorVm + n)) / 4) & 0x3ffffff) : 0));
        for (int n = 0; n < ext.Length; n += 4)
            if ((W(ext, n) & 0xfc000000) == 0x94000000) Put(ext, n, 0x94000000);
        void Pair(int n, long target, int scale) { Put(ctor, n, Adrp(W(ctor, n), ctorVm + n, target)); Put(ctor, n + 4, Lo12(W(ctor, n + 4), target, scale)); }
        Pair(0x20, guard, 8); Pair(0x2b4, guard, 8); Pair(0x3c, literal, 16);
        foreach (var n in new[] { 0x1ac, 0x220, 0x274, 0x29c }) Pair(n, other, 1);
        if (breakExtractor) ext[8] ^= 0xff;
        ctor.CopyTo(b, TextOff + CtorAt); ext.CopyTo(b, TextOff + ExtAt);
        Convert.FromHexString("00000000000000000f00000000000080").CopyTo(b, DataOff + 0x100);
        // the key bank, referenced by an ADRP/ADD pair in the first initializer
        rng.NextBytes(b.AsSpan(ConstOff, ConstLen));
        int bank = ConstOff + 0x800;
        Put(b, Init1Off, Adrp(0x90000008, Base + Init1Off, Base + bank));
        Put(b, Init1Off + 4, 0x91000000 | (uint)((bank & 4095) << 10) | (8 << 5) | 8);
        Put64(b, DataOff, (ulong)(Base + Init1Off)); Put64(b, DataOff + 8, (ulong)(Base + TextOff + 0x100));
        // header and load commands
        Put(b, 0, 0xfeedfacf); Put(b, 4, 0x100000c); Put(b, 8, 0); Put(b, 12, 2);
        int c = 32;
        Put(b, c, 0x1b); Put(b, c + 4, 24); rng.NextBytes(b.AsSpan(c + 8, 16)); c += 24;
        Segment(b, c, "__TEXT", Base, 0, DataOff, 3);
        Section(b, c + 72, "__text", "__TEXT", Base + TextOff, TextLen, TextOff);
        Section(b, c + 152, "__INIT1", "__TEXT", Base + Init1Off, 0x100, Init1Off);
        Section(b, c + 232, "__const", "__TEXT", Base + ConstOff, ConstLen, ConstOff);
        c += 72 + 240;
        Segment(b, c, "__DATA_CONST", Base + DataOff, DataOff, FileLen - DataOff, 1);
        Section(b, c + 72, "__mod_init_func", "__DATA_CONST", Base + DataOff, 16, DataOff);
        c += 152;
        Put(b, 16, 3); Put(b, 20, (uint)(c - 32));
        var plain = (byte[])b.Clone();
        // encode the text the way the unpacker decodes it
        ulong salt = 0;
        for (int p = TextOff; p < TextOff + TextLen; p += 4096)
        {
            int keyPos = bank + (p % count) * stride;
            Block(plain.AsSpan(p, 4096), b.AsSpan(p, 4096), plain.AsSpan(keyPos, 256), salt);
            salt = 0xcbf29ce484222325;
            for (int i = 0; i < 4096; i++) salt = (salt ^ plain[p + i]) * 0x100000001b3;
        }
        return (b, plain);
    }

    [TemplateFact]
    public void The_encoded_image_is_decoded_and_its_hook_found()
    {
        var (image, plain) = Build(count: 3, stride: 300);
        var (ctor, ext) = Templates();
        var lines = new List<string>();
        var (decoded, evidence) = MacClientDiscovery.Discover(image, ctor, ext, lines.Add);
        Assert.Equal(plain.AsSpan(TextOff, TextLen).ToArray(), decoded.AsSpan(TextOff, TextLen).ToArray());
        Assert.Equal(Base + TextOff + CtorAt, evidence.Constructor);
        Assert.Equal(Base + TextOff + ExtAt, evidence.Extractor);
        Assert.Equal(3, evidence.BankCount);
        Assert.Equal(300, evidence.KeyStride);
        Assert.Contains(lines, l => l.Contains("checks passed"));
    }

    [TemplateFact]
    public void A_candidate_whose_hook_does_not_validate_is_refused()
    {
        var (image, _) = Build(count: 3, stride: 300, breakExtractor: true);
        var (ctor, ext) = Templates();
        var error = Assert.Throws<FormatException>(() => MacClientDiscovery.Discover(image, ctor, ext));
        Assert.Contains("found 0", error.Message);
    }

    [TemplateFact]
    public void The_limit_covers_the_19_candidates_seen_on_71619()
    {
        Assert.InRange(MacClientDiscovery.MaxCandidates, 19, 1024);
    }
}

/// <summary>Skipped when hook-template.json is not in this checkout (src/WowForeverLauncher.Core/Resources/mac-client/README.md).</summary>
public sealed class TemplateFactAttribute : FactAttribute
{
    public TemplateFactAttribute()
    {
        if (typeof(WowForeverLauncher.Core.Client.Mac.MacClientDiscovery).Assembly
            .GetManifestResourceInfo("WowForeverLauncher.Core.Resources.mac-client.hook-template.json") is null)
            Skip = "hook-template.json is not in this checkout";
    }
}
