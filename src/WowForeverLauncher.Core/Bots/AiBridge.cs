using System.Globalization;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <summary>A bridge program started from another folder (not the launcher's and not this package's), which Turn on does not fight with.</summary>
public sealed record AiOther(int Pid, string Model, int Workers);

/// <summary>The python bridge program (bot_bridge_ollama.py) that carries bot chat between the worldserver and Ollama.</summary>
public sealed partial class AiBridge(BotPaths paths, IPythonProvisioner python, IProcessRunner runner, IProcessLister lister)
{
    private const string ScriptStem = "bot_bridge_ollama";
    private static readonly string[] PythonNames = ["python"];

    /// <summary>Arguments after the python executable.</summary>
    public IReadOnlyList<string> Arguments(AiChoice choice)
    {
        var args = new List<string> { paths.BridgeScript, paths.BridgeDir, "--model", choice.Model };
        if (choice.Service == AiService.Remote && choice.RemoteUrl.Length > 0)
        {
            args.Add("--url");
            args.Add(AiService.ApiBaseUrl(choice.RemoteUrl));
        }
        args.Add("--workers");
        args.Add(choice.Workers.ToString(CultureInfo.InvariantCulture));
        if (!choice.Swearing)
            args.Add("--no-swearing");
        args.Add("--log");
        args.Add(paths.LogFile);
        return args;
    }

    // the launcher's own Python on the bridge, or any Python on this package's copy of it (the package's scripts start that one with the
    // server, with the package's ai-bots Python when the launcher's is not set up): both belong to this server and both are stopped by Turn off
    private bool IsOurPython(ProcessEntry entry)
        => entry.CommandLine.Contains(ScriptStem, StringComparison.Ordinal)
           && (PathsEqual(entry.Executable, python.PythonExe) || RunsPackageScript(entry.CommandLine));

    private bool RunsPackageScript(string commandLine)
    {
        if (paths.PackageBridgeScript is not { } script)
            return false;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (commandLine.Contains(script, comparison))
            return true;
        try
        {
            return commandLine.Contains(Path.GetFullPath(script), comparison);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Bridge processes of this server: the launcher's own, and the package's.</summary>
    public async Task<IReadOnlyList<ProcessEntry>> RunningAsync(CancellationToken cancel)
        => (await lister.ListAsync(PythonNames, cancel)).Where(IsOurPython).ToList();

    public async Task<bool> IsRunningAsync(CancellationToken cancel) => (await RunningAsync(cancel)).Count > 0;

    /// <summary>A bridge program started some other way, or null.</summary>
    public async Task<AiOther?> FindOtherAsync(CancellationToken cancel)
    {
        foreach (var entry in await lister.ListAsync(PythonNames, cancel))
        {
            if (!entry.CommandLine.Contains(ScriptStem, StringComparison.Ordinal) || IsOurPython(entry))
                continue;
            var model = ModelArgument().Match(entry.CommandLine) is { Success: true } m ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : "";
            var workers = WorkersArgument().Match(entry.CommandLine) is { Success: true } w ? int.Parse(w.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            return new AiOther(entry.Pid, model, workers);
        }
        return null;
    }

    /// <summary>
    /// Starts the bridge when AI bots are on and everything it needs is there; true when it runs afterwards. Not with the player's own
    /// program (theirs answers), and not without a model unless the player's own AI service names its own.
    /// </summary>
    public async Task<bool> StartAsync(AiChoice choice, CancellationToken cancel)
    {
        if (!choice.On || choice.Service == AiService.Program || (choice.Model.Length == 0 && choice.Service != AiService.Api)
            || !python.IsReady || !File.Exists(paths.BridgeScript))
            return false;
        if (await IsRunningAsync(cancel))
            return true;
        Directory.CreateDirectory(paths.HomeDir);
        Directory.CreateDirectory(paths.BridgeDir);
        runner.StartDetached(new ProcessSpec(python.PythonExe, Arguments(choice)) { WorkingDirectory = paths.ToolsDir });
        return true;
    }

    public async Task StopAsync(CancellationToken cancel, bool alsoOthers = false)
    {
        // Turn off: the player asked for no AI chat, so a bridge from another folder goes too (it otherwise kept answering and Turn off "did nothing")
        var entries = alsoOthers
            ? (await lister.ListAsync(PythonNames, cancel)).Where(e => e.CommandLine.Contains(ScriptStem, StringComparison.Ordinal))
            : await RunningAsync(cancel);
        foreach (var entry in entries)
            runner.Kill(entry.Pid);
    }

    private static bool PathsEqual(string a, string b)
    {
        if (a.Length == 0)
            return false;
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    [GeneratedRegex("--model[= ]+(?:\"([^\"]+)\"|(\\S+))")]
    private static partial Regex ModelArgument();

    [GeneratedRegex(@"--workers[= ]+(\d+)")]
    private static partial Regex WorkersArgument();
}
