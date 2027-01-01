using WowForeverLauncher.Core.Tests.Server;
using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

/// <summary>A native macOS client as Battle.net lays it out in /Applications/World of Warcraft, built from fake files.</summary>
internal static class MacClientFixture
{
    public const string Exe = "World of Warcraft.app/Contents/MacOS/World of Warcraft";

    public const string Plist = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
        	<key>CFBundleExecutable</key>
        	<string>World of Warcraft</string>
        	<key>CFBundleShortVersionString</key>
        	<string>1.60.1</string>
        	<key>CFBundleVersion</key>
        	<string>1.60.1.70938</string>
        	<key>LSMinimumSystemVersion</key>
        	<string>11.0</string>
        </dict>
        </plist>
        """;

    /// <summary>The install root (<c>.build.info</c>, <c>_forever_/World of Warcraft.app</c>); returns the root.</summary>
    public static string Make(string root, string version = "1.60.1.70938", string? plist = Plist, bool executable = true)
    {
        var forever = Path.Combine(root, "_forever_");
        var macOs = Path.Combine(forever, "World of Warcraft.app", "Contents", "MacOS");
        Directory.CreateDirectory(macOs);
        File.WriteAllLines(Path.Combine(root, ".build.info"), [ClientFixture.Header, $"eu|1||{version}|wowf"]);
        File.WriteAllText(Path.Combine(forever, ".flavor.info"), "Product Flavor!STRING:0\nwowf\n");
        var program = Path.Combine(macOs, "World of Warcraft");
        File.WriteAllBytes(program, [0xCF, 0xFA, 0xED, 0xFE]);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(program, executable ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (plist is not null)
            File.WriteAllText(Path.Combine(forever, "World of Warcraft.app", "Contents", "Info.plist"), plist);
        return root;
    }
}

public class MacClientTests
{
    [Fact]
    public void TheForeverLayoutHasTheAppProgramAndClassicBetaOnlyTheWindowsOne()
    {
        Assert.Equal(MacClientFixture.Exe, ClientLayout.Forever.MacExe);
        Assert.Equal("Wow.exe", ClientLayout.Forever.Exe);
        Assert.Null(ClientLayout.ClassicBeta.MacExe);
        Assert.True(ClientLayout.IsMacProgram(MacClientFixture.Exe));
        Assert.True(ClientLayout.IsMacProgram(@"World of Warcraft.app\Contents\MacOS\World of Warcraft"));
        Assert.False(ClientLayout.IsMacProgram("Wow.exe"));
    }

    [Fact]
    public void FindProgramTakesTheProgramThatFitsTheSystemFirstAndTheOtherOneAfterIt()
    {
        using var dir = new TempDir();
        var forever = Path.Combine(MacClientFixture.Make(dir.Combine("mac")), "_forever_");
        Assert.Equal(MacClientFixture.Exe, ClientLayout.Forever.FindProgram(forever, macFirst: true));
        Assert.Equal(MacClientFixture.Exe, ClientLayout.Forever.FindProgram(forever, macFirst: false));   // nothing else there
        Assert.Null(ClientLayout.ClassicBeta.FindProgram(forever, macFirst: true));

        File.WriteAllBytes(Path.Combine(forever, "Wow.exe"), [1]);
        Assert.Equal(MacClientFixture.Exe, ClientLayout.Forever.FindProgram(forever, macFirst: true));
        Assert.Equal("Wow.exe", ClientLayout.Forever.FindProgram(forever, macFirst: false));
        Assert.Null(ClientLayout.Forever.FindProgram(dir.Combine("empty"), macFirst: true));
    }

    [MacFact]   // POSIX paths: only meaningful on a Mac
    public void TheInstallRootTheFlavorFolderAndTheAppAllNameTheSameGameFolder()
    {
        using var dir = new TempDir();
        var root = MacClientFixture.Make(dir.Combine("World of Warcraft"));
        var forever = Path.Combine(root, "_forever_");
        var catalog = ClientFixture.Catalog(dir.Combine("cfg"), "70938");

        foreach (var given in new[] { root, root + "/", forever, Path.Combine(forever, "World of Warcraft.app") })
        {
            var game = ClientBuildInfo.GameDirIn(given, catalog);
            Assert.True(game is not null, given);
            Assert.Equal(forever, game.Dir);
            Assert.Equal(MacClientFixture.Exe, game.Exe);
            Assert.Equal(Path.Combine(forever, MacClientFixture.Exe), game.ExePath);
            Assert.Equal("1.60.1.70938", game.Version);
            Assert.Equal(0, ClientBuildInfo.DirRank(given, catalog));
            Assert.Equal(root, ClientBuildInfo.ClientBase(given));
        }
    }

    [Fact]
    public void TheVersionFallsBackToTheBuildInfoWhenThePlistIsMissingOrUnreadable()
    {
        using var dir = new TempDir();
        var noPlist = MacClientFixture.Make(dir.Combine("a"), plist: null);
        Assert.Equal("1.60.1.70938", ClientBuildInfo.GameDirIn(noPlist, ClientFixture.Catalog(dir.Combine("cfg"), "70938"))!.Version);

        var broken = MacClientFixture.Make(dir.Combine("b"), version: "1.60.1.70888", plist: "<plist><dict>");
        Assert.Equal("1.60.1.70888", ClientBuildInfo.GameDirIn(broken, ClientFixture.Catalog(dir.Combine("cfg"), "70888"))!.Version);
    }

    [Fact]
    public void ProductsListTheNativeClientsGameFolder()
    {
        using var dir = new TempDir();
        var root = MacClientFixture.Make(dir.Combine("World of Warcraft"));
        var product = Assert.Single(ClientBuildInfo.Products(root));
        Assert.Equal("wowf", product.Product);
        Assert.Equal(70938, product.Build);
        Assert.Equal(Path.Combine(root, "_forever_"), product.Dir);
        Assert.Equal(Path.Combine(root, "_forever_"), Assert.Single(ClientBuildInfo.Products(Path.Combine(root, "_forever_"))).Dir);
    }

    [Fact]
    public void TheBundleVersionComesFromTheXmlPlist()
    {
        using var dir = new TempDir();
        var app = Path.Combine(dir.Path, "A.app");
        Directory.CreateDirectory(Path.Combine(app, "Contents"));
        Assert.Null(AppBundleVersion.Read(app));

        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"), MacClientFixture.Plist);
        Assert.Equal("1.60.1.70938", AppBundleVersion.Read(app));

        Assert.Equal("1.2", AppBundleVersion.Parse("<plist><dict><key>CFBundleShortVersionString</key><string>1.2</string></dict></plist>"));
        Assert.Null(AppBundleVersion.Parse("<plist><dict><key>CFBundleVersion</key><integer>3</integer></dict></plist>"));
        Assert.Null(AppBundleVersion.Parse("<plist><dict><key>Other</key><string>x</string></dict></plist>"));
        Assert.Null(AppBundleVersion.Parse("not xml"));
        Assert.Null(AppBundleVersion.Parse(""));
    }

    [Fact]
    public void ABinaryPlistIsConvertedByTheGivenConverter()
    {
        using var dir = new TempDir();
        var app = Path.Combine(dir.Path, "A.app");
        Directory.CreateDirectory(Path.Combine(app, "Contents"));
        var plist = Path.Combine(app, "Contents", "Info.plist");
        File.WriteAllBytes(plist, "bplist00\u0001\u0002"u8.ToArray());

        string? asked = null;
        Assert.Equal("1.60.1.70938", AppBundleVersion.Read(app, path => { asked = path; return MacClientFixture.Plist; }));
        Assert.Equal(plist, asked);
        Assert.Null(AppBundleVersion.Read(app, _ => null));
    }

    private static UnixClientLocator Mac(TempDir dir, string home) =>
        new([], null, null, null, home, () => [], macOS: true, applicationsRoot: dir.Combine("Applications"));

    [Fact]
    public void TheSearchFindsTheNativeClientOnceAndNeverTheSignedCopyOfTheApp()
    {
        using var dir = new TempDir();
        var home = dir.Combine("Users", "me");
        Directory.CreateDirectory(home);
        var root = MacClientFixture.Make(dir.Combine("Applications", "World of Warcraft"));
        var finder = new GameDirectoryFinder(ClientFixture.Catalog(dir.Combine("cfg"), "70938"), Mac(dir, home), dir.Combine("cfg"));

        var found = finder.FindClients([], TimeSpan.FromSeconds(20)).Select(c => c.Dir).ToList();
        Assert.Equal([root], found);

        // a client the player moved into another folder of Applications, and one in ~/Games
        var other = MacClientFixture.Make(dir.Combine("Applications", "WoW Forever"));
        var games = MacClientFixture.Make(Path.Combine(home, "Games", "World of Warcraft"), version: "1.60.1.70862");
        Assert.Equal(new[] { root, other, games }.Order(), finder.FindClients([], TimeSpan.FromSeconds(20)).Select(c => c.Dir).Order());
    }

    [Fact]
    public void TheMacRootsNameTheApplicationsFoldersThatHoldAClientButNeverTheAppsThemselves()
    {
        using var dir = new TempDir();
        var home = dir.Combine("Users", "me");
        var apps = dir.Combine("Applications");
        var client = MacClientFixture.Make(Path.Combine(apps, "World of Warcraft"));
        var renamed = MacClientFixture.Make(Path.Combine(apps, "WoW Forever"));
        var userClient = MacClientFixture.Make(Path.Combine(home, "Applications", "Mine"));
        Directory.CreateDirectory(Path.Combine(apps, "Safari.app", "Contents"));
        Directory.CreateDirectory(Path.Combine(apps, "Utilities"));
        var games = Path.Combine(home, "Games");
        Directory.CreateDirectory(games);

        var roots = Mac(dir, home).SearchRoots().ToDictionary(r => r.Path, r => r.MaxDepth);

        Assert.Equal(1, roots[client]);
        Assert.Equal(1, roots[renamed]);
        Assert.Equal(1, roots[userClient]);
        Assert.Equal(1, roots[apps]);
        Assert.Equal(3, roots[games]);
        Assert.DoesNotContain(Path.Combine(apps, "Safari.app"), roots.Keys);
        Assert.DoesNotContain(Path.Combine(apps, "Utilities"), roots.Keys);
    }

    [Fact]
    public void TheProductDbOfAMacClientNamesItsInstallPath()
    {
        // the start of /Applications/World of Warcraft/.product.db: field 1 "wowf", field 2 "wowf", field 3 holding the path
        byte[] data = [0x0A, 0x04, .. "wowf"u8, 0x12, 0x04, .. "wowf"u8, 0x1A, 0x59, 0x0A, 0x1F, .. "/Applications/World of Warcraft"u8, 0x12, 0x02, .. "eu"u8, 0x18, 0x02];
        Assert.Equal(["/Applications/World of Warcraft"], BattleNetProductDb.ExtractPaths(data));

        // a slash inside other text is not a path
        Assert.Empty(BattleNetProductDb.ExtractPaths([0x0A, 0x08, .. "tpr/wow!"u8]));
        Assert.Empty(BattleNetProductDb.ExtractPaths([0x0A, 0x05, 0x2F, 0x01, 0x02, 0x03, 0x04]));
    }

    [Fact]
    public void ABattleNetPathOfAMacClientNeedsNoMapping()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, ".product.db");
        File.WriteAllBytes(db, [0x0A, 0x1F, .. "/Applications/World of Warcraft"u8, .. LocatorTests.Field(@"C:\Games\wow")]);
        var locator = new UnixClientLocator([], productDbFiles: [db], macOS: true);
        Assert.Equal(["/Applications/World of Warcraft"], locator.BattleNetProductPaths());
    }

    [Fact]
    public void ChoosingAFolderWithoutAGameSaysWhatIsLookedFor()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("empty"));
        var finder = new GameDirectoryFinder(ClientFixture.Catalog(dir.Combine("cfg"), "70938"), Mac(dir, dir.Path), dir.Combine("cfg"));
        Assert.NotNull(finder.Evaluate(dir.Combine("empty")).Error);

        var root = MacClientFixture.Make(dir.Combine("World of Warcraft"));
        var choice = finder.Evaluate(root);
        Assert.Null(choice.Error);
        Assert.Equal(Path.Combine(root, "_forever_"), choice.Game!.Dir);
    }
}
