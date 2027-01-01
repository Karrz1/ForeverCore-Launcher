using System.Diagnostics;
using System.Text;
using WowForeverLauncher.Core.Game;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Tests.Game;

[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public class MacGameProcessTests : IDisposable
{
    private const string Wine = "/Applications/Wine/bin/wine64-preloader";
    private const string Native = "World of Warcraft.app/Contents/MacOS/World of Warcraft";

    private readonly string _dir = Directory.CreateTempSubdirectory("macgame").FullName;
    private readonly List<Process> _started = [];

    public void Dispose()
    {
        foreach (var p in _started)
        {
            try { p.Kill(); } catch (InvalidOperationException) { }
            p.Dispose();
        }
        Directory.Delete(_dir, true);
    }

    private Process Sleep()
    {
        var info = new ProcessStartInfo("/bin/sleep") { UseShellExecute = false, WorkingDirectory = _dir };
        info.ArgumentList.Add("300");
        var process = Process.Start(info)!;
        _started.Add(process);
        return process;
    }

    // ---- the matching rule (runs everywhere) -----------------------------------------------------------------------------------

    [Theory]
    // the program itself is the game: by process name, or by the file behind it
    [InlineData("Wow.exe", "Wow.exe", "/games/wow/Wow.exe", "Wow.exe", true)]
    [InlineData("Wow.exe", "wow.exe", null, "", true)]
    [InlineData("Wow.exe", "native", "/games/wow/WOW.EXE", "", true)]
    // the native client: ExeName is a relative path, only its file counts; the kernel cuts the process name to 15-16 characters
    [InlineData(Native, "World of Warcraft", "/g/_forever_/World of Warcraft Forever.app/Contents/MacOS/World of Warcraft", "/g/x/World of Warcraft|-config|ForeverLauncher.wtf", true)]
    [InlineData(Native, "World of Warcra", "/g/x/World of Warcraft", "", true)]
    [InlineData(Native, "World of Warcra", null, "", true)]
    [InlineData(Native, "World of Warcraft", null, "", true)]
    [InlineData(Native, "bash", "/g/x/World of Warcraft", "", true)]
    [InlineData(Native, "World of Warcraft Forever", null, "", false)]
    [InlineData(Native, "World of", null, "", false)]
    [InlineData(Native, "Finder", "/System/Library/CoreServices/Finder.app/Contents/MacOS/Finder", "Finder", false)]
    [InlineData(Native, "wine64-preloader", Wine, @"wine64-preloader|C:\Games\Wow.exe", false)]
    [InlineData("Wow.exe", "Wow.exe", "/g/Wow.exe", "", true)]
    // a Wine loader (a file whose name starts with "wine") that carries the game in its arguments
    [InlineData("Wow.exe", "wine64-preloader", Wine, @"wine64-preloader|C:\Games\Wow.exe|-config|ForeverLauncher.wtf", true)]
    [InlineData("Wow.exe", "wine-preloader", "/opt/homebrew/bin/wine-preloader", "wine-preloader|Z:/games/wow/Wow.exe", true)]
    [InlineData("Wow.exe", "wineloader", "/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wineloader", @"wineloader|c:\wow\WOW.EXE", true)]
    [InlineData("Wow.exe", "wine", "/usr/local/bin/WINE", "wine|/Users/me/games/wow/Wow.exe", true)]
    // without a path the process name tells it is a loader
    [InlineData("Wow.exe", "wine64-preloader", null, @"wine64-preloader|C:\Games\Wow.exe", true)]
    // not the game: another program, a loader running something else, a lookalike name, nothing to read
    [InlineData("Wow.exe", "bash", "/bin/bash", @"bash|-c|C:\Games\Wow.exe", false)]
    [InlineData("Wow.exe", "wine64-preloader", Wine, @"wine64-preloader|C:\Games\Other.exe", false)]
    [InlineData("WowB.exe", "wine64-preloader", Wine, @"wine64-preloader|C:\Games\Wow.exe", false)]
    [InlineData("Wow.exe", "wine64-preloader", Wine, @"wine64-preloader|C:\Games\Wow.exe.bak", false)]
    [InlineData("Wow.exe", "wine64-preloader", Wine, @"wine64-preloader|NotWow.exe", false)]
    [InlineData("Wow.exe", "wine64-preloader", Wine, @"wine64-preloader|C:\Games\Wow.exe\", false)]
    [InlineData("Wow.exe", "wine64-preloader", Wine, "", false)]
    // "wine start ... Wow.exe" only starts the game and ends: not the game
    [InlineData("Wow.exe", "wine64-preloader", Wine, @"wine64-preloader|C:\windows\system32\start.exe|/exec|/unix|/games/Wow.exe", false)]
    [InlineData("Wow.exe", "wine", "/usr/local/bin/wine", "wine|start|/unix|/games/Wow.exe", false)]
    [InlineData("Wow.exe", "wine64-preloader", Wine, @"wine64-preloader|C:\games\Wow.exe|-start", true)]
    public void Matches_by_name_or_by_the_game_in_a_wine_loaders_arguments(string exeName, string procName, string? exePath, string argv, bool expected)
    {
        string[] arguments = argv.Length == 0 ? [] : argv.Split('|');

        Assert.Equal(expected, MacGameProcessFinder.Matches(exeName, procName, exePath, arguments));
    }

    [Fact]
    public void Wine_is_told_by_the_programs_file_name_or_process_name()
    {
        Assert.True(MacGameProcessFinder.IsWineProgram("wine64-preloader", Wine));
        Assert.True(MacGameProcessFinder.IsWineProgram("wine64-preloader", null));
        Assert.True(MacGameProcessFinder.IsWineProgram("whatever", "/opt/wine/bin/wineloader"));
        Assert.False(MacGameProcessFinder.IsWineProgram("World of Warcraft", "/g/x/World of Warcraft"));
        Assert.False(MacGameProcessFinder.IsWineProgram("World of Warcra", null));
        Assert.False(MacGameProcessFinder.IsWineProgram(null, null));
    }

    [Fact]
    public void The_key_patch_sees_wine_on_macOS_only_for_a_wine_game_process()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        var finder = new MacGameProcessFinder();
        var wine = WineDetector.MacGameUnderWine;
        try
        {
            // opening a native program (the test host) clears a stale "Wine" answer
            WineDetector.MacGameUnderWine = true;
            using (finder.Open(Environment.ProcessId))
                Assert.False(WineDetector.GameUnderWine);

            WineDetector.MacGameUnderWine = true;
            Assert.True(WineDetector.GameUnderWine);
        }
        finally
        {
            WineDetector.MacGameUnderWine = wine;
        }
    }

    [Fact]
    public void FileName_cuts_at_the_last_slash_or_backslash()
    {
        Assert.Equal("Wow.exe", MacGameProcessFinder.FileName(@"C:\Games\Wow.exe"));
        Assert.Equal("Wow.exe", MacGameProcessFinder.FileName("/a/b/Wow.exe"));
        Assert.Equal("Wow.exe", MacGameProcessFinder.FileName(@"Z:/a\b/Wow.exe"));
        Assert.Equal("Wow.exe", MacGameProcessFinder.FileName("Wow.exe"));
        Assert.Null(MacGameProcessFinder.FileName("/a/b/"));
        Assert.Null(MacGameProcessFinder.FileName(""));
        Assert.Null(MacGameProcessFinder.FileName(null));
    }

    // ---- KERN_PROCARGS2 (runs everywhere) --------------------------------------------------------------------------------------

    private static byte[] ProcArgs2(int argc, string execPath, string[] args, string[] environment)
    {
        var bytes = new List<byte>(BitConverter.GetBytes(argc));
        bytes.AddRange(Encoding.UTF8.GetBytes(execPath));
        bytes.AddRange(new byte[] { 0, 0, 0 });   // the kernel pads the program path with NULs
        foreach (var text in args.Concat(environment))
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(text));
            bytes.Add(0);
        }
        return [.. bytes];
    }

    [Fact]
    public void KERN_PROCARGS2_is_read_as_program_path_and_arguments_without_the_environment()
    {
        var data = ProcArgs2(3, Wine, ["wine64-preloader", @"C:\Games\Wow.exe", "-config ForeverLauncher.wtf"], ["HOME=/Users/me", "WINEPREFIX=/x"]);

        var parsed = MacProcessTree.ParseProcessArguments(data);

        Assert.NotNull(parsed);
        Assert.Equal(Wine, parsed.Value.ExecPath);
        Assert.Equal(["wine64-preloader", @"C:\Games\Wow.exe", "-config ForeverLauncher.wtf"], parsed.Value.Arguments);
    }

    [Fact]
    public void KERN_PROCARGS2_with_cut_or_odd_data_gives_what_is_there()
    {
        Assert.Equal(["a"], MacProcessTree.ParseProcessArguments(ProcArgs2(2, "/bin/x", ["a"], []))!.Value.Arguments);
        Assert.Equal(["a", "", "b"], MacProcessTree.ParseProcessArguments(ProcArgs2(3, "/bin/x", ["a", "", "b"], ["E=1"]))!.Value.Arguments);
        Assert.Empty(MacProcessTree.ParseProcessArguments(ProcArgs2(0, "/bin/x", [], ["E=1"]))!.Value.Arguments);
        Assert.Null(MacProcessTree.ParseProcessArguments([]));
        Assert.Null(MacProcessTree.ParseProcessArguments([1, 0, 0]));
        Assert.Null(MacProcessTree.ParseProcessArguments([255, 255, 255, 255, 65, 0]));
        Assert.Null(MacProcessTree.ParseProcessArguments([1, 0, 0, 0, 65, 66]));
    }

    // ---- the real thing (macOS only) -------------------------------------------------------------------------------------------

    [Fact]
    public void The_current_process_is_found_by_name_and_path()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        int self = Environment.ProcessId;

        var info = MacProcessTree.InfoOf(self);

        Assert.NotNull(info);
        Assert.Equal(self, info.Value.Pid);
        Assert.False(info.Value.IsZombie);
        Assert.False(string.IsNullOrEmpty(info.Value.Name));
        Assert.Contains(self, MacProcessTree.AllPids());
        var path = MacProcessTree.ExePath(self);
        Assert.NotNull(path);
        Assert.Equal(ProcessScan.Canonical(Environment.ProcessPath!), path);
        Assert.True(MacProcessTree.IsAlive(self));
        var (execPath, arguments) = MacProcessTree.ProcessArguments(self)!.Value;
        Assert.Equal(path, ProcessScan.Canonical(execPath));
        Assert.NotEmpty(arguments);
        Assert.True(MacGameProcessFinder.Matches(info.Value.Name, info.Value.Name, path, []));
        Assert.True(MacGameProcessFinder.Matches(Path.GetFileName(path), null, path, []));
        // the launcher is never the game it looks for
        Assert.DoesNotContain(self, new MacGameProcessFinder().Find(info.Value.Name));
    }

    [Fact]
    public void A_started_program_is_found_with_its_parent_arguments_and_working_folder()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        var child = Sleep();

        var info = MacProcessTree.InfoOf(child.Id);

        Assert.NotNull(info);
        Assert.Equal("sleep", info.Value.Name);
        Assert.Equal(Environment.ProcessId, info.Value.ParentPid);
        var (execPath, arguments) = MacProcessTree.ProcessArguments(child.Id)!.Value;
        Assert.Equal("/bin/sleep", execPath);
        Assert.Equal("sleep", Path.GetFileName(arguments[0]));
        Assert.Equal("300", arguments[^1]);
        Assert.Equal("/bin/sleep", MacProcessTree.ExePath(child.Id));
        Assert.Equal(ProcessScan.Canonical(_dir), ProcessScan.Canonical(MacProcessTree.WorkingDirectory(child.Id)!));
        Assert.True(MacProcessTree.IsAlive(child.Id));
        Assert.False(MacProcessTree.IsZombie(child.Id));
    }

    [Fact]
    public void The_finder_finds_a_new_process_by_name_and_sees_it_end()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        var finder = GameProcessFinder.Create();
        Assert.IsType<MacGameProcessFinder>(finder);
        var before = finder.Find("sleep").ToHashSet();
        var child = Sleep();

        var fresh = finder.Find("sleep").Where(p => !before.Contains(p)).ToList();

        Assert.Equal([child.Id], fresh);
        Assert.Empty(finder.Find("DefinitelyNotAGame.exe"));
        Assert.True(RunningGame.IsRunning(["DefinitelyNotAGame.exe", "SLEEP"]));
        Assert.False(RunningGame.IsRunning(["DefinitelyNotAGame.exe"]));
        using var game = finder.Open(child.Id);
        Assert.Equal(child.Id, game.ProcessId);
        Assert.False(game.HasExited);
        var wait = game.WaitForExitAsync();
        Assert.False(wait.IsCompleted);

        child.Kill();
        child.WaitForExit();

        Assert.True(wait.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(game.HasExited);
        Assert.DoesNotContain(child.Id, finder.Find("sleep"));
    }

    [Fact]
    public void A_game_process_opens_its_memory_through_the_task_port()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var game = GameProcessFinder.Create().Open(Environment.ProcessId);

        using var memory = game.OpenMemory();

        Assert.NotEmpty(memory.Regions().Take(1));
    }
}
