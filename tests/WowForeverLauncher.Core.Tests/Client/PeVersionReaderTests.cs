using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class PeVersionReaderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsStringTableVersions(bool pe32Plus)
    {
        using var dir = new TempDir();
        var exe = dir.Combine("Wow.exe");
        FakePe.Write(exe, "1.60.1.70888", "1.60.1.70888 (release)", new Version(1, 60, 1, 70888), pe32Plus);
        var v = PeVersionReader.Read(exe);
        Assert.NotNull(v);
        Assert.Equal("1.60.1.70888", v.FileVersion);
        Assert.Equal("1.60.1.70888 (release)", v.ProductVersion);
        Assert.Equal(new Version(1, 60, 1, 70888 & 0xFFFF), v.FixedFileVersion);
        Assert.Equal("1.60.1.70888", v.Display);
    }

    [Fact]
    public void FixedVersionIsNotShownBecauseItCutsBuildsAbove65535()
    {
        using var dir = new TempDir();
        var exe = dir.Combine("Wow.exe");
        FakePe.Write(exe, null, null, new Version(1, 60, 1, 7075));
        var v = PeVersionReader.Read(exe);
        Assert.Equal(new Version(1, 60, 1, 7075), v?.FixedFileVersion);
        Assert.Null(v?.Display);
        FakePe.Write(exe, null, "1.60.1.70755", new Version(1, 60, 1, 5219));
        Assert.Equal("1.60.1.70755", PeVersionReader.Read(exe)?.Display);
    }

    [Fact]
    public void NullForMissingNonPeAndTruncatedFiles()
    {
        using var dir = new TempDir();
        Assert.Null(PeVersionReader.Read(dir.Combine("none.exe")));
        File.WriteAllText(dir.Combine("text.exe"), "not an executable at all, just text, long enough to pass the DOS header size........");
        Assert.Null(PeVersionReader.Read(dir.Combine("text.exe")));
        var good = FakePe.Build("1.60.1.70888");
        File.WriteAllBytes(dir.Combine("cut.exe"), good[..0x210]);
        Assert.Null(PeVersionReader.Read(dir.Combine("cut.exe")));
    }

    [Fact]
    public void NullForAPeWithoutVersionResource()
    {
        using var dir = new TempDir();
        var bytes = FakePe.Build("1.0.0.1");
        BitConverter.GetBytes(0u).CopyTo(bytes, 0x58 + 112 + 16); // no resource directory
        File.WriteAllBytes(dir.Combine("plain.exe"), bytes);
        Assert.Null(PeVersionReader.Read(dir.Combine("plain.exe")));
    }
}
