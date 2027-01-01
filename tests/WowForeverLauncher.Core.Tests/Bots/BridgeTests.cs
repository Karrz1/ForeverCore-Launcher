using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

internal sealed class FakePython(string exe, bool ready) : IPythonProvisioner
{
    public string PythonExe { get; } = exe;
    public bool IsReady { get; set; } = ready;
    public int Ensured { get; private set; }
    public bool Removed { get; private set; }
    public Exception? Fail { get; set; }

    public Task EnsureAsync(AiJobStatus status, CancellationToken cancel)
    {
        Ensured++;
        if (Fail is not null)
            throw Fail;
        IsReady = true;
        return Task.CompletedTask;
    }

    public void Remove() { Removed = true; IsReady = false; }
}

public class BridgeTests
{
    private static (AiBridge Bridge, FakeRunner Runner, FakeLister Lister, BotPaths Paths, FakePython Python) Make(TempDir dir, bool pythonReady = true)
    {
        var paths = dir.BotPaths();
        Directory.CreateDirectory(paths.ToolsDir);
        File.WriteAllText(paths.BridgeScript, "# bridge");
        var python = new FakePython(Path.Combine(paths.PythonDir, "bin", "python"), pythonReady);
        var runner = new FakeRunner();
        var lister = new FakeLister();
        return (new AiBridge(paths, python, runner, lister), runner, lister, paths, python);
    }

    private static AiChoice Choice(bool swearing = false) => new() { On = true, Model = "lfm3:1.7b", Workers = 3, Swearing = swearing };

    [Fact]
    public void Arguments_pass_model_workers_log_and_no_swearing()
    {
        using var dir = new TempDir();
        var (bridge, _, _, paths, _) = Make(dir);
        Assert.Equal([paths.BridgeScript, paths.BridgeDir, "--model", "lfm3:1.7b", "--workers", "3", "--no-swearing", "--log", paths.LogFile], bridge.Arguments(Choice()));
        Assert.DoesNotContain("--no-swearing", bridge.Arguments(Choice(swearing: true)));
    }

    [Fact]
    public async Task Start_runs_the_venv_python_in_the_tools_folder()
    {
        using var dir = new TempDir();
        var (bridge, runner, _, paths, python) = Make(dir);

        Assert.True(await bridge.StartAsync(Choice(), default));

        var spec = runner.Started.Single();
        Assert.Equal(python.PythonExe, spec.FileName);
        Assert.Equal(paths.ToolsDir, spec.WorkingDirectory);
        Assert.Equal(bridge.Arguments(Choice()), spec.Arguments);
        Assert.True(Directory.Exists(paths.BridgeDir));
    }

    [Fact]
    public async Task Start_does_nothing_when_off_unready_or_already_running()
    {
        using var dir = new TempDir();
        var (bridge, runner, lister, paths, python) = Make(dir);

        Assert.False(await bridge.StartAsync(new AiChoice { On = false, Model = "m" }, default));
        Assert.False(await bridge.StartAsync(new AiChoice { On = true, Model = "" }, default));
        python.IsReady = false;
        Assert.False(await bridge.StartAsync(Choice(), default));
        python.IsReady = true;
        File.Delete(paths.BridgeScript);
        Assert.False(await bridge.StartAsync(Choice(), default));
        File.WriteAllText(paths.BridgeScript, "");

        lister.Entries.Add(new ProcessEntry(55, "python", python.PythonExe, $"{python.PythonExe} {paths.BridgeScript} --model x"));
        Assert.True(await bridge.StartAsync(Choice(), default));
        Assert.Empty(runner.Started);
    }

    [Fact]
    public async Task Running_matches_our_python_and_other_finds_a_hand_started_bridge()
    {
        using var dir = new TempDir();
        var (bridge, _, lister, paths, python) = Make(dir);
        lister.Entries.Add(new ProcessEntry(1, "python", python.PythonExe, $"{python.PythonExe} {paths.BridgeScript}"));
        lister.Entries.Add(new ProcessEntry(2, "python3", "/usr/bin/python3", "/usr/bin/python3 /x/bot_bridge_ollama.py --model \"my model:7b\" --workers 3"));
        lister.Entries.Add(new ProcessEntry(3, "python3", "/usr/bin/python3", "/usr/bin/python3 manage.py"));
        lister.Entries.Add(new ProcessEntry(4, "python", python.PythonExe, $"{python.PythonExe} other.py")); // ours but not the bridge

        Assert.Equal([1], (await bridge.RunningAsync(default)).Select(e => e.Pid));
        Assert.True(await bridge.IsRunningAsync(default));
        Assert.Equal(new AiOther(2, "my model:7b", 3), await bridge.FindOtherAsync(default));

        lister.Entries.RemoveAll(e => e.Pid == 2);
        Assert.Null(await bridge.FindOtherAsync(default));
    }

    [Fact]
    public async Task Other_reads_an_unquoted_model_and_missing_workers()
    {
        using var dir = new TempDir();
        var (bridge, _, lister, _, _) = Make(dir);
        lister.Entries.Add(new ProcessEntry(9, "python", "python", "python bot_bridge_ollama.py --model=llama3.2:3b"));
        Assert.Equal(new AiOther(9, "llama3.2:3b", 0), await bridge.FindOtherAsync(default));
    }

    [Fact]
    public async Task Stop_kills_only_our_bridge()
    {
        using var dir = new TempDir();
        var (bridge, runner, lister, paths, python) = Make(dir);
        lister.Entries.Add(new ProcessEntry(1, "python", python.PythonExe, $"{python.PythonExe} {paths.BridgeScript}"));
        lister.Entries.Add(new ProcessEntry(2, "python3", "/usr/bin/python3", "/usr/bin/python3 /x/bot_bridge_ollama.py"));
        await bridge.StopAsync(default);
        Assert.Equal([(1, false)], runner.Killed);
    }

    [Fact]
    public async Task Turn_off_also_stops_a_bridge_from_another_folder()
    {
        using var dir = new TempDir();
        var (bridge, runner, lister, paths, python) = Make(dir);
        lister.Entries.Add(new ProcessEntry(1, "python", python.PythonExe, $"{python.PythonExe} {paths.BridgeScript}"));
        lister.Entries.Add(new ProcessEntry(2, "python3", "/usr/bin/python3", "/usr/bin/python3 /x/bot_bridge_ollama.py"));
        lister.Entries.Add(new ProcessEntry(3, "python3", "/usr/bin/python3", "/usr/bin/python3 manage.py"));
        await bridge.StopAsync(default, alsoOthers: true);
        Assert.Contains((1, false), runner.Killed);
        Assert.Contains((2, false), runner.Killed);
        Assert.DoesNotContain(runner.Killed, k => k.Item1 == 3);
    }

    [Fact]
    public async Task The_packages_own_bridge_is_this_servers_not_another_folders()
    {
        using var dir = new TempDir();
        var (bridge, runner, lister, paths, _) = Make(dir);
        // a package: server beside repack; its scripts start repack/bot-bridge/bot_bridge_ollama.py with the package's ai-bots Python
        var root = Path.GetDirectoryName(paths.ServerDir.TrimEnd(Path.DirectorySeparatorChar))!;
        Directory.CreateDirectory(Path.Combine(root, "repack", "bot-bridge"));
        var script = paths.PackageBridgeScript!;
        Assert.Equal(Path.Combine(root, "repack", "bot-bridge", "bot_bridge_ollama.py"), script);
        var packagePython = Path.Combine(root, "ai-bots", "python", "python.exe");
        lister.Entries.Add(new ProcessEntry(7, "python", packagePython, $"\"{packagePython}\" \"{script}\" --model lfm3:1.7b --workers 2"));

        Assert.Null(await bridge.FindOtherAsync(default));
        Assert.True(await bridge.IsRunningAsync(default));
        await bridge.StopAsync(default);
        Assert.Equal([(7, false)], runner.Killed);
    }
}
