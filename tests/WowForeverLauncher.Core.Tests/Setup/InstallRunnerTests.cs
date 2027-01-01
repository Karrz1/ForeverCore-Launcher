using System.Diagnostics;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Bots;

namespace WowForeverLauncher.Core.Tests.Setup;

public class InstallRunnerTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>A package folder that still has to be installed, whose Install.sh is <paramref name="script"/>.</summary>
    private string Package(string script)
    {
        var root = _dir.Path;
        Directory.CreateDirectory(Path.Combine(root, "repack"));
        Directory.CreateDirectory(Path.Combine(root, "mysql", "bin"));
        Directory.CreateDirectory(Path.Combine(root, "secrets"));
        File.WriteAllText(Path.Combine(root, "repack", "install.ps1"), "");
        File.WriteAllText(Path.Combine(root, "mysql", "bin", OperatingSystem.IsWindows() ? "mysqld.exe" : "mysqld"), "");
        File.WriteAllText(Path.Combine(root, "Install.sh"), script.ReplaceLineEndings("\n"));
        return root;
    }

    private static async Task<(InstallResult Result, List<InstallStep> Steps, List<string> Lines)> Run(string root, CancellationToken cancel = default)
    {
        var steps = new List<InstallStep>();
        var lines = new List<string>();
        var result = await InstallRunner.RunAsync(root, "/games/wow", s => { lock (steps) steps.Add(s); }, l => { lock (lines) lines.Add(l); }, cancel, windows: false);
        return (result, steps, lines);
    }

    [Fact]
    public void A_step_line_gives_its_number_total_and_title_and_other_lines_give_nothing()
    {
        Assert.Equal(new InstallStep(4, 8, "Game data (maps) from your own client"), InstallRunner.ParseStep("[4/8] Game data (maps) from your own client"));
        Assert.Equal(new InstallStep(8, 8, "Starting the server (in the background)"), InstallRunner.ParseStep("[8/8] Starting the server (in the background)  "));
        Assert.Null(InstallRunner.ParseStep("Step 1/4: mapextractor"));
        Assert.Null(InstallRunner.ParseStep("[Warning] 3/8 something"));
        Assert.Null(InstallRunner.ParseStep("[3/8]"));
        Assert.Null(InstallRunner.ParseStep(null));
    }

    [Fact]
    public void The_install_starts_the_script_with_the_game_folder_and_no_window_and_nothing_to_type()
    {
        var unix = InstallRunner.CreateStart("/pkg", "/games/wow", windows: false);
        Assert.Equal("bash", unix.FileName);
        Assert.Equal([Path.Combine("/pkg", "Install.sh"), "-Gui", "-Client", "/games/wow"], unix.ArgumentList);
        Assert.Equal("/pkg", unix.WorkingDirectory);
        Assert.True(unix.RedirectStandardOutput && unix.RedirectStandardError && unix.RedirectStandardInput);
        Assert.True(unix.CreateNoWindow);
        Assert.False(unix.UseShellExecute);

        var windows = InstallRunner.CreateStart(@"C:\WoWForever", @"C:\Games\WoW", windows: true);
        Assert.EndsWith("powershell.exe", windows.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(@"C:\WoWForever", "repack", "install.ps1"), "-Gui", "-Client", @"C:\Games\WoW"], windows.ArgumentList);
        Assert.True(windows.RedirectStandardOutput && windows.CreateNoWindow);
    }

    [Fact]
    public void A_game_data_choice_is_handed_to_the_script_and_no_choice_leaves_the_script_to_decide()
    {
        Assert.DoesNotContain("-Data", InstallRunner.CreateStart("/pkg", "/games/wow", windows: false, GameDataPlan.Default).ArgumentList);

        var copy = InstallRunner.CreateStart("/pkg", "/games/wow", windows: false, new GameDataPlan(GameDataChoice.Reuse, "/old/server/data"));
        Assert.Equal(["-Data", "reuse", "-DataFrom", "/old/server/data"], copy.ArgumentList.Skip(4));

        var again = InstallRunner.CreateStart("/pkg", "/games/wow", windows: false, new GameDataPlan(GameDataChoice.Rebuild));
        Assert.Equal(["-Data", "rebuild"], again.ArgumentList.Skip(4));
        Assert.DoesNotContain("-DataFrom", again.ArgumentList);
    }

    [Fact]
    public void A_windows_package_whose_install_script_has_no_data_parameter_gets_no_game_data_choice()
    {
        var root = _dir.Path;
        Directory.CreateDirectory(Path.Combine(root, "repack"));
        var script = Path.Combine(root, "repack", "install.ps1");
        var reuse = new GameDataPlan(GameDataChoice.Reuse, @"E:\old\server\data");

        File.WriteAllText(script, "param([string]$Client, [switch]$SkipMaps, [switch]$NoStart, [switch]$Elevated, [switch]$Gui)\n$dataDone = $false\n");
        Assert.False(InstallRunner.TakesDataChoice(script));
        Assert.DoesNotContain("-Data", InstallRunner.CreateStart(root, @"C:\Games\WoW", windows: true, reuse).ArgumentList);
        Assert.DoesNotContain("-DataFrom", InstallRunner.CreateStart(root, @"C:\Games\WoW", windows: true, reuse).ArgumentList);

        File.WriteAllText(script, "param([string]$Client, [switch]$Gui, [string]$DataFrom, [ValidateSet('reuse', 'missing', 'rebuild')][string]$Data)\n");
        Assert.True(InstallRunner.TakesDataChoice(script));
        Assert.Equal(["-Data", "reuse", "-DataFrom", @"E:\old\server\data"], InstallRunner.CreateStart(root, @"C:\Games\WoW", windows: true, reuse).ArgumentList.Skip(8));

        Assert.True(InstallRunner.TakesDataChoice(Path.Combine(root, "missing.ps1")));
    }

    [Fact]
    public async Task A_finished_install_reports_every_step_in_order_and_every_line()
    {
        if (OperatingSystem.IsWindows())
            return;
        var root = Package("""
            echo "[1/3] Checking the folder"
            echo "Step 1/4: plain line"
            echo "a line on the error output" >&2
            echo "[2/3] Setting up the database"
            echo "[3/3] Starting the server"
            echo "args: $*"
            echo done > secrets/first-login.txt
            """);

        var (result, steps, lines) = await Run(root);

        Assert.Equal(InstallOutcome.Finished, result.Outcome);
        Assert.Equal([1, 2, 3], steps.Select(s => s.Number));
        Assert.All(steps, s => Assert.Equal(3, s.Total));
        Assert.Contains("Step 1/4: plain line", lines);
        Assert.Contains("a line on the error output", lines);
        Assert.Contains("args: -Gui -Client /games/wow", lines);
    }

    [Fact]
    public async Task A_script_that_says_why_it_stopped_gives_that_reason_and_the_step()
    {
        if (OperatingSystem.IsWindows())
            return;
        var root = Package("""
            echo "[1/8] a"
            echo "[2/8] b"
            echo "[3/8] Setting up the database"
            echo "Install stopped: Port 3307 is already used by another program."
            echo "Fix that and run Install.sh again"
            exit 1
            """);

        var (result, _, _) = await Run(root);

        Assert.Equal(InstallOutcome.Failed, result.Outcome);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(3, result.FailedStep);
        Assert.Equal("Port 3307 is already used by another program.", result.Reason);
    }

    [Fact]
    public async Task A_script_that_ends_well_but_leaves_the_package_uninstalled_is_a_failure()
    {
        if (OperatingSystem.IsWindows())
            return;
        var root = Package("""
            echo "[1/8] a"
            echo "last line"
            """);

        var (result, _, _) = await Run(root);

        Assert.Equal(InstallOutcome.Failed, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("last line", result.Reason);
    }

    [Fact]
    public async Task Cancelling_stops_the_script_and_what_it_started()
    {
        if (OperatingSystem.IsWindows())
            return;
        var pidFile = Path.Combine(_dir.Path, "child.pid");
        var root = Package($$"""
            echo "[1/8] a"
            sleep 60 &
            echo $! > '{{pidFile}}'
            wait
            """);
        using var cancel = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();

        var run = Run(root, cancel.Token);
        while (!File.Exists(pidFile) || new FileInfo(pidFile).Length == 0)
            await Task.Delay(20);
        var childPid = int.Parse((await File.ReadAllTextAsync(pidFile)).Trim());
        cancel.Cancel();
        var (result, steps, _) = await run;

        Assert.Equal(InstallOutcome.Cancelled, result.Outcome);
        Assert.Equal(1, result.FailedStep);
        Assert.Single(steps);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20));
        for (var wait = 0; wait < 100 && IsRunning(childPid); wait++)
            await Task.Delay(50);
        Assert.False(IsRunning(childPid));
    }

    /// <summary>A killed program that is not reaped yet (state Z) is gone for this test.</summary>
    private static bool IsRunning(int pid)
    {
        try
        {
            if (OperatingSystem.IsLinux() && File.Exists($"/proc/{pid}/stat"))
                return !File.ReadAllText($"/proc/{pid}/stat").Contains(") Z ");
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            return false;
        }
    }
}
