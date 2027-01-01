using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tests.Settings;

public sealed class FriendModeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("friendmode").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Dir(string relative) => Directory.CreateDirectory(Path.Combine(_root, relative)).FullName;

    private static void Mark(string dir) => File.WriteAllText(Path.Combine(dir, FriendMode.MarkerName), "x");

    [Fact]
    public void MarkerBesideTheLauncher()
    {
        var dir = Dir("friend");
        Assert.False(FriendMode.MarkerBeside(dir));
        Mark(dir);
        Assert.True(FriendMode.MarkerBeside(dir));
        Assert.True(FriendMode.MarkerBeside(dir + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void MarkerBesideTheMacBundle()
    {
        var folder = Dir("mac");
        var macOs = Dir(Path.Combine("mac", "WoW Forever Launcher.app", "Contents", "MacOS"));
        Assert.False(FriendMode.MarkerBeside(macOs));
        Mark(folder);
        Assert.True(FriendMode.MarkerBeside(macOs));
    }

    [Fact]
    public void MarkerTwoFoldersUpIsNotEnoughWithoutABundle()
    {
        var folder = Dir("plain");
        var inner = Dir(Path.Combine("plain", "Contents", "MacOS"));
        Mark(folder);
        Assert.False(FriendMode.MarkerBeside(inner));
        Assert.False(FriendMode.MarkerBeside(""));
    }

    [Fact]
    public void AServerFolderOnThisPcTurnsItOff()
    {
        var dir = Dir("launcher");
        Mark(dir);
        Assert.True(FriendMode.IsOn(dir, new ServerSettings()));
        Assert.True(FriendMode.IsOn(dir, new ServerSettings { ServerDir = Path.Combine(_root, "gone") }));
        Assert.False(FriendMode.IsOn(dir, new ServerSettings { ServerDir = Dir("server") }));
        Assert.False(FriendMode.IsOn(Dir("full"), new ServerSettings()));
    }
}
