using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

public class PackageAutoRestartTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkgauto-" + Guid.NewGuid().ToString("N"));

    public PackageAutoRestartTests() => Directory.CreateDirectory(Path.Combine(_root, "server"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void Stop_writes_the_packages_stop_flag()
    {
        Directory.CreateDirectory(Path.Combine(_root, "repack"));
        File.WriteAllText(Path.Combine(_root, "repack", PackageAutoRestart.ScriptName), "# watcher");
        Assert.True(PackageAutoRestart.RequestStop(Path.Combine(_root, "server") + Path.DirectorySeparatorChar));
        Assert.True(File.Exists(Path.Combine(_root, "repack", PackageAutoRestart.FlagName)));
    }

    [Fact]
    public void A_server_folder_without_the_package_watcher_is_left_alone()
    {
        Assert.False(PackageAutoRestart.RequestStop(Path.Combine(_root, "server")));
        Assert.False(PackageAutoRestart.RequestStop(null));
        Assert.False(PackageAutoRestart.RequestStop(""));
        Assert.False(Directory.Exists(Path.Combine(_root, "repack")));
    }
}
