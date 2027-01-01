using WowForeverLauncher.Core.Update;

namespace WowForeverLauncher.Core.Tests.Update;

public class PackageUpdateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pkgupdate-" + Guid.NewGuid().ToString("N"));

    public PackageUpdateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string MakePackage()
    {
        File.WriteAllText(Path.Combine(_dir, "version.json"), "{\"version\":\"0.1.37.1\"}");
        Directory.CreateDirectory(Path.Combine(_dir, "repack"));
        Directory.CreateDirectory(Path.Combine(_dir, "server"));
        File.WriteAllText(Path.Combine(_dir, "repack", "Update-Window.ps1"), "# test");
        return _dir;
    }

    [Fact]
    public void TheServerFolderAndThePackageRootBothFindThePackage()
    {
        var root = MakePackage();
        Assert.Equal(root, PackageUpdate.FindRoot(Path.Combine(root, "server")));
        Assert.Equal(root, PackageUpdate.FindRoot(root + Path.DirectorySeparatorChar));
        Assert.Equal(root, PackageUpdate.FindRoot(null, "", Path.Combine(root, "server")));
    }

    [Fact]
    public void AFolderWithoutTheUpdaterIsNoPackage()
    {
        File.WriteAllText(Path.Combine(_dir, "version.json"), "{\"version\":\"0.1.37.1\"}");
        Assert.Null(PackageUpdate.FindRoot(_dir));
        Assert.Null(PackageUpdate.FindRoot(null));
    }

    [Fact]
    public void WindowsRunsTheUpdateWindowWithWindowsPowerShell()
    {
        var root = MakePackage();
        var start = PackageUpdate.WindowStart(root, windows: true);
        Assert.NotNull(start);
        Assert.Equal("powershell.exe", Path.GetFileName(start!.FileName), ignoreCase: true);
        Assert.Equal(root, start.WorkingDirectory);
        Assert.Equal(Path.Combine(root, "repack", "Update-Window.ps1"), start.ArgumentList[^2]);
        Assert.Equal("-Auto", start.ArgumentList[^1]);
        Assert.Contains("Bypass", start.ArgumentList);
        Assert.Null(PackageUpdate.WindowStart(root, windows: false));
    }

    [Fact]
    public void TheLauncherCountsAsReplacedOnlyWhenItChangedAndTheOldOneWasMovedAside()
    {
        var program = Path.Combine(_dir, "WoWForeverLauncher.exe");
        File.WriteAllText(program, "old");
        var before = PackageUpdate.Stamp(program);
        Assert.False(PackageUpdate.LauncherReplaced(program, before, macOS: false, runningReplaced: false));
        File.Move(program, program + ".old");
        File.WriteAllText(program, "the new launcher");
        Assert.True(PackageUpdate.LauncherReplaced(program, before, macOS: false, runningReplaced: false));
        Assert.False(PackageUpdate.LauncherReplaced(program, null, macOS: false, runningReplaced: false));
    }

    [Fact]
    public void OnMacOsAChangedLauncherCountsAsReplacedWithoutAnOldFile()
    {
        var program = Path.Combine(_dir, "WowForeverLauncher");
        File.WriteAllText(program, "old");
        var before = PackageUpdate.Stamp(program);
        Assert.False(PackageUpdate.LauncherReplaced(program, before, macOS: true));
        File.WriteAllText(program, "the new launcher");
        Assert.True(PackageUpdate.LauncherReplaced(program, before, macOS: true));
        Assert.False(PackageUpdate.LauncherReplaced(program, before, macOS: false, runningReplaced: false));
    }

    [Fact]
    public void OnLinuxALauncherWhoseRunningFileIsGoneCountsAsReplacedWithoutAnOldFile()
    {
        // update.ps1 unpacks with tar: the new file takes the name, the running one only lives on as "(deleted)", and no .old file is made
        var program = Path.Combine(_dir, "WowForeverLauncher");
        File.WriteAllText(program, "old");
        var before = PackageUpdate.Stamp(program);
        File.WriteAllText(program, "the new launcher");
        Assert.True(PackageUpdate.LauncherReplaced(program, before, macOS: false, runningReplaced: true));
        Assert.False(PackageUpdate.LauncherReplaced(program, before, macOS: false, runningReplaced: false));
        Assert.False(PackageUpdate.LauncherReplaced(program, null, macOS: false, runningReplaced: true));
    }

    [Fact]
    public void TheRunningProgramIsReplacedWhenProcSelfExeIsMarkedDeleted()
    {
        Assert.True(PackageUpdate.RunningProgramReplaced("/home/a/WoW Forever/WowForeverLauncher (deleted)"));
        Assert.False(PackageUpdate.RunningProgramReplaced("/home/a/WoW Forever/WowForeverLauncher"));
        Assert.Equal("/home/a/WoW Forever/WowForeverLauncher", PackageUpdate.WithoutDeletedMark("/home/a/WoW Forever/WowForeverLauncher (deleted)"));
        Assert.Equal("/x/WowForeverLauncher", PackageUpdate.WithoutDeletedMark("/x/WowForeverLauncher"));
        Assert.Null(PackageUpdate.WithoutDeletedMark(null));
    }

    [Fact]
    public void ThisTestProcessIsNotReplaced()
    {
        // the real /proc/self/exe of the test host: its file is in place
        Assert.False(PackageUpdate.RunningProgramReplaced());
    }

    [Fact]
    public void AnUpdateRunsOnlyWithAFreshLockAndALiveUpdateProcess()
    {
        var root = Path.Combine(_dir, "pkg");
        Directory.CreateDirectory(root);
        Assert.False(PackageUpdate.UpdateRunning(root, () => true));            // no lock
        var lockFile = Path.Combine(root, PackageUpdate.UpdateLockName);
        File.WriteAllText(lockFile, "2026-12-23T14:00:00");
        Assert.True(PackageUpdate.UpdateRunning(root, () => true));             // lock + update.ps1 alive
        Assert.False(PackageUpdate.UpdateRunning(root, () => false));           // lock left by a crashed update
        Assert.False(PackageUpdate.UpdateRunning(root, () => true, DateTime.UtcNow.AddHours(7)));   // older than update.ps1's 6 h rule
        Assert.False(PackageUpdate.UpdateRunning(null, () => true));
    }
}
