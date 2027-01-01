using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class AddonInstallerTests
{
    private static void Addon(string addons, string name, string toc = "x")
    {
        Directory.CreateDirectory(Path.Combine(addons, name, "lib"));
        File.WriteAllText(Path.Combine(addons, name, name + ".toc"), toc);
        File.WriteAllText(Path.Combine(addons, name, "lib", "a.lua"), toc);
    }

    [Fact]
    public void CopiesAddonsAndReplacesOlderCopies()
    {
        using var dir = new TempDir();
        var addons = dir.Combine("addons");
        Addon(addons, "ForeverBots", "new");
        Addon(addons, "ForeverDots", "dots");
        var game = dir.Combine("game");
        var target = Path.Combine(game, "Interface", "AddOns");
        Directory.CreateDirectory(Path.Combine(target, "ForeverBots"));
        File.WriteAllText(Path.Combine(target, "ForeverBots", "stale.lua"), "old");
        Directory.CreateDirectory(Path.Combine(target, "ForeverBots-1.2"));
        Directory.CreateDirectory(Path.Combine(target, "foreverbots_old"));
        Directory.CreateDirectory(Path.Combine(target, "ForeverBotsExtra")); // a different addon: kept
        Directory.CreateDirectory(Path.Combine(target, "Other"));

        var result = AddonInstaller.Install(addons, game);
        Assert.Equal(["ForeverBots", "ForeverDots"], result.Installed);
        Assert.Empty(result.Failed);
        Assert.Equal("new", File.ReadAllText(Path.Combine(target, "ForeverBots", "ForeverBots.toc")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(target, "ForeverBots", "lib", "a.lua")));
        Assert.False(File.Exists(Path.Combine(target, "ForeverBots", "stale.lua")));
        Assert.False(Directory.Exists(Path.Combine(target, "ForeverBots-1.2")));
        Assert.False(Directory.Exists(Path.Combine(target, "foreverbots_old")));
        Assert.True(Directory.Exists(Path.Combine(target, "ForeverBotsExtra")));
        Assert.True(Directory.Exists(Path.Combine(target, "Other")));
        Assert.True(File.Exists(Path.Combine(target, "ForeverDots", "ForeverDots.toc")));
    }

    [Fact]
    public void SkipsMissingAddonsAndReportsFailuresPerAddon()
    {
        using var dir = new TempDir();
        var addons = dir.Combine("addons");
        Addon(addons, "ForeverBots");
        var game = dir.Combine("game");
        var result = AddonInstaller.Install(addons, game);
        Assert.Equal(["ForeverBots"], result.Installed);
        Assert.Empty(AddonInstaller.Install(dir.Combine("none"), game).Installed);

        File.WriteAllText(dir.Combine("blocker"), "a file where the game folder should be");
        var failed = AddonInstaller.Install(addons, dir.Combine("blocker"));
        Assert.Empty(failed.Installed);
        Assert.Contains("ForeverBots", failed.Failed.Keys);
        Addon(addons, "Custom");
        Assert.Equal(["Custom"], AddonInstaller.Install(addons, dir.Combine("g2"), ["Custom", "Missing"]).Installed);
    }

    [Fact]
    public void TheLanguageAddonBesideForeverBotsIsNotTakenForAnOldCopy()
    {
        using var dir = new TempDir();
        var addons = dir.Combine("addons");
        Addon(addons, "ForeverBots", "## Version: 1.0.1 Remastered");
        Addon(addons, "ForeverBotsLang", "## Version: 1.0.0 Remastered");
        Addon(addons, "ForeverBotsPanel", "## Version: 2.11.0");
        Addon(addons, "ForeverGMPanel", "## Version: 1.3.0");
        var game = dir.Combine("game");
        var target = Path.Combine(game, "Interface", "AddOns");
        Directory.CreateDirectory(Path.Combine(target, "ForeverBots-1.0.0-Remastered"));

        var result = AddonInstaller.Install(addons, game);
        Assert.Equal(["ForeverBots", "ForeverBotsLang", "ForeverBotsPanel", "ForeverGMPanel"], result.Installed);
        Assert.Empty(result.Kept);
        foreach (var name in result.Installed)
            Assert.True(File.Exists(Path.Combine(target, name, name + ".toc")), name);
        Assert.False(Directory.Exists(Path.Combine(target, "ForeverBots-1.0.0-Remastered")));
    }

    [Fact]
    public void ANewerCopyOfOxidesAddonsIsKeptAndAnOlderOneReplaced()
    {
        using var dir = new TempDir();
        var addons = dir.Combine("addons");
        Addon(addons, "ForeverBots", "## Version: 1.0.1 Remastered");
        Addon(addons, "ForeverBotsPanel", "## Version: 2.11.0");
        Addon(addons, "ForeverGMPanel", "## Version: 1.3.0");
        var game = dir.Combine("game");
        var target = Path.Combine(game, "Interface", "AddOns");
        Addon(target, "ForeverBotsPanel", "## Interface: 16001\n## Version: 2.12.0");
        Addon(target, "ForeverGMPanel", "## Version: 1.2.9");
        Addon(target, "ForeverBots", "## Version: 9.0.0");   // ours is always put in

        var result = AddonInstaller.Install(addons, game);
        Assert.Equal(["ForeverBotsPanel"], result.Kept);
        Assert.Equal(["ForeverBots", "ForeverGMPanel"], result.Installed);
        Assert.Contains("2.12.0", File.ReadAllText(Path.Combine(target, "ForeverBotsPanel", "ForeverBotsPanel.toc")));
        Assert.Equal("## Version: 1.3.0", File.ReadAllText(Path.Combine(target, "ForeverGMPanel", "ForeverGMPanel.toc")));
        Assert.Equal("## Version: 1.0.1 Remastered", File.ReadAllText(Path.Combine(target, "ForeverBots", "ForeverBots.toc")));
    }

    [Theory]
    [InlineData("## Version: 2.11.0", "2.11.0")]
    [InlineData("## Version: 1.0.1 Remastered", "1.0.1")]
    [InlineData("##Version: v3", "3.0.0")]
    [InlineData("## Title: x", null)]
    public void TocVersionReadsTheLeadingNumbers(string toc, string? expected)
    {
        using var dir = new TempDir();
        Addon(dir.Path, "A", toc);
        Assert.Equal(expected, AddonInstaller.TocVersion(Path.Combine(dir.Path, "A"), "A")?.ToString());
    }
}
