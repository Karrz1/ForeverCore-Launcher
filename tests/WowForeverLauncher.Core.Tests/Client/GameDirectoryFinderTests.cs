using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class GameDirectoryFinderTests
{
    private sealed class FakeLocator(IReadOnlyList<string>? productPaths = null, IReadOnlyList<string>? installed = null, IReadOnlyList<SearchRoot>? roots = null) : IClientLocator
    {
        public IReadOnlyList<string> BattleNetProductPaths() => productPaths ?? [];
        public IReadOnlyList<string> InstalledPaths() => installed ?? [];
        public IReadOnlyList<SearchRoot> SearchRoots() => roots ?? [];
        public IReadOnlySet<string> SkippedFolders { get; } = new HashSet<string> { "skipme" };
    }

    private static (BuildCatalog Catalog, string Config) Setup(TempDir dir) =>
        (ClientFixture.Catalog(dir.Combine("cfg"), "70888", "70862"), dir.Combine("cfg"));

    [Theory]
    [InlineData(@"F:\wow-70532-backup", true)]
    [InlineData("/games/World of Warcraft - Copy", true)]
    [InlineData("/games/wow_old", true)]
    [InlineData("/games/Kopie von wow", true)]
    [InlineData("/games/World of Warcraft", false)]
    [InlineData("/games/gold/bold", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void BackupPathsAreRecognizedByName(string? dir, bool expected) => Assert.Equal(expected, GameDirectoryFinder.IsBackupPath(dir));

    [Fact]
    public void SortPutsAcceptedBuildsThenInstalledThenNonBackupsFirst()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var a = ClientFixture.MakeClient(dir.Combine("a"), ("wowf", "1.60.1.70862", ""));
        var b = ClientFixture.MakeClient(dir.Combine("b"), ("wowf", "1.60.1.70888", ""));
        var c = ClientFixture.MakeClient(dir.Combine("c-backup"), ("wowf", "1.60.1.70888", ""));
        var d = ClientFixture.MakeClient(dir.Combine("d"), ("wowf", "1.60.1.60000", ""));
        var finder = new GameDirectoryFinder(catalog, new FakeLocator(), cfg);

        var sorted = finder.SortClients([d, a, c, b], [a, c]);
        Assert.Equal([c, b, a, d], sorted.Select(s => s.Dir)); // c: installed beats b at the same rank
        Assert.Equal([0, 0, 1, 99], sorted.Select(s => s.Rank));
        Assert.Equal([c], GameDirectoryFinder.Ties(sorted));
        var tie = finder.SortClients([b, a], [b, a]);
        Assert.Equal([b], GameDirectoryFinder.Ties(tie));
        var twins = finder.SortClients([ClientFixture.MakeClient(dir.Combine("t1"), ("wowf", "1.60.1.70888", "")), ClientFixture.MakeClient(dir.Combine("t2"), ("wowf", "1.60.1.70888", ""))], []);
        Assert.Equal(2, GameDirectoryFinder.Ties(twins).Count);
        Assert.Empty(GameDirectoryFinder.Ties(finder.SortClients([d], [])));
        Assert.Empty(GameDirectoryFinder.Ties([]));
    }

    [Fact]
    public void BattleNetClientsAreTheDistinctClientFoldersOfRecordedPaths()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var a = ClientFixture.MakeClient(dir.Combine("a"), ("wowf", "1.60.1.70888", ""));
        var locator = new FakeLocator([Path.Combine(a, "_forever_"), dir.Combine("not-a-client")], [a, a + "/", dir.Combine("agent")]);
        Assert.Equal([a], new GameDirectoryFinder(catalog, locator, cfg).BattleNetClients());
    }

    [Fact]
    public void FindBattleNetGameDirPrefersAnAcceptedBuildThenAnyGame()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var old = ClientFixture.MakeClient(dir.Combine("old"), ("wowf", "1.60.1.60000", ""));
        var good = ClientFixture.MakeClient(dir.Combine("good"), ("wowf", "1.60.1.70862", ""));
        Assert.Equal(Path.Combine(good, "_forever_"), new GameDirectoryFinder(catalog, new FakeLocator(installed: [old, good]), cfg).FindBattleNetGameDir());
        Assert.Equal(Path.Combine(old, "_forever_"), new GameDirectoryFinder(catalog, new FakeLocator(installed: [old]), cfg).FindBattleNetGameDir());
        Assert.Null(new GameDirectoryFinder(catalog, new FakeLocator(), cfg).FindBattleNetGameDir());
    }

    [Fact]
    public void FindGameDirUsesTheSavedClientThenUserFoldersThenBattleNet()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var saved = ClientFixture.MakeClient(dir.Combine("saved"), ("wowf", "1.60.1.70862", ""));
        var mine = ClientFixture.MakeClient(dir.Combine("mine"), ("wowf", "1.60.1.70888", ""));
        var bnet = ClientFixture.MakeClient(dir.Combine("bnet"), ("wowf", "1.60.1.70888", ""));
        var locator = new FakeLocator(installed: [bnet]);

        Assert.Equal(Path.Combine(bnet, "_forever_"), new GameDirectoryFinder(catalog, locator, cfg).FindGameDir());
        Assert.Equal(Path.Combine(mine, "_forever_"), new GameDirectoryFinder(catalog, locator, cfg, [mine]).FindGameDir());
        SavedClient.Save(cfg, saved, picked: true);
        Assert.Equal(Path.Combine(saved, "_forever_"), new GameDirectoryFinder(catalog, locator, cfg, [mine]).FindGameDir());
    }

    [Fact]
    public void FindGameDirFallsBackToASavedFolderWithAnotherBuildOnlyWhenNothingFits()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var old = ClientFixture.MakeClient(dir.Combine("old"), ("wowf", "1.60.1.60000", ""));
        SavedClient.Save(cfg, old, picked: true);
        Assert.Equal(Path.Combine(old, "_forever_"), new GameDirectoryFinder(catalog, new FakeLocator(), cfg).FindGameDir());
        var good = ClientFixture.MakeClient(dir.Combine("good"), ("wowf", "1.60.1.70888", ""));
        Assert.Equal(Path.Combine(good, "_forever_"), new GameDirectoryFinder(catalog, new FakeLocator(installed: [good]), cfg).FindGameDir());
        using var empty = new TempDir();
        Assert.Null(new GameDirectoryFinder(catalog, new FakeLocator(), empty.Combine("cfg")).FindGameDir());
    }

    [Fact]
    public void ABackupSavedByTheSearchGivesWayToAnInstalledClient()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var backup = ClientFixture.MakeClient(dir.Combine("wow-backup"), ("wowf", "1.60.1.70888", ""));
        var real = ClientFixture.MakeClient(dir.Combine("wow"), ("wowf", "1.60.1.70862", ""));
        var finder = new GameDirectoryFinder(catalog, new FakeLocator(installed: [real]), cfg);

        SavedClient.Save(cfg, backup, picked: false);
        Assert.Equal(real, finder.BetterThanSaved());
        Assert.Equal(Path.Combine(real, "_forever_"), finder.FindGameDir());
        Assert.Equal(new SavedClient(real, false), SavedClient.Load(cfg));

        SavedClient.Save(cfg, backup, picked: true); // the player's own choice is kept
        Assert.Null(finder.BetterThanSaved());
        Assert.Equal(Path.Combine(backup, "_forever_"), finder.FindGameDir());
        SavedClient.Save(cfg, real, picked: false);
        Assert.Null(finder.BetterThanSaved()); // not a backup
    }

    [Fact]
    public void SavedClientKeepsThePickedMarkForTheSameFolder()
    {
        using var dir = new TempDir();
        Assert.Null(SavedClient.Load(dir.Path));
        SavedClient.Save(dir.Path, "/a/wow", picked: true);
        SavedClient.Save(dir.Path, "/a/wow/", picked: false);
        Assert.Equal(new SavedClient("/a/wow/", true), SavedClient.Load(dir.Path));
        SavedClient.Save(dir.Path, "/b/wow", picked: false);
        Assert.Equal(new SavedClient("/b/wow", false), SavedClient.Load(dir.Path));
        File.WriteAllText(Path.Combine(dir.Path, "client.txt"), "\n");
        Assert.Null(SavedClient.Load(dir.Path));
    }

    [Fact]
    public void FindClientsWalksTheRootsDownToTheirDepthAndSkipsFoldersAndLinks()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var root = dir.Combine("root");
        var shallow = ClientFixture.MakeClient(Path.Combine(root, "games", "wow"), ("wowf", "1.60.1.70862", ""));
        var deep = ClientFixture.MakeClient(Path.Combine(root, "a", "b", "c", "d", "wow"), ("wowf", "1.60.1.70888", ""));
        var skipped = ClientFixture.MakeClient(Path.Combine(root, "skipme", "wow"), ("wowf", "1.60.1.70888", ""));
        var program = Path.Combine(root, "loose");
        Directory.CreateDirectory(program);
        File.WriteAllText(Path.Combine(program, ".build.info"), ClientFixture.Header + "\n");
        FakePe.Write(Path.Combine(program, "WOWB.EXE"), "1.60.1.70888");
        var noGame = Path.Combine(root, "nogame");
        Directory.CreateDirectory(noGame);
        File.WriteAllText(Path.Combine(noGame, ".build.info"), "x\n");
        var linked = dir.Combine("linktarget");
        ClientFixture.MakeClient(Path.Combine(linked, "wow"), ("wowf", "1.60.1.70888", ""));
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(root, "link"), linked);
        }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException)
        {
            // Windows makes links only for administrators or with Developer Mode; the rest of the walk is still checked
        }
        var registered = ClientFixture.MakeClient(dir.Combine("registered"), ("wowf", "1.60.1.70862", ""));

        var finder = new GameDirectoryFinder(catalog, new FakeLocator(roots: [new SearchRoot(root, 3), new SearchRoot(dir.Combine("missing"), 3)]), cfg);
        var found = finder.FindClients([registered, registered]).Select(c => c.Dir).ToList();
        Assert.Equal(3, found.Count(d => d == shallow || d == registered || d == program));
        Assert.DoesNotContain(deep, found);
        Assert.DoesNotContain(skipped, found);
        Assert.DoesNotContain(noGame, found);
        Assert.DoesNotContain(found, d => d.Contains("link"));
        Assert.Equal(registered, found.Single(d => d == registered));
        var deeper = new GameDirectoryFinder(catalog, new FakeLocator(roots: [new SearchRoot(root, 5)]), cfg).FindClients([]).Select(c => c.Dir).ToList();
        Assert.Equal(new[] { deep, program, shallow }.Order().ToList(), deeper.Order().ToList());
    }

    [Fact]
    public void FindClientsRecognizesGameFoldersByName()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var root = dir.Combine("root");
        var bare = Path.Combine(root, "a", "_forever_");
        FakePe.Write(Path.Combine(bare, "Wow.exe"), "1.60.1.70862");
        var named = Path.Combine(root, "b", "World of Warcraft");
        FakePe.Write(Path.Combine(named, "_classic_beta_", "WowB.exe"), "1.60.1.70888");
        var emptyNamed = Path.Combine(root, "c", "World of Warcraft");
        Directory.CreateDirectory(emptyNamed);
        var emptyLayout = Path.Combine(root, "d", "_forever_");
        Directory.CreateDirectory(emptyLayout);
        var withInfo = ClientFixture.MakeClient(Path.Combine(root, "e", "wow"), ("wowf", "1.60.1.70862", ""));

        var finder = new GameDirectoryFinder(catalog, new FakeLocator(roots: [new SearchRoot(root, 4)]), cfg);
        var found = finder.FindClients([]);
        Assert.Equal(new[] { bare, named, withInfo }.Order(), found.Select(c => c.Dir).Order());
        Assert.Equal(0, found.Single(c => c.Dir == named).Rank); // ranked by its program: no .build.info
        Assert.Equal(1, found.Single(c => c.Dir == bare).Rank);
        Assert.Equal(named, found[0].Dir);
    }

    [Fact]
    public void FindClientsStopsWhenCancelledOrOutOfTime()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        ClientFixture.MakeClient(Path.Combine(dir.Path, "x", "wow"), ("wowf", "1.60.1.70888", ""));
        var finder = new GameDirectoryFinder(catalog, new FakeLocator(roots: [new SearchRoot(dir.Path, 3)]), cfg);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => finder.FindClients([], null, cts.Token));
        Assert.Empty(finder.FindClients([], TimeSpan.Zero));
    }

    [Fact]
    public async Task SearchRemembersTheBestFoundClient()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var old = ClientFixture.MakeClient(dir.Combine("games", "old"), ("wowf", "1.60.1.60000", ""));
        var good = ClientFixture.MakeClient(dir.Combine("games", "good"), ("wowf", "1.60.1.70862", ""));
        var finder = new GameDirectoryFinder(catalog, new FakeLocator(roots: [new SearchRoot(dir.Combine("games"), 2)]), cfg);

        var result = await finder.SearchAsync();
        Assert.Equal(Path.Combine(good, "_forever_"), result);
        Assert.Equal(new SavedClient(good, false), SavedClient.Load(cfg));
        Assert.Equal(result, await finder.SearchAsync()); // already known: no new search

        using var other = new TempDir();
        var none = new GameDirectoryFinder(catalog, new FakeLocator(roots: [new SearchRoot(other.Path, 2)]), other.Combine("cfg"));
        Assert.Null(await none.SearchAsync());
        Assert.Null(SavedClient.Load(other.Combine("cfg")));
        _ = old;
    }

    [Fact]
    public void EvaluateAcceptsKnownBuildsAsksAboutOthersAndRejectsEmptyFolders()
    {
        using var dir = new TempDir();
        var (catalog, cfg) = Setup(dir);
        var good = ClientFixture.MakeClient(dir.Combine("good"), ("wowf", "1.60.1.70888", ""));
        var odd = ClientFixture.MakeClient(dir.Combine("odd"), ("wowf", "1.60.1.70999", ""));
        var finder = new GameDirectoryFinder(catalog, new FakeLocator(), cfg);

        var ok = finder.Evaluate(good);
        Assert.Equal(Path.Combine(good, "_forever_"), ok.Game?.Dir);
        Assert.False(ok.NeedsConfirmation);
        var ask = finder.Evaluate(odd);
        Assert.True(ask.NeedsConfirmation);
        Assert.Contains("1.60.1.70999", ask.Question);
        Assert.EndsWith("Use this folder anyway?", ask.Question);
        var none = finder.Evaluate(dir.Combine("nothing"));
        Assert.Null(none.Game);
        Assert.Contains("Wow.exe", none.Error);

        finder.SavePicked(Path.Combine(odd, "_forever_"));
        Assert.True(SavedClient.Load(cfg)!.Picked);
    }
}
