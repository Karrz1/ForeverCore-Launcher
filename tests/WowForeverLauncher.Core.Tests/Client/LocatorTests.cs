using System.Text;
using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class LocatorTests
{
    /// <summary>A protobuf-ish string field: length (one byte, or a two-byte varint), then the text, as Battle.net writes install paths.</summary>
    internal static byte[] Field(string text, bool twoByteLength = false)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var result = new List<byte> { 0x0A };
        if (twoByteLength)
        {
            result.Add((byte)(0x80 | (bytes.Length & 0x7F)));
            result.Add((byte)(bytes.Length >> 7));
        }
        else
        {
            result.Add((byte)bytes.Length);
        }
        result.AddRange(bytes);
        return [.. result];
    }

    [Fact]
    public void ProductDbPathsAreFoundBetweenOtherBytes()
    {
        var data = new List<byte> { 0x08, 0x01, 0x12 };
        data.AddRange(Field(@"C:\Program Files (x86)\World of Warcraft"));
        data.AddRange([0x1A, 0xFF, 0x00]);
        data.AddRange(Field("Z:/data/World of Warcraft"));
        data.AddRange(Field("D:/" + new string('x', 200), twoByteLength: true));
        data.AddRange(Encoding.ASCII.GetBytes("a:b c:/"));
        var paths = BattleNetProductDb.ExtractPaths(data.ToArray());
        Assert.Equal(@"C:\Program Files (x86)\World of Warcraft", paths[0]);
        Assert.Equal("Z:/data/World of Warcraft", paths[1]);
        Assert.Equal(3 + 200, paths[2].Length);
        Assert.Equal(3, paths.Count);
        Assert.Empty(BattleNetProductDb.ExtractPaths([]));
        Assert.Empty(BattleNetProductDb.ReadPaths("/nonexistent/product.db"));
    }

    [Fact]
    public void LinuxLocatorMapsProductDbPathsWithTheGivenMapperOrOnlyTheRootDrive()
    {
        using var dir = new TempDir();
        var db = new List<byte>();
        db.AddRange(Field(@"C:\Program Files (x86)\World of Warcraft"));
        db.AddRange(Field("Z:/data/World of Warcraft"));
        db.AddRange(Field(@"Z:\games\wow"));
        var file = dir.Combine("product.db");
        File.WriteAllBytes(file, db.ToArray());

        var plain = new UnixClientLocator([], productDbFiles: [file, dir.Combine("missing.db")], home: dir.Path);
        Assert.Equal(["/data/World of Warcraft", "/games/wow"], plain.BattleNetProductPaths());

        var mapped = new UnixClientLocator([], productDbFiles: [file], mapWindowsPath: p => p.StartsWith("C:") ? "/mapped/" + Path.GetFileName(p.Replace('\\', '/')) : null, home: dir.Path);
        Assert.Equal(["/mapped/World of Warcraft"], mapped.BattleNetProductPaths());
    }

    [Fact]
    public void LinuxLocatorUsesUserFoldersExtraRootsAndGenericPlaces()
    {
        using var dir = new TempDir();
        var home = dir.Combine("home", "bob");
        var games = Path.Combine(home, "Games");
        Directory.CreateDirectory(games);
        var mine = dir.Combine("mine");
        var extra = dir.Combine("extra");
        var mount = dir.Combine("mount");
        foreach (var d in new[] { mine, extra, mount })
            Directory.CreateDirectory(d);

        var locator = new UnixClientLocator([mine, " "], [extra, dir.Combine("not-there")], null, null, home, () => [mount]);
        Assert.Equal([mine, extra], locator.InstalledPaths());
        var roots = locator.SearchRoots();
        Assert.Equal([mine, extra, home, games], roots.Take(4).Select(r => r.Path));
        Assert.Equal(1, roots.Single(r => r.Path == home).MaxDepth);
        Assert.Equal(3, roots.Single(r => r.Path == extra).MaxDepth);
        Assert.Contains(mount, roots.Select(r => r.Path));
        Assert.Contains("/", roots.Select(r => r.Path));
        Assert.DoesNotContain(Path.Combine(home, "Desktop"), roots.Select(r => r.Path));
        foreach (var system in new[] { "proc", "sys", "run" })
            Assert.Contains(system, locator.SkippedFolders);
    }

    [Fact]
    public void WindowsLocatorTakesWorldOfWarcraftUninstallEntries()
    {
        using var mine = new TempDir();
        var locator = new WindowsClientLocator([mine.Path],
            () => [("Battle.net", @"C:\Battle.net"), ("World of Warcraft", @"D:\Games\WoW"), ("world of warcraft Classic", ""), ("Other", @"E:\x")]);
        Assert.Equal([mine.Path, @"D:\Games\WoW"], locator.InstalledPaths());
        Assert.Contains("windows", locator.SkippedFolders);
        Assert.Contains(locator.SearchRoots(), r => r.Path == mine.Path && r.MaxDepth == 3);
    }

    [Fact]
    public void CreatePicksTheLocatorOfThePlatform() =>
        Assert.IsType<UnixClientLocator>(OperatingSystem.IsLinux() ? IClientLocator.Create() : new UnixClientLocator([]));
}
