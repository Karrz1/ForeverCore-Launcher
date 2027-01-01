using WowForeverLauncher.Core.Tests.Server;
using System.Text;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Tests.Certificates;
using WowForeverLauncher.Trust.WinePrefix;

namespace WowForeverLauncher.Core.Tests.WinePrefix;

public class MacWinePrefixTests
{
    /// <summary>What <c>sysctl kern.procargs2</c> returns: argc, the executable path, NUL padding, the arguments, the environment, then the "apple" strings.</summary>
    private static byte[] ProcArgs(string executable, string[] arguments, string[] environment, int padding = 3)
    {
        var buffer = new List<byte>(BitConverter.GetBytes(arguments.Length));
        buffer.AddRange(Encoding.UTF8.GetBytes(executable + "\0"));
        buffer.AddRange(new byte[padding]);
        foreach (var text in arguments.Concat(environment).Append("").Concat(["executable_path=" + executable, ""]))
            buffer.AddRange(Encoding.UTF8.GetBytes(text + "\0"));
        return [.. buffer];
    }

    [Fact]
    public void ProcessArgumentsAreReadFromAKernelBuffer()
    {
        var parsed = ProcessArguments.Parse(ProcArgs("/usr/local/bin/wineserver", ["wineserver", "-p", "a b"], ["HOME=/Users/me", "WINEPREFIX=/Users/me/Library/Application Support/CrossOver/Bottles/wow", "EMPTY="]));

        Assert.NotNull(parsed);
        Assert.Equal("/usr/local/bin/wineserver", parsed.ExecutablePath);
        Assert.Equal(["wineserver", "-p", "a b"], parsed.Arguments);
        Assert.Equal(3, parsed.Environment.Count);
        Assert.Equal("/Users/me/Library/Application Support/CrossOver/Bottles/wow", parsed.Variable("WINEPREFIX"));
        Assert.Equal("", parsed.Variable("EMPTY"));
        Assert.Null(parsed.Variable("PATH"));
        Assert.Null(parsed.Variable("WINE"));   // a variable that only starts with the name is another variable
    }

    [Fact]
    public void AnEmptyArgumentDoesNotEndTheArgumentsAndABrokenBufferIsRefused()
    {
        var parsed = ProcessArguments.Parse(ProcArgs("/bin/x", ["x", "", "y"], ["A=1"], padding: 0));
        Assert.Equal(["x", "", "y"], parsed!.Arguments);
        Assert.Equal(["A=1"], parsed.Environment);

        Assert.Null(ProcessArguments.Parse([]));
        Assert.Null(ProcessArguments.Parse([1, 0, 0]));
        Assert.Null(ProcessArguments.Parse(BitConverter.GetBytes(5)));
        Assert.Null(ProcessArguments.Parse([.. BitConverter.GetBytes(-1), .. "/bin/x\0"u8.ToArray()]));
        Assert.Null(ProcessArguments.Parse([.. BitConverter.GetBytes(3), .. "/bin/x\0\0a\0"u8.ToArray()]));
    }

    [MacFact]   // POSIX paths: only meaningful on a Mac
    public void AWineserverServesWineprefixOrTheDefaultInTheHomeOfItsEnvironment()
    {
        ProcessArguments Server(params string[] environment) => new("/opt/homebrew/bin/wineserver", ["wineserver"], environment);

        Assert.Equal("/Users/a/bottle", MacWineServerProbe.WinePrefixOf(Server("HOME=/Users/a", "WINEPREFIX=/Users/a/bottle")));
        Assert.Equal("/Users/a/.wine", MacWineServerProbe.WinePrefixOf(Server("HOME=/Users/a")));
        Assert.Equal("/Users/a/.wine", MacWineServerProbe.WinePrefixOf(Server("WINEPREFIX=", "HOME=/Users/a")));
        Assert.Null(MacWineServerProbe.WinePrefixOf(Server("PATH=/usr/bin")));
    }

    [Fact]
    public void TheKernelsOwnBufferOfThisProcessParses()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        var parsed = MacWineServerProbe.ReadArguments(Environment.ProcessId);

        Assert.NotNull(parsed);
        Assert.NotEmpty(parsed.Arguments);
        Assert.NotEmpty(parsed.Environment);
        Assert.NotNull(parsed.Variable("PATH"));
        Assert.Null(MacWineServerProbe.ReadArguments(int.MaxValue));
    }

    [Fact]
    public void NoWineserverRunsForAnUnusedPrefixOnMac()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var dir = new TempDir();
        Assert.False(new MacWineServerProbe().IsRunning(dir.Path));
        Assert.IsType<MacWineServerProbe>(WineServerProbe.ForThisSystem());
    }

    [Fact]
    public void TheProcProbeSeesNothingWhereThereIsNoProcFileSystem()
    {
        if (Directory.Exists("/proc"))
            return;
        using var dir = new TempDir();
        Assert.False(new ProcWineServerProbe().IsRunning(dir.Path));
    }

    private static string Prefix(string path)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "system.reg"), "WINE REGISTRY Version 2\n");
        return path;
    }

    [Fact]
    public void KnownMacPrefixesAreHomebrewCrossOverAndWhiskyWithASystemReg()
    {
        using var dir = new TempDir();
        var home = dir.File("me");
        var wine = Prefix(Path.Combine(home, ".wine"));
        var crossOver = Path.Combine(home, "Library", "Application Support", "CrossOver", "Bottles");
        var b = Prefix(Path.Combine(crossOver, "B"));
        var a = Prefix(Path.Combine(crossOver, "A"));
        Directory.CreateDirectory(Path.Combine(crossOver, "no-registry-yet"));
        var whisky = Prefix(Path.Combine(home, "Library", "Containers", "com.isaacmarovitz.Whisky", "Bottles", "5B7C"));

        Assert.Equal([wine, a, b, whisky], WinePrefixLocator.MacPrefixes(home));
        Assert.Empty(WinePrefixLocator.MacPrefixes(dir.File("nobody")));
    }

    [Fact]
    public void ThePrefixOfTheLaunchEnvironmentIsTheOnlyOneUsedAndWithoutOneEveryKnownPrefixIs()
    {
        using var dir = new TempDir();
        var home = dir.File("me");
        var wine = Prefix(Path.Combine(home, ".wine"));
        var steam = Path.Combine(home, "compat");
        var pfx = Prefix(Path.Combine(steam, "pfx"));
        var whisky = Prefix(Path.Combine(home, "Library", "Containers", "com.isaacmarovitz.Whisky", "Bottles", "5B7C"));
        var probe = new NeverRunning();

        var all = WinePrefixTrusts.ForMac(null, home, probe);
        Assert.Equal([$"the Wine prefix {wine}", $"the Wine prefix {whisky}"], all.Select(t => t.Description));

        var named = WinePrefixTrusts.ForMac(new Dictionary<string, string> { ["WINEPREFIX"] = steam }, home, probe);
        Assert.Equal([$"the Wine prefix {pfx}"], named.Select(t => t.Description));

        var tilde = WinePrefixTrusts.ForMac(new Dictionary<string, string> { ["WINEPREFIX"] = "~/.wine" }, home, probe);
        Assert.Equal([$"the Wine prefix {wine}"], tilde.Select(t => t.Description));

        // a named prefix that does not exist (yet) falls back to the known ones
        var fallback = WinePrefixTrusts.ForMac(new Dictionary<string, string> { ["WINEPREFIX"] = dir.File("gone") }, home, probe);
        Assert.Equal(2, fallback.Count);
    }

    [Fact]
    public async Task ThePrefixGetsTheCaThroughTheRegistryFileLikeOnLinux()
    {
        using var dir = new TempDir();
        var home = dir.File("me");
        var prefix = Path.Combine(home, ".wine");
        Directory.CreateDirectory(prefix);
        File.WriteAllText(Path.Combine(prefix, "system.reg"), "WINE REGISTRY Version 2\n;; All keys relative to REGISTRY\\\\Machine\n\n#arch=win64\n\n");
        var trusts = WinePrefixTrusts.ForMac(null, home, new NeverRunning());
        var trust = Assert.Single(trusts);
        var ca = TestPki.Bundle.CaCertPem;

        Assert.False(trust.IsTrusted(ca));
        Assert.True((await trust.TrustAsync(ca)).IsOk);
        Assert.True(trust.IsTrusted(ca));
        Assert.True((await trust.UntrustAsync(ca)).IsOk);
        Assert.False(trust.IsTrusted(ca));
    }

    private sealed class NeverRunning : IWineServerProbe
    {
        public bool IsRunning(string prefixDirectory) => false;
    }
}
