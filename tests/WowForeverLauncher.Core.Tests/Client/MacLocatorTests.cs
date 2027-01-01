using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class MacLocatorTests
{
    private static string Bottle(string home, string front, string name)
    {
        var drive = Path.Combine(home, front, name, "drive_c");
        Directory.CreateDirectory(drive);
        return drive;
    }

    [Fact]
    public void MacSearchesTheApplicationsFoldersAndTheWinePrefixesOfEveryFrontEnd()
    {
        using var dir = new TempDir();
        var home = dir.Combine("Users", "me");
        var wine = Path.Combine(home, ".wine", "drive_c");
        Directory.CreateDirectory(wine);
        var crossOverB = Bottle(home, Path.Combine("Library", "Application Support", "CrossOver", "Bottles"), "Windows 10 64-bit");
        var crossOverA = Bottle(home, Path.Combine("Library", "Application Support", "CrossOver", "Bottles"), "Another");
        var whisky = Bottle(home, Path.Combine("Library", "Containers", "com.isaacmarovitz.Whisky", "Bottles"), "5B7C0E4A-1C2D-4E5F-8A9B-0C1D2E3F4A5B");
        var games = Path.Combine(home, "Games");
        var userApps = Path.Combine(home, "Applications");
        var mine = dir.Combine("mine");
        var volume = dir.Combine("volume");
        foreach (var d in new[] { games, userApps, mine, volume, dir.Combine("Applications") })
            Directory.CreateDirectory(d);

        var locator = new UnixClientLocator([mine], null, null, null, home, () => [volume], macOS: true, applicationsRoot: dir.Combine("Applications"));
        var roots = locator.SearchRoots();
        var paths = roots.Select(r => r.Path).ToList();

        Assert.Equal([mine, home, games], paths.Take(3));
        Assert.Contains(userApps, paths);
        Assert.Contains(dir.Combine("Applications"), paths);
        Assert.DoesNotContain("/Applications", paths);   // the real one is never searched when another is given
        Assert.Contains(wine, paths);
        Assert.Equal(3, roots.Single(r => r.Path == wine).MaxDepth);
        // bottles in a fixed order, each searched from its C: drive
        Assert.True(paths.IndexOf(crossOverA) < paths.IndexOf(crossOverB));
        Assert.True(paths.IndexOf(crossOverB) < paths.IndexOf(whisky));
        Assert.Contains(volume, paths);
        Assert.Equal(1, roots.Single(r => r.Path == home).MaxDepth);
        // no walk over the whole startup disk, none of the Linux places
        Assert.DoesNotContain("/", paths);
        Assert.DoesNotContain("/opt", paths);
        Assert.DoesNotContain("/mnt", paths);
        Assert.DoesNotContain(Path.Combine(home, "Desktop"), paths);   // folders that do not exist are left out
    }

    [Fact]
    public void MacNeverEntersTheSystemFoldersOrAWinePrefixWindowsFolder()
    {
        var skipped = new UnixClientLocator([], macOS: true).SkippedFolders;
        foreach (var name in new[] { "System", "Library", "private", "usr", "var", "bin", "sbin", "dev", "cores", "windows", "node_modules" })
            Assert.Contains(name, skipped);
        Assert.DoesNotContain("proc", skipped);
        Assert.DoesNotContain("Games", skipped);

        var linux = new UnixClientLocator([]).SkippedFolders;
        Assert.Contains("proc", linux);
        Assert.DoesNotContain("windows", linux);
    }

    [Fact]
    public void MacFindsAClientInACrossOverBottleAndSkipsTheBottlesWindowsFolder()
    {
        using var dir = new TempDir();
        var home = dir.Combine("Users", "me");
        var drive = Bottle(home, Path.Combine("Library", "Application Support", "CrossOver", "Bottles"), "wow");
        var game = Path.Combine(drive, "Program Files (x86)", "World of Warcraft");
        ClientFixture.MakeClient(game, ("wowf", "1.60.1.70888", ""));
        // a decoy in C:\windows must not be walked
        ClientFixture.MakeClient(Path.Combine(drive, "windows", "World of Warcraft"), ("wowf", "1.60.1.70888", ""));

        var locator = new UnixClientLocator([], null, null, null, home, () => [], macOS: true, applicationsRoot: dir.Combine("Applications"));
        var finder = new GameDirectoryFinder(ClientFixture.Catalog(dir.Combine("config"), "70888"), locator, dir.Combine("config"));
        var found = finder.FindClients([], TimeSpan.FromSeconds(20)).Select(c => c.Dir).ToList();

        Assert.Equal([game], found);
    }

    [Fact]
    public void SameFolderIgnoresCaseOnWindowsAndMacOnly()
    {
        var same = SavedClient.SameDir("/Users/Me/Games/WoW/", "/users/me/games/wow");
        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), same);
        Assert.True(SavedClient.SameDir("/Users/me/Games/WoW/", "/Users/me/Games/WoW"));
        Assert.False(SavedClient.SameDir("/Users/me/Games/WoW", "/Users/me/Games/Other"));
    }
}
