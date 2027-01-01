using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class BuildCatalogTests
{
    [Fact]
    public void DefaultsMatchTheShippedList()
    {
        using var dir = new TempDir();
        var catalog = BuildCatalog.Load(new(dir.Path));
        Assert.Equal(BuildCatalog.DefaultKnownBuilds, catalog.KnownBuilds);
        Assert.Equal("71619", catalog.AcceptedBuilds[0]);
        Assert.Equal(71619, catalog.KnownMax);
        Assert.Null(catalog.RealmVersion);
        Assert.Equal(21, catalog.AcceptedBuilds.Count);
    }

    // a player, 21 Nov 2026: the game stayed on an older build after a launcher update, and nothing said a newer one is made for
    [Fact]
    public void An_older_build_still_let_in_names_the_build_the_release_is_made_for()
    {
        using var dir = new TempDir();
        var catalog = ClientFixture.Catalog(dir.Path, "71037", "70959", "70938");
        Assert.Equal("71037", catalog.NewerThan("1.60.1.70938"));
        Assert.Equal("71037", catalog.NewerThan("1.60.1.70959"));
        Assert.Null(catalog.NewerThan("1.60.1.71037"));   // the build it is made for
        Assert.Null(catalog.NewerThan("1.60.1.70888"));   // not let in: the question before Play says it already
        Assert.Null(catalog.NewerThan(null));
    }

    [Fact]
    public void ClientBuildsFileKeepsItsOrderAndIgnoresComments()
    {
        using var dir = new TempDir();
        var catalog = ClientFixture.Catalog(dir.Path, "70862", "70888", "70862", "x70");
        Assert.Equal(["70862", "70888"], catalog.KnownBuilds);
        Assert.Equal(0, catalog.Rank("70862"));
        Assert.Equal(1, catalog.Rank("1.60.1.70888"));
        Assert.Equal(1, catalog.Rank("1,60,1,70888"));
        Assert.Equal(1, catalog.Rank("1.60.1. 70888"));
        Assert.Equal(-1, catalog.Rank("1.60.1.188")); // not a suffix match of a whole build
        Assert.Equal(-1, catalog.Rank("70000"));
        Assert.Equal(-1, catalog.Rank(null));
        Assert.Equal(-1, catalog.Rank(""));
    }

    [Fact]
    public void ServerPackageAddsRealmAndAlsoAcceptBuildsFirst()
    {
        using var dir = new TempDir();
        var root = dir.Combine("server-root");
        Directory.CreateDirectory(Path.Combine(root, "sql", "custom", "auth"));
        File.WriteAllText(Path.Combine(root, "sql", "custom", "auth", "2026_01.sql"), "UPDATE realmlist SET gamebuild=70755;");
        File.WriteAllText(Path.Combine(root, "sql", "custom", "auth", "2026_02.sql"),
            "UPDATE realmlist SET `gamebuild` = 70790;\nINSERT INTO `build_info` VALUES\n (70790, 1, 60, 1, NULL, 'x');");
        Directory.CreateDirectory(Path.Combine(root, "server"));
        File.WriteAllText(Path.Combine(root, "server", "bnetserver.conf"), "Realm.AlsoAcceptBuilds = \"70755, 70707,abc,70790\"\n");
        var file = dir.Combine("client-builds.txt");
        File.WriteAllLines(file, ["70790", "70840"]);

        var catalog = BuildCatalog.Load(new(dir.Combine("cfg"), file, root));
        Assert.Equal("1.60.1", catalog.RealmVersion);
        Assert.Equal(["70790", "70840"], catalog.KnownBuilds);
        Assert.Equal(["70790", "70755", "70707", "70840"], catalog.AcceptedBuilds);
        Assert.Equal("70790", ServerBuildSource.RealmBuild(root));
        Assert.Equal(["70790", "70755", "70707"], ServerBuildSource.ServerBuilds(root));
        Assert.Null(ServerBuildSource.RealmBuild(dir.Combine("no-server")));
    }

    [Fact]
    public void RankByVersionAndCandidatesFollowTheRealmVersion()
    {
        using var dir = new TempDir();
        var catalog = ClientFixture.Catalog(dir.Path, "70888", "70862");
        Assert.Equal(70900, catalog.UntestedCandidate("1.60.1.70900"));
        Assert.Equal(-1, catalog.UntestedCandidate("1.60.1.70888")); // known
        Assert.Equal(-1, catalog.UntestedCandidate("1.60.1.70100")); // older
        Assert.Equal(-1, catalog.UntestedCandidate("1.61.0.70900")); // other version
        Assert.Equal(-1, catalog.UntestedCandidate("70900")); // needs the full version
        Assert.Equal(71900, BuildCatalog.Load(new(dir.Path, RealmVersion: "1.60.1")).UntestedCandidate("1,60,1,71900"));   // newer than the default list
        Assert.Equal(-1, BuildCatalog.Load(new(dir.Path)).UntestedCandidate("1.60.1.70900")); // no realm version: nothing can be untested
    }

    [Fact]
    public void AllowAddsToAcceptedLastAndRemoveTakesItBack()
    {
        using var dir = new TempDir();
        var catalog = ClientFixture.Catalog(dir.Path, "70888", "70862");
        Assert.Equal(UntestedCheckKind.Candidate, catalog.Check("70900").Kind);
        catalog.Allow(70900);
        Assert.Equal(["70888", "70862", "70900"], catalog.AcceptedBuilds);
        Assert.Equal("1.60.1.70900", Assert.Single(catalog.Untested).Version);
        Assert.Equal(2, catalog.Rank("1.60.1.70900"));
        Assert.Equal("1.60.1.70900", File.ReadAllText(Path.Combine(dir.Path, "untested-builds.txt")).Trim());

        catalog.Allow(70900); // twice: still one line
        Assert.Single(File.ReadAllLines(Path.Combine(dir.Path, "untested-builds.txt")));
        Assert.Equal(UntestedCheckKind.AlreadyAccepted, catalog.Check("70900").Kind);

        catalog.Remove(70900);
        Assert.Empty(catalog.Untested);
        Assert.Equal(["70888", "70862"], catalog.AcceptedBuilds);
        Assert.False(File.Exists(Path.Combine(dir.Path, "untested-builds.txt")));
        Assert.Throws<InvalidOperationException>(() => catalog.Allow(70000));
    }

    [Theory]
    [InlineData("abc", UntestedCheckKind.NotABuild)]
    [InlineData("", UntestedCheckKind.NotABuild)]
    [InlineData("-5", UntestedCheckKind.NotABuild)]
    [InlineData("70888", UntestedCheckKind.AlreadyAccepted)]
    [InlineData("70100", UntestedCheckKind.NotNewer)]
    [InlineData("1.61.0.70900", UntestedCheckKind.NotNewer)]
    [InlineData("1.60.1.70900", UntestedCheckKind.Candidate)]
    [InlineData(" 70900 ", UntestedCheckKind.Candidate)]
    public void CheckClassifiesWhatThePlayerTyped(string input, UntestedCheckKind kind)
    {
        using var dir = new TempDir();
        var check = ClientFixture.Catalog(dir.Path, "70888").Check(input);
        Assert.Equal(kind, check.Kind);
        Assert.Equal(kind == UntestedCheckKind.Candidate, check.Message is null);
    }

    [Fact]
    public void StaleUntestedLinesAreIgnoredAndPrunedOnRequest()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "untested-builds.txt");
        File.WriteAllLines(file, ["1.60.1.70900", "1.60.1.70850", "1.61.0.70950", "garbage", "1.60.1.70900"]);
        var catalog = ClientFixture.Catalog(dir.Path, "70888", "70862");
        Assert.Equal([70900], catalog.Untested.Select(u => u.Build));
        Assert.Equal(["70888", "70862", "70900"], catalog.AcceptedBuilds);
        Assert.Equal(5, File.ReadAllLines(file).Length); // reading never writes
        catalog.PruneStale();
        Assert.Equal(["1.60.1.70900"], File.ReadAllLines(file));

        // a release that knows the build removes it
        File.WriteAllLines(Path.Combine(dir.Path, "client-builds.txt"), ["70900", "70888"]);
        catalog.Reload();
        catalog.PruneStale();
        Assert.Empty(catalog.Untested);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void FolderRankAndUntestedLookAtEveryRowOfBuildInfo()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wow", "11.0.0.55555", ""), ("wow_classic_beta", "1.60.1.70862", ""), ("wowf", "1.60.1.70950", ""));
        var catalog = ClientFixture.Catalog(dir.Combine("cfg"), "70888", "70862");
        Assert.Equal(1, catalog.FolderRank(dir.Path));
        Assert.Equal(70950, catalog.FolderUntested(dir.Path));
        Assert.Equal(-1, catalog.FolderRank(dir.Combine("none")));
        Assert.Equal(-1, catalog.FolderUntested(dir.Combine("none")));
    }

    [Fact]
    public void SelectProductTakesTheFirstAcceptedBuildWithAGameFolder()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.70862", ""), ("wow_classic_beta", "1.60.1.70888", ""));
        Directory.Delete(dir.Combine("_classic_beta_"), true); // preferred build, but its folder is gone
        var catalog = ClientFixture.Catalog(dir.Combine("cfg"), "70888", "70862");
        var product = catalog.SelectProduct(dir.Path);
        Assert.Equal("wowf", product?.Product);
        Assert.Null(catalog.ValidateClientFolder(dir.Path));

        var old = ClientFixture.MakeClient(dir.Combine("old"), ("wowf", "1.60.1.60000", ""));
        var message = catalog.ValidateClientFolder(old);
        Assert.Contains("wowf build 60000", message);
        Assert.Contains("70888 or 70862", message);
        using var other = new TempDir();
        Assert.Contains("no WoW client", catalog.ValidateClientFolder(other.Combine("empty"))!);
    }

    [Fact]
    public void AdviceTellsToWaitUpdateOrUseTheNewestPackage()
    {
        using var dir = new TempDir();
        var catalog = ClientFixture.Catalog(dir.Path, "70888", "70862");
        Assert.Contains("newer than this repack knows", catalog.BuildAdvice("1.60.1.71999"));
        Assert.Contains("to build 70888", catalog.BuildAdvice("1.60.1.60000"));
        Assert.Contains("to build 70888", catalog.BuildAdvice(null));

        File.WriteAllLines(Path.Combine(dir.Path, "client-builds-latest.txt"), ["# 0.2.0", "71999", "71950"]);
        catalog.Reload();
        Assert.Equal("0.2.0", catalog.LatestVersion);
        Assert.Equal(["71999", "71950"], catalog.LatestBuilds);
        Assert.Contains("The newest Bots repack (0.2.0) works with build 71999", catalog.BuildAdvice("1.60.1.71999"));
        var installed = BuildCatalog.Load(new(dir.Path, null, null, "1.60.1", "0.2.0"));
        Assert.Contains("newer than this repack knows", installed.BuildAdvice("1.60.1.71999"));
    }

    [Fact]
    public void PromptsNameTheBuildAndTheKnownOnes()
    {
        using var dir = new TempDir();
        var catalog = ClientFixture.Catalog(dir.Path, "70888", "70862");
        Assert.Contains("(/g/wow) is build 70900", catalog.UntestedPrompt("/g/wow", 70900));
        Assert.Contains("70888 / 70862", catalog.UntestedPrompt("/g/wow", 70900));
        Assert.StartsWith("Let players on build 70900", catalog.UntestedPrompt(null, 70900));
        var ask = catalog.AskOtherBuild("/g/wow", "1.60.1.70999", "Use this folder anyway?");
        Assert.Contains("build 1.60.1.70999", ask);
        Assert.EndsWith("Use this folder anyway?", ask);
        Assert.Contains("build ?", catalog.AskOtherBuild("/g", null, "?"));
    }

    [Fact]
    public void ForLauncherUsesItsOwnConfigFolder()
    {
        using var dir = new TempDir();
        var catalog = BuildCatalog.ForLauncher(dir.Path);
        Assert.Equal(BuildCatalog.DefaultRealmVersion, catalog.RealmVersion);
        Assert.Equal(BuildCatalog.DefaultKnownBuilds, catalog.KnownBuilds);
        File.WriteAllLines(Path.Combine(dir.Path, "client-builds.txt"), ["70999"]);
        Assert.Equal(["70999"], BuildCatalog.ForLauncher(dir.Path).KnownBuilds);
    }
}
