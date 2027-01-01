using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Setup;

/// <summary>
/// The client builds the install of a package accepts, the way its own scripts judge them (ClientBuild.ps1: <c>Test-ClientFolder</c>, which
/// <c>install.ps1</c> and <c>extract-data.ps1</c> run before they use the game): the package's <c>repack\client-builds.txt</c>, its realm
/// build and the untested builds of its <c>config\untested-builds.txt</c>. A game Battle.net patched to a build newer than the package knows
/// stopped the install at once with "this server needs build ...", and the untested-builds answer was in the settings, which a player who
/// has not installed yet never reaches (a player, 71139, issue #32, 27 Nov 2026). The install window asks the untested question for such
/// a build, keeps the answer in the launcher's list and gives it to the package before the script runs.
/// </summary>
public static class InstallBuilds
{
    /// <summary>
    /// The catalog of the package at <paramref name="root"/>: its known and server builds, with the untested builds the player allowed in
    /// the launcher (<paramref name="launcherConfigDir"/>), where a new answer is kept.
    /// </summary>
    public static BuildCatalog Catalog(string root, string launcherConfigDir)
    {
        var list = Path.Combine(root, "repack", "client-builds.txt");
        return BuildCatalog.Load(new BuildCatalogOptions(launcherConfigDir, File.Exists(list) ? list : null, root));
    }

    /// <summary>
    /// The build to ask about before the install: the game's build when it may be played untested (the package's version, newer than every
    /// build it knows) and neither the package's scripts take it (<see cref="PackagePrepare.AcceptedBuilds"/>, Get-AcceptedBuilds) nor the
    /// player allowed it in the launcher already, else -1. The catalog alone is not enough: it also counts the builds of
    /// <c>Realm.AlsoAcceptBuilds</c>, which the install's build check does not read.
    /// </summary>
    public static int ToAsk(string root, BuildCatalog catalog, string? version)
    {
        if (ClientBuildInfo.BuildNumber(version) is not { } build)
            return -1;
        if (PackagePrepare.AcceptedBuilds(root).Contains(build) || catalog.Untested.Any(u => u.Build == build))
            return -1;
        return catalog.UntestedCandidate(version);
    }

    /// <summary>
    /// Gives the package the untested builds the player allowed in the launcher, so its install takes the game; returns the builds added.
    /// Run before every install: a build allowed earlier (in the settings, or at a Play) is in the launcher's list only.
    /// </summary>
    public static IReadOnlyList<int> Share(string root, string launcherConfigDir) => PackagePrepare.ShareUntestedBuilds(root, launcherConfigDir);
}
