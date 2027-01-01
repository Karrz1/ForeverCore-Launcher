using System.Diagnostics;
using WowForeverLauncher.Core.Game;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Tests;

public class LaunchTemplateTests
{
    private static readonly GameLaunch Launch = new("/games/Wow Forever/_forever_", "Wow.exe", "-config ForeverLauncher.wtf");
    // the executable is joined with the platform's separator ("\\" on Windows)
    private static readonly string Exe = Path.Combine("/games/Wow Forever/_forever_", "Wow.exe");

    [Fact]
    public void SplitsLikeAShell()
    {
        Assert.Equal(["a", "b c", "d e", "f\"g", "h i"], LaunchTemplate.Split("a \"b c\" 'd e' \"f\\\"g\" h\\ i"));
        Assert.Equal(["", "x"], LaunchTemplate.Split("'' x"));
        Assert.Empty(LaunchTemplate.Split("   "));
    }

    [Fact]
    public void UnclosedQuoteIsAnError() => Assert.Throws<FormatException>(() => LaunchTemplate.Split("run \"oops"));

    [Fact]
    public void EmptyTemplateRunsTheExecutableDirectly()
        => Assert.Equal([Exe, "-config", "ForeverLauncher.wtf"], LaunchTemplate.Expand("", Launch));

    [Fact]
    public void PathsWithSpacesStayOneArgumentAndArgsExpandToSeveral()
        => Assert.Equal(["/opt/my tool/run", "--prefix", "/games/Wow Forever/_forever_", Exe, "-config", "ForeverLauncher.wtf"],
            LaunchTemplate.Expand("\"/opt/my tool/run\" --prefix {gameDir} {exe} {args}", Launch));

    [Fact]
    public void PlaceholderInsideAWordIsReplacedInPlace()
        => Assert.Equal(["--exe=Wow.exe", "x:/games/Wow Forever/_forever_"], LaunchTemplate.Expand("--exe={exeName} x:{gameDir}", Launch));
}

public class CommandGameRunnerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fl-game").FullName;
    private readonly List<int> _started = [];

    /// <summary>A "game": a copy of sleep named like the game executable, so /proc reports that name.</summary>
    private GameLaunch MakeGame(string exeName = "FakeGame.exe")
    {
        var sleep = new[] { "/usr/bin/sleep", "/bin/sleep" }.First(File.Exists);
        File.Copy(sleep, Path.Combine(_dir, exeName));
        File.SetUnixFileMode(Path.Combine(_dir, exeName), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new GameLaunch(_dir, exeName, "300");
    }

    public void Dispose()
    {
        foreach (var pid in _started)
            try { Process.GetProcessById(pid).Kill(); } catch (ArgumentException) { } catch (InvalidOperationException) { }
        Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task StartsTheExecutableDirectly()
    {
        if (!OperatingSystem.IsLinux()) return;
        var game = await new CommandGameRunner("").StartAsync(MakeGame());
        _started.Add(game.ProcessId);
        Assert.False(game.HasExited);
        Assert.True(LinuxProcessMemory.CanOpen(game.ProcessId));
    }

    [Fact]
    public async Task FindsAGameThatItsLauncherCommandLeftOrphaned()
    {
        if (!OperatingSystem.IsLinux()) return;
        // The wrapper starts the game in the background and exits at once, as many launch tools do: the game is orphaned, then adopted by us.
        var runner = new CommandGameRunner("sh -c '(\"$0\" \"$@\" &)' {exe} {args}");
        var game = await runner.StartAsync(MakeGame());
        _started.Add(game.ProcessId);
        Assert.Equal(Environment.ProcessId, LinuxProcessTree.ParentOf(game.ProcessId));
        Assert.True(LinuxProcessMemory.CanOpen(game.ProcessId));
    }

    [Fact]
    public async Task IgnoresWrappersThatOnlyCarryTheGamePathInTheirArguments()
    {
        if (!OperatingSystem.IsLinux()) return;
        // "sh -c 'sleep 1 …' /path/FakeGame.exe": the wrapper's arguments contain the game's path but its program is sh.
        var runner = new CommandGameRunner("sh -c 'sleep 2; exit 0' {exe}") { FindTimeout = TimeSpan.FromSeconds(3) };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => runner.StartAsync(MakeGame()));
        Assert.Contains("did not appear", ex.Message);
    }

    /// <summary>Reports the given pids one search after another; the first one has ended by the time it is opened.</summary>
    private sealed class VanishingFinder(params int[][] searches) : GameProcessFinder
    {
        private int _search;

        public override IEnumerable<int> Find(string exeName) => searches[Math.Min(_search++, searches.Length - 1)];

        public override IGameProcess Open(int pid) => pid == 1001
            ? throw new ArgumentException($"Process with an id of {pid} is not running.")
            : new FoundProcess(pid);
    }

    private sealed class FoundProcess(int pid) : IGameProcess
    {
        public int ProcessId => pid;
        public bool HasExited => false;
        public IProcessMemory OpenMemory() => throw new NotSupportedException();
        public Task WaitForExitAsync(CancellationToken cancel = default) => Task.CompletedTask;
        public void Dispose() { }
    }

    [Fact]
    public async Task A_game_process_that_ended_before_it_was_opened_is_passed_over()
    {
        if (!OperatingSystem.IsLinux()) return;
        // a player, 0.1.39.1: the found Wow.exe was gone when it was opened, and the ArgumentException closed the launcher
        var runner = new CommandGameRunner("sh -c 'sleep 3'") { Finder = new VanishingFinder([], [1001], [1001, 1002]), FindTimeout = TimeSpan.FromSeconds(10) };
        using var game = await runner.StartAsync(MakeGame());
        Assert.Equal(1002, game.ProcessId);
    }

    [Fact]
    public void An_access_violation_at_the_start_is_told_in_hex_with_what_to_do()
    {
        Assert.Equal("0xC0000005", CommandGameRunner.ExitCodeText(unchecked((int)0xC0000005)));
        Assert.Equal("7", CommandGameRunner.ExitCodeText(7));
        Assert.Contains("Press PLAY again", CommandGameRunner.ExitMessage(unchecked((int)0xC0000005)));
        Assert.Contains("code 7", CommandGameRunner.ExitMessage(7));
    }

    [Fact]
    public async Task ReportsACommandThatFailsEarly()
    {
        if (!OperatingSystem.IsLinux()) return;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new CommandGameRunner("sh -c 'exit 7'").StartAsync(MakeGame()));
        Assert.Contains("code 7", ex.Message);
    }

    [Fact]
    public async Task ReportsAMissingProgram()
    {
        if (!OperatingSystem.IsLinux()) return;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new CommandGameRunner("/nonexistent/tool {exe}").StartAsync(MakeGame()));
        Assert.Contains("/nonexistent/tool", ex.Message);
    }

    [Fact]
    public async Task EnvironmentValuesCanUsePlaceholders()
    {
        if (!OperatingSystem.IsLinux()) return;
        var marker = Path.Combine(_dir, "env.txt");
        var env = new Dictionary<string, string> { ["GAME_FOLDER"] = "{gameDir}" };
        var runner = new CommandGameRunner($"sh -c 'echo \"$GAME_FOLDER\" > \"{marker}\"; (\"$0\" \"$@\" &)' {{exe}} {{args}}", env);
        var game = await runner.StartAsync(MakeGame());
        _started.Add(game.ProcessId);
        Assert.Equal(_dir, (await File.ReadAllTextAsync(marker)).Trim());
    }
}

public class ShellFallbackTests
{
    [Theory]
    [InlineData(50, true)]    // "The request is not supported" (a player)
    [InlineData(740, true)]   // "The requested operation requires elevation"
    [InlineData(5, true)]     // access denied
    [InlineData(6, true)]     // "The handle is invalid" (a player)
    [InlineData(2, false)]    // file not found: the shell cannot do better
    [InlineData(193, false)]  // not a valid program
    public void WindowsRetriesThroughTheShellOnlyWhenItCanHelp(int code, bool retry)
        => Assert.Equal(retry, CommandGameRunner.ShellFallback(new System.ComponentModel.Win32Exception(code)));
}
