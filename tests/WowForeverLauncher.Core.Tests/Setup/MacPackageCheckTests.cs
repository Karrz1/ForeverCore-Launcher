using WowForeverLauncher.Core.Tests.Server;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Bots;

namespace WowForeverLauncher.Core.Tests.Setup;

public class MacPackageCheckTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static MacPlaces Mac(Func<string, bool>? readOnly = null, Func<string, bool>? quarantined = null) =>
        new(readOnly ?? (_ => false), quarantined ?? (_ => false));

    private string Package(string name = "pkg")
    {
        var root = Path.Combine(_dir.Path, name);
        Directory.CreateDirectory(Path.Combine(root, "repack"));
        File.WriteAllText(Path.Combine(root, "repack", "install.ps1"), "");
        Directory.CreateDirectory(Path.Combine(root, "mysql", "bin"));
        File.WriteAllText(Path.Combine(root, "mysql", "bin", "mysqld"), "");
        return root;
    }

    private string Elsewhere => Path.Combine(_dir.Path, "other-temp");

    [MacFact]   // POSIX paths: only meaningful on a Mac
    public void AnAppRunFromItsTranslocatedCopyIsToldBeforeTheTemporaryFolder()
    {
        const string app = "/private/var/folders/ab/cdef/T/AppTranslocation/6C0C0E5C-4A2A-4D3A-9D69-0E2F3C8C9A11/d/WowForeverLauncher.app";
        var launcherDir = app + "/Contents/MacOS/";

        var problem = PackageCheck.Find(launcherDir, [], tempFolder: "/var/folders/ab/cdef/T/", mac: Mac());

        Assert.Equal(PackageProblemKind.Translocated, problem!.Kind);
        Assert.Equal(app, problem.Folder);
    }

    [MacFact]   // POSIX paths: only meaningful on a Mac
    public void AnAppRunFromAReadOnlyDiskImageIsToldWithTheVolume()
    {
        var asked = new List<string>();
        var mac = Mac(readOnly: volume => { asked.Add(volume); return volume == "/Volumes/WoW Forever"; });

        var problem = PackageCheck.Find("/Volumes/WoW Forever/WowForeverLauncher.app/Contents/MacOS", [], tempFolder: Elsewhere, mac: mac);
        Assert.Equal(PackageProblemKind.DiskImage, problem!.Kind);
        Assert.Equal("/Volumes/WoW Forever", problem.Folder);
        Assert.Equal(["/Volumes/WoW Forever"], asked);

        // a writable external disk, and the startup disk (never asked about), are fine
        Assert.Null(PackageCheck.Find("/Volumes/Games/WoW/Launcher", [], tempFolder: Elsewhere, mac: Mac()));
        asked.Clear();
        Assert.Null(PackageCheck.Find("/Applications/WowForeverLauncher.app/Contents/MacOS", [], tempFolder: Elsewhere, mac: mac));
        Assert.Empty(asked);
    }

    [MacFact]   // POSIX paths: only meaningful on a Mac
    public void ThePrivateAndPlainSpellingsOfTheTemporaryFolderAreOneFolder()
    {
        var problem = PackageCheck.Find("/private/var/folders/ab/cdef/T/launcher-zip", [], tempFolder: "/var/folders/ab/cdef/T/", mac: Mac());
        Assert.Equal(PackageProblemKind.Temp, problem!.Kind);
        Assert.Equal("/var/folders/ab/cdef/T/launcher-zip", problem.Folder);

        Assert.Equal(PackageProblemKind.Temp, PackageCheck.Find("/var/folders/ab/cdef/T/x", [], tempFolder: "/private/var/folders/ab/cdef/T", mac: Mac())!.Kind);
        Assert.Null(PackageCheck.Find("/private/var/folders/ab/cdef/Other/x", [], tempFolder: "/var/folders/ab/cdef/T/", mac: Mac()));
    }

    [MacFact]   // POSIX paths: only meaningful on a Mac
    public void ADownloadedPackageThatStillHasToBeInstalledIsToldAboutTheQuarantineMark()
    {
        var root = Package();
        var mysqld = Path.Combine(root, "mysql", "bin", "mysqld");

        var onFolder = PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere, mac: Mac(quarantined: p => p == root));
        Assert.Equal(PackageProblemKind.Quarantined, onFolder!.Kind);
        Assert.Equal(root, onFolder.Folder);
        Assert.Equal(PackageProblemKind.Quarantined, PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere, mac: Mac(quarantined: p => p == mysqld))!.Kind);

        Assert.Null(PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere, mac: Mac()));
        Assert.Null(PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere));   // the system's own answers: a fresh folder has no quarantine mark
    }

    [MacFact]   // the package has the Mac's mysqld, which is the one that counts only on a Mac
    public void TheQuarantineMarkWaitsForTheInstallWhileAFriendsServerIsSelected()
    {
        var root = Package();
        var marked = Mac(quarantined: _ => true);

        Assert.Null(PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere, mac: marked, ownServer: false));
        Assert.Equal(PackageProblemKind.Quarantined, PackageCheck.InstallProblem(root, marked)!.Kind);
        Assert.Null(PackageCheck.InstallProblem(root, Mac()));
    }

    [Fact]
    public void TheQuarantineMarkIsNotAProblemOnceInstalledOrWhenThereIsNothingToInstall()
    {
        var installed = Package("installed");
        Directory.CreateDirectory(Path.Combine(installed, "secrets"));
        File.WriteAllText(Path.Combine(installed, "secrets", "first-login.txt"), "");
        var launcherOnly = Path.Combine(_dir.Path, "alone");
        Directory.CreateDirectory(launcherOnly);

        var marked = Mac(quarantined: _ => true);
        Assert.Null(PackageCheck.Find(_dir.Path, [installed], tempFolder: Elsewhere, mac: marked));
        Assert.Null(PackageCheck.Find(_dir.Path, [launcherOnly], tempFolder: Elsewhere, mac: marked));
    }

    [Fact]
    public void MissingFilesComeBeforeTheQuarantineMark()
    {
        var root = Package();
        File.WriteAllLines(Path.Combine(root, "repack", PackageCheck.ListFile), ["10\tserver/worldserver"]);
        var problem = PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere, mac: Mac(quarantined: _ => true));
        Assert.Equal(PackageProblemKind.Missing, problem!.Kind);
    }

    [Fact]
    public void PlacesAreRecognisedFromThePathAlone()
    {
        Assert.True(MacPlaces.IsTranslocated("/private/var/folders/x/y/T/AppTranslocation/ID/d/A.app/Contents/MacOS"));
        Assert.False(MacPlaces.IsTranslocated("/Applications/A.app/Contents/MacOS"));

        Assert.Equal("/Volumes/WoW", MacPlaces.VolumeOf("/Volumes/WoW/A.app/Contents"));
        Assert.Equal("/Volumes/WoW", MacPlaces.VolumeOf("/Volumes/WoW"));
        Assert.Null(MacPlaces.VolumeOf("/Volumes/"));
        Assert.Null(MacPlaces.VolumeOf("/Users/me/Volumes/WoW"));

        Assert.Equal("/Applications/A.app", MacPlaces.AppBundleOf("/Applications/A.app/Contents/MacOS"));
        Assert.Equal("/Applications/A.app", MacPlaces.AppBundleOf("/Applications/A.app"));
        Assert.Null(MacPlaces.AppBundleOf("/Applications/Tools/bin"));
    }

    [Fact]
    public void TheMountTableNamesTheReadOnlyVolumes()
    {
        const string mount = """
            /dev/disk3s1s1 on / (apfs, sealed, local, read-only, journaled)
            devfs on /dev (devfs, local, nobrowse)
            /dev/disk3s5 on /System/Volumes/Data (apfs, local, journaled, nobrowse, protect, root data)
            /dev/disk5s1 on /Volumes/WoW Forever (hfs, local, nodev, nosuid, read-only, noowners, quarantine, mounted by me)
            /dev/disk6s2 on /Volumes/Games (apfs, local, nodev, nosuid, journaled, noowners)
            /dev/disk7s1 on /Volumes/Read (Only) Name (hfs, local, nodev, nosuid, read-only, noowners)
            map auto_home on /System/Volumes/Data/home (autofs, automounted, nobrowse)
            """;

        var readOnly = MacPlaces.ReadOnlyMountPoints(mount);
        Assert.Equal(new[] { "/", "/Volumes/Read (Only) Name", "/Volumes/WoW Forever" }, readOnly.Order(StringComparer.Ordinal));
        Assert.True(MacPlaces.IsReadOnlyIn(mount, "/Volumes/WoW Forever"));
        Assert.False(MacPlaces.IsReadOnlyIn(mount, "/Volumes/Games"));
        Assert.False(MacPlaces.IsReadOnlyIn(mount, "/Volumes/Other"));
        Assert.Empty(MacPlaces.ReadOnlyMountPoints(""));
    }

    [Fact]
    public void MacPathsAreUsableLikeLinuxOnes()
    {
        if (OperatingSystem.IsWindows())
            return;
        Assert.True(PackageCheck.PathUsable("/Users/me/WoW Forever Bots"));
        Assert.False(PackageCheck.PathUsable("/Users/me/W\u00f6W"));
    }
}
