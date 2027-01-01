using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Client;

namespace WowForeverLauncher.Core.Tests.Setup;

public class MacLaunchTests
{
    private static readonly Dictionary<string, string> NoEnv = [];

    private static GameFolder Native(SetupFixture f, bool executable = true, bool present = true)
    {
        var root = MacClientFixture.Make(f.Dir.Combine("World of Warcraft"), executable: executable);
        var game = ClientBuildInfo.GameDirIn(root, f.Catalog)!;
        if (!present)
            File.Delete(game.ExePath);
        return game;
    }

    [Fact]
    public void AnEmptyCommandStartsTheNativeProgramDirectlyAndNeedsNoWine()
    {
        using var f = new SetupFixture();
        var game = Native(f);

        var result = f.Engine().CheckCommand("", NoEnv, game);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.True(result.CanContinue);
        Assert.Equal(game.ExePath, result.Value!.Program);
        Assert.Equal([game.ExePath, "-config", "ForeverLauncher.wtf"], result.Value.CommandLine);   // the program, then the game's default arguments
        Assert.Contains("World of Warcraft.app/Contents/MacOS/World of Warcraft", result.Value.Program);
    }

    [Fact]
    public void AMissingNativeProgramFailsWithAWayOut()
    {
        using var f = new SetupFixture();
        var game = Native(f, present: false);

        var result = f.Engine().CheckCommand("", NoEnv, game);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("does not exist", result.Message);
        Assert.Null(result.Value!.Program);
        Assert.Contains("Battle.net", result.Advice);
    }

    [Fact]
    public void ANativeProgramThatMayNotRunIsNotStarted()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var f = new SetupFixture();
        var game = Native(f, executable: false);

        var result = f.Engine().CheckCommand("", NoEnv, game);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("chmod +x", result.Advice);
    }

    [Fact]
    public void AWindowsProgramWithAnEmptyCommandStillWarnsOffWindows()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var f = new SetupFixture();
        var dir = ClientFixture.MakeClient(f.Dir.Combine("wow"), ("wowf", "1.60.1.70888", ""));
        var game = ClientBuildInfo.GameDirIn(dir, f.Catalog)!;

        Assert.Equal(SetupStatus.Warning, f.Engine().CheckCommand("", NoEnv, game).Status);
    }

    [Fact]
    public void AWineCommandStillWorksForTheWindowsProgram()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var f = new SetupFixture();
        var bin = f.Dir.Combine("bin");
        Directory.CreateDirectory(bin);
        var wine = Path.Combine(bin, "wine");
        File.WriteAllText(wine, "#!/bin/sh\n");
        SetupFixture.MakeExecutable(wine);
        var dir = ClientFixture.MakeClient(f.Dir.Combine("wow"), ("wowf", "1.60.1.70888", ""));
        var game = ClientBuildInfo.GameDirIn(dir, f.Catalog)!;

        var result = f.Engine().CheckCommand("wine {exe}", NoEnv, game);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Equal(wine, result.Value!.Program);
    }
}
