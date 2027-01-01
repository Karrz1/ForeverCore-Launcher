using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Tests.Setup;

public class MacToolPathTests
{
    [Fact]
    public void TheToolFoldersOfHomebrewWineAndCrossOverComeAfterThePlayersOwn()
    {
        var extended = MacToolPath.Extend("/usr/bin:/bin:/usr/sbin:/sbin").Split(':');

        Assert.Equal(["/usr/bin", "/bin", "/usr/sbin", "/sbin"], extended.Take(4));
        Assert.Contains("/opt/homebrew/bin", extended);
        Assert.Contains("/usr/local/bin", extended);
        Assert.Contains("/Applications/Wine Stable.app/Contents/Resources/wine/bin", extended);
        Assert.Contains("/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin", extended);
    }

    [Fact]
    public void FoldersAlreadyThereKeepTheirPlaceAndNothingIsAddedTwice()
    {
        var path = "/usr/local/bin:/usr/bin:/opt/homebrew/bin";
        var extended = MacToolPath.Extend(path).Split(':');

        Assert.Equal(["/usr/local/bin", "/usr/bin", "/opt/homebrew/bin"], extended.Take(3));
        Assert.Equal(extended.Length, extended.Distinct().Count());
        Assert.Equal(string.Join(':', MacToolPath.Folders), MacToolPath.Extend(""));
        Assert.Equal(MacToolPath.Extend(path), MacToolPath.Extend(MacToolPath.Extend(path)));
    }
}
