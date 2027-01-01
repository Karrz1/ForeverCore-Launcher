using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class ClientBuildInfoTests
{
    [Theory]
    [InlineData("1.60.1.70888", 70888)]
    [InlineData(" 70755 ", 70755)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void BuildNumberIsTheLastNumber(string? version, int? expected) => Assert.Equal(expected, ClientBuildInfo.BuildNumber(version));

    [Fact]
    public void FileVersionReadsTheExe()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.70888", ""));
        Assert.Equal("1.60.1.70888", ClientBuildInfo.FileVersion(dir.Combine("_forever_"), "Wow.exe"));
        Assert.Null(ClientBuildInfo.FileVersion(dir.Combine("_forever_"), "WowB.exe"));
    }

    [Fact]
    public void GameDirInPrefersTheBestRankedBuild()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.70755", ""), ("wow_classic_beta", "1.60.1.70840", ""));
        var catalog = ClientFixture.Catalog(dir.Combine("cfg"), "70888", "70840", "70755");
        var game = ClientBuildInfo.GameDirIn(dir.Path, catalog);
        Assert.Equal(dir.Combine("_classic_beta_"), game?.Dir);
        Assert.Equal("WowB.exe", game?.Exe);
        Assert.Equal(1, ClientBuildInfo.DirRank(dir.Path, catalog));
        Assert.Equal(2, ClientBuildInfo.DirRank(dir.Combine("_forever_"), catalog));
    }

    [Fact]
    public void GameDirInKeepsTheFirstProgramWhenNoBuildIsAccepted()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.69000", ""), ("wow_classic_beta", "1.60.1.69100", ""));
        var catalog = ClientFixture.Catalog(dir.Combine("cfg"), "70888");
        Assert.Equal(dir.Combine("_forever_"), ClientBuildInfo.GameDirIn(dir.Path, catalog)?.Dir);
        Assert.Equal(-1, ClientBuildInfo.DirRank(dir.Path, catalog));
        Assert.Null(ClientBuildInfo.GameDirIn(dir.Combine("nothing"), catalog));
        Assert.Null(ClientBuildInfo.GameDirIn("", catalog));
    }

    [Fact]
    public void GameDirInFindsAProgramInTheFolderItself()
    {
        using var dir = new TempDir();
        FakePe.Write(dir.Combine("Wow.exe"), "1.60.1.70888");
        var catalog = ClientFixture.Catalog(dir.Combine("cfg"), "70888");
        Assert.Equal(dir.Path, ClientBuildInfo.GameDirIn(dir.Path, catalog)?.Dir);
    }

    [Fact]
    public void ClientBaseIsTheFolderWithBuildInfoOrItsParent()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.70888", ""));
        Assert.Equal(dir.Path, ClientBuildInfo.ClientBase(dir.Path));
        Assert.Equal(dir.Path, ClientBuildInfo.ClientBase(dir.Combine("_forever_")));
        Assert.Equal(dir.Path, ClientBuildInfo.ClientBase(dir.Path + Path.DirectorySeparatorChar));
        Assert.Null(ClientBuildInfo.ClientBase(dir.Combine("_forever_", "Data")));
        Assert.Null(ClientBuildInfo.ClientBase(null));
    }

    [Fact]
    public void ProductsListsRowsWithTheirGameFolders()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.70888", ""), ("wow_classic_beta", "1.60.1.70840", ""), ("wow", "11.0.0.55555", ""));
        Directory.Delete(dir.Combine("_classic_beta_"), true);
        var all = ClientBuildInfo.Products(dir.Path);
        Assert.Equal(["wowf", "wow_classic_beta", "wow"], all.Select(p => p.Product));
        Assert.Equal(dir.Combine("_forever_"), all[0].Dir);
        Assert.Equal(70888, all[0].Build);
        Assert.Null(all[1].Dir); // game folder not there
        Assert.Null(all[2].Dir); // not a product with a layout
        var only = ClientBuildInfo.Products(dir.Combine("_forever_"));
        Assert.Equal(["wowf"], only.Where(p => p.Dir is not null).Select(p => p.Product));
        using var other = new TempDir();
        Assert.Empty(ClientBuildInfo.Products(other.Combine("elsewhere")));
    }
}
