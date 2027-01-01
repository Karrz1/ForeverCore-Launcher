using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Bots;

namespace WowForeverLauncher.Core.Tests.Setup;

/// <summary>
/// a player, issue #32: the game was on a build newer than the package knew, the install stopped with "this server needs build ...", and the
/// untested-builds answer was only in the settings of an installed launcher.
/// </summary>
public class InstallBuildsTests
{
    private static TempDir Package()
    {
        var dir = new TempDir();
        dir.Write("sql/custom/auth/2026_11_25_70_auth_classic_71091.sql", "UPDATE realmlist SET gamebuild=71091 WHERE id=70;\nINSERT INTO build_info VALUES (71091, 1, 60, 1, NULL);\n");
        dir.Write("repack/client-builds.txt", "71091\n71037\n70959\n");
        return dir;
    }

    [Fact]
    public void A_newer_build_of_the_package_version_is_asked_about_and_then_reaches_the_package_list()
    {
        using var package = Package();
        using var launcher = new TempDir();
        var catalog = InstallBuilds.Catalog(package.Path, launcher.Path);

        Assert.Equal(71139, InstallBuilds.ToAsk(package.Path, catalog, "1.60.1.71139"));
        catalog.Allow(71139);   // the player said yes to the untested question
        Assert.Equal(-1, InstallBuilds.ToAsk(package.Path, catalog, "1.60.1.71139"));   // asked once

        Assert.Equal([71139], InstallBuilds.Share(package.Path, launcher.Path));
        // the list the package's scripts read before they take the game (ClientBuild.ps1: Get-AcceptedBuilds)
        Assert.Equal(["1.60.1.71139"], File.ReadAllLines(package.Combine("config", "untested-builds.txt")));
        Assert.Contains(71139, PackagePrepare.AcceptedBuilds(package.Path));
    }

    [Fact]
    public void Builds_the_package_knows_or_that_are_older_or_of_another_version_are_not_asked_about()
    {
        using var package = Package();
        using var launcher = new TempDir();
        var catalog = InstallBuilds.Catalog(package.Path, launcher.Path);

        Assert.Equal(-1, InstallBuilds.ToAsk(package.Path, catalog, "1.60.1.71091"));   // known: the install takes it as it is
        Assert.Equal(-1, InstallBuilds.ToAsk(package.Path, catalog, "1.60.1.70938"));   // older: update the game with Battle.net
        Assert.Equal(-1, InstallBuilds.ToAsk(package.Path, catalog, "1.15.8.71200"));   // another game version
        Assert.Equal(-1, InstallBuilds.ToAsk(package.Path, catalog, null));
    }

    [Fact]
    public void The_package_list_decides_not_the_launcher_list()
    {
        // a launcher that knows 71139 with a package that does not: the package's install would refuse the game, so it is asked about
        using var package = Package();
        using var launcher = new TempDir();
        launcher.Write("client-builds.txt", "71139\n71091\n");
        var catalog = InstallBuilds.Catalog(package.Path, launcher.Path);

        Assert.Equal(71091, catalog.KnownMax);
        Assert.Equal(71139, InstallBuilds.ToAsk(package.Path, catalog, "1.60.1.71139"));
    }

    [Fact]
    public void A_build_only_in_AlsoAcceptBuilds_is_still_asked_about()
    {
        // bnetserver.conf of an earlier start can name an untested build the package's own list lost; the install's check reads only the list
        using var package = Package();
        package.Write("server/bnetserver.conf", "[bnetserver]\nRealm.AlsoAcceptBuilds = \"71037,70959,71139\"\n");
        using var launcher = new TempDir();
        var catalog = InstallBuilds.Catalog(package.Path, launcher.Path);

        Assert.True(catalog.Rank("1.60.1.71139") >= 0);
        Assert.Equal(71139, InstallBuilds.ToAsk(package.Path, catalog, "1.60.1.71139"));
    }

    [Fact]
    public void A_build_allowed_earlier_in_the_launcher_reaches_the_package_at_the_install()
    {
        using var package = Package();
        using var launcher = new TempDir();
        launcher.Write("untested-builds.txt", "1.60.1.71139\n");
        var catalog = InstallBuilds.Catalog(package.Path, launcher.Path);

        Assert.Equal(-1, InstallBuilds.ToAsk(package.Path, catalog, "1.60.1.71139"));
        Assert.Equal([71139], InstallBuilds.Share(package.Path, launcher.Path));
        Assert.Empty(InstallBuilds.Share(package.Path, launcher.Path));
    }
}
