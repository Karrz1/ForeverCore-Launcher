using System.Buffers.Binary;

namespace WowForeverLauncher.App.Mac;

/// <summary>The CPU slices of a Mach-O file.</summary>
[Flags]
internal enum MachOSlices
{
    None = 0,
    X86_64 = 1,
    Arm64 = 2,
}

/// <summary>
/// Reads which CPUs a macOS program was built for from its header, so the Wine presets can say "<c>arch -x86_64</c>" exactly for the
/// programs that only exist for Intel (Wine builds for Rosetta 2) and leave universal or arm64 ones and shell scripts alone.
/// </summary>
internal static class MachO
{
    private const uint ThinMagic64 = 0xFEEDFACF, FatMagic = 0xCAFEBABE, FatMagic64 = 0xCAFEBABF;
    private const uint CpuX86_64 = 0x01000007, CpuArm64 = 0x0100000C;

    /// <summary>The slices of the file at <paramref name="path"/>; <see cref="MachOSlices.None"/> for a script, a missing file or anything else.</summary>
    public static MachOSlices Slices(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> head = stackalloc byte[8 + 16 * 32];
            return Parse(head[..file.Read(head)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return MachOSlices.None;
        }
    }

    /// <summary>Parses the first bytes of a file: a thin 64-bit Mach-O (little-endian) or a fat archive of them (big-endian header, 32 or 64-bit offsets).</summary>
    public static MachOSlices Parse(ReadOnlySpan<byte> head)
    {
        if (head.Length < 8)
            return MachOSlices.None;
        if (BinaryPrimitives.ReadUInt32LittleEndian(head) == ThinMagic64)
            return Slice(BinaryPrimitives.ReadUInt32LittleEndian(head[4..]));

        var magic = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (magic is not (FatMagic or FatMagic64))
            return MachOSlices.None;
        // a Java class file starts with the same bytes; its "count" is the class version (45 and up), far above any real archive
        var count = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
        int entry = magic == FatMagic ? 20 : 32;
        var slices = MachOSlices.None;
        for (int i = 0, at = 8; i < count && i < 16 && at + 4 <= head.Length; i++, at += entry)
            slices |= Slice(BinaryPrimitives.ReadUInt32BigEndian(head[at..]));
        return slices;
    }

    private static MachOSlices Slice(uint cpu) => cpu switch
    {
        CpuX86_64 => MachOSlices.X86_64,
        CpuArm64 => MachOSlices.Arm64,
        _ => MachOSlices.None,
    };

    /// <summary>The program only has Intel code, so on Apple Silicon it runs through Rosetta 2 and wants <c>arch -x86_64</c> in front.</summary>
    public static bool NeedsRosetta(string path) => Slices(path) == MachOSlices.X86_64;
}
