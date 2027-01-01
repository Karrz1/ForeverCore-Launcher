using WowForeverLauncher.Core.Tests.Certificates;
using WowForeverLauncher.Trust.WinePrefix;

namespace WowForeverLauncher.Core.Tests.WinePrefix;

/// <summary>Linux: the certificate also goes into the prefix the launch command runs the game in (Proton inside the Steam Linux Runtime).</summary>
public class LinuxWinePrefixTests
{
    private static string Prefix(string path)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "system.reg"), "WINE REGISTRY Version 2\n");
        return path;
    }

    private sealed class NeverRunning : IWineServerProbe
    {
        public bool IsRunning(string prefixDirectory) => false;
    }

    [Fact]
    public void Only_the_prefix_the_launch_environment_names_is_used_once_wine_made_it()
    {
        using var dir = new TempDir();
        var home = dir.File("deck");
        var compat = Path.Combine(home, ".local", "share", "Steam", "steamapps", "compatdata", "forever");
        var probe = new NeverRunning();
        var env = new Dictionary<string, string> { ["STEAM_COMPAT_DATA_PATH"] = compat, ["WINEPREFIX"] = Path.Combine(home, ".wine") };
        Prefix(Path.Combine(home, ".wine"));

        // Proton's folder before the first start: no prefix yet, and WINEPREFIX does not stand in for it
        Assert.Empty(WinePrefixTrusts.ForLinux(env, home, probe));

        var pfx = Prefix(Path.Combine(compat, "pfx"));
        Assert.Equal([$"the Wine prefix {pfx}"], WinePrefixTrusts.ForLinux(env, home, probe).Select(t => t.Description));

        // plain Wine: its WINEPREFIX, ~ allowed
        Assert.Equal([$"the Wine prefix {Path.Combine(home, ".wine")}"],
            WinePrefixTrusts.ForLinux(new Dictionary<string, string> { ["WINEPREFIX"] = "~/.wine" }, home, probe).Select(t => t.Description));

        // nothing named (run directly, umu with a placeholder): no prefix is touched
        Assert.Empty(WinePrefixTrusts.ForLinux(new Dictionary<string, string>(), home, probe));
        Assert.Empty(WinePrefixTrusts.ForLinux(null, home, probe));
        Assert.Empty(WinePrefixTrusts.ForLinux(new Dictionary<string, string> { ["WINEPREFIX"] = "{gameDir}/pfx" }, home, probe));
    }
}
