using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <summary>Finds the Ollama program and starts or stops its server, remembering whether the launcher owns the installation.</summary>
public sealed partial class OllamaService
{
    // Prefix match: "ollama", "ollama app" and the "ollama_llama_server" runners.
    private static readonly string[] ProcessNames = ["ollama"];

    private readonly BotPaths _paths;
    private readonly IProcessRunner _runner;
    private readonly IProcessLister _lister;
    private readonly OllamaClient _client;
    private readonly IReadOnlyList<string> _searchDirs;
    private readonly Func<string, bool> _fileExists;

    /// <param name="searchDirs">Folders searched for the Ollama program, in order.</param>
    public OllamaService(BotPaths paths, IProcessRunner runner, IProcessLister lister, OllamaClient client, IReadOnlyList<string> searchDirs, Func<string, bool>? fileExists = null)
    {
        _paths = paths;
        _runner = runner;
        _lister = lister;
        _client = client;
        _searchDirs = searchDirs;
        _fileExists = fileExists ?? File.Exists;
    }

    public static string ExecutableName => OperatingSystem.IsWindows() ? "ollama.exe" : "ollama";

    /// <summary>The folders a default install puts Ollama in, then PATH.</summary>
    public static List<string> DefaultSearchDirs(BotPaths paths, string? path = null)
    {
        var dirs = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama"));
            dirs.AddRange(WindowsInstallLocations());
        }
        else if (OperatingSystem.IsMacOS())
        {
            // the launcher's own unpack, then Homebrew (Apple Silicon, Intel) and the app's bundled copy
            dirs.Add(Path.Combine(paths.OllamaDir, "bin"));
            dirs.Add("/opt/homebrew/bin");
            dirs.Add("/usr/local/bin");
            dirs.Add("/Applications/Ollama.app/Contents/Resources");
        }
        else
        {
            dirs.Add(Path.Combine(paths.OllamaDir, "bin"));
            dirs.Add("/usr/local/bin");
            dirs.Add("/usr/bin");
        }
        dirs.AddRange((path ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        return dirs;
    }

    private static IEnumerable<string> WindowsInstallLocations()
    {
        if (!OperatingSystem.IsWindows())
            yield break;
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            var found = new List<string>();
            try
            {
                using var uninstall = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var name in uninstall?.GetSubKeyNames() ?? [])
                {
                    using var entry = uninstall!.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is string display && display.StartsWith("Ollama", StringComparison.OrdinalIgnoreCase)
                        && entry.GetValue("InstallLocation") is string location)
                        found.Add(location);
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
            foreach (var location in found)
                yield return location;
        }
    }

    /// <summary>Full path of the Ollama program, or null when it is not installed.</summary>
    public string? FindExecutable()
    {
        foreach (var dir in _searchDirs)
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), ExecutableName);
                if (_fileExists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    public Task<bool> IsAnsweringAsync(CancellationToken cancel) => _client.IsAnsweringAsync(cancel);

    /// <summary>True when the launcher installed Ollama itself, so it runs only while the server runs.</summary>
    public bool IsManaged()
    {
        try
        {
            return File.ReadLines(_paths.ManagedFile).Any(l => ManagedLine().IsMatch(l));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Marks the installation as the launcher's (and, on Windows, removes the Start-up shortcut the installer made).</summary>
    public void TakeOver()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.ManagedFile)!);
        File.WriteAllText(_paths.ManagedFile, "# Ollama was installed by the launcher's AI bots: it runs only while the server runs.\nmanaged=1\n");
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            foreach (var shortcut in Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Ollama*.lnk"))
                File.Delete(shortcut);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The context the bots' Ollama works with: Ollama's own default on cards below 24 GB, and room enough for the bot program's longest
    /// prompt. A larger one set for the player's own use (OLLAMA_CONTEXT_LENGTH, or the Ollama app's Context length) made the model's
    /// memory so big that part of it went off the graphics card and every answer ran out of time: 32768 on an 8 GB card put 22 of the
    /// Medium model's 33 layers on it, and the bots gave only their default line (a player, 21 Nov 2026).
    /// </summary>
    public const int ContextLength = 4096;

    /// <summary>Starts <c>ollama serve</c>. <paramref name="parallel"/> is OLLAMA_NUM_PARALLEL (0 leaves it alone). False when Ollama is not installed.</summary>
    public bool StartServe(int parallel)
    {
        if (FindExecutable() is not { } exe)
            return false;
        var env = new Dictionary<string, string>
        {
            ["OLLAMA_KEEP_ALIVE"] = "30m",
            ["OLLAMA_CONTEXT_LENGTH"] = ContextLength.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (parallel > 0)
            env["OLLAMA_NUM_PARALLEL"] = parallel.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var started = _runner.StartDetached(new ProcessSpec(exe, ["serve"]) { WorkingDirectory = Path.GetDirectoryName(exe), Environment = env });
        // remembered so the launcher stops the server it started, also in an Ollama the player installed (that one is not "managed")
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_paths.ServeFile)!);
            File.WriteAllText(_paths.ServeFile, started.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return true;
    }

    /// <summary>
    /// An Ollama server process runs on this PC, answering or not yet (it may still be starting): "ollama" itself, not the tray app
    /// ("ollama app"), which alone answers nothing.
    /// </summary>
    public async Task<bool> IsServerProcessRunningAsync(CancellationToken cancel)
        => (await _lister.ListAsync(ProcessNames, cancel)).Any(e => string.Equals(e.Name, "ollama", StringComparison.OrdinalIgnoreCase));

    /// <summary>The process id of the <c>ollama serve</c> the launcher started and has not stopped yet, or null.</summary>
    public int? StartedServe()
    {
        try
        {
            return int.TryParse(File.ReadAllText(_paths.ServeFile).Trim(), out var pid) && pid > 0 ? pid : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The launcher may stop this PC's Ollama: it installed it, or it started the server that runs now.</summary>
    public bool OwnsServe() => IsManaged() || StartedServe() is not null;

    /// <summary>
    /// Stops the Ollama the launcher is responsible for, so its model leaves the graphics memory: all of a managed installation (as
    /// <see cref="StopAsync"/>), else only the <c>ollama serve</c> the launcher started and its model runners. An Ollama the player started
    /// themselves is left alone. a player, 20 Nov 2026: bot chat turned off in the launcher, Ollama and its memory stayed until Task Manager.
    /// </summary>
    public async Task StopOursAsync(CancellationToken cancel)
    {
        if (IsManaged())
        {
            await StopAsync(cancel);
            return;
        }
        if (StartedServe() is not { } pid)
            return;
        // only while that id still belongs to an Ollama process: a reused id of another program is never killed
        var entries = await _lister.ListAsync(ProcessNames, cancel);
        if (entries.Any(e => e.Pid == pid))
            _runner.Kill(pid, tree: true);
        ForgetServe();
    }

    private void ForgetServe()
    {
        try
        {
            File.Delete(_paths.ServeFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Waits up to <paramref name="limit"/> (counted in one-second pauses) for the API to answer. <paramref name="delay"/> is injectable for tests.</summary>
    public async Task<bool> WaitAnsweringAsync(TimeSpan limit, CancellationToken cancel, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        delay ??= Task.Delay;
        var pause = TimeSpan.FromSeconds(1);
        for (var waited = TimeSpan.Zero; waited < limit; waited += pause)
        {
            cancel.ThrowIfCancellationRequested();
            if (await _client.IsAnsweringAsync(cancel))
                return true;
            await delay(pause, cancel);
        }
        return await _client.IsAnsweringAsync(cancel);
    }

    /// <summary>
    /// Kills Ollama and the model runners below it. Only processes of the program this service found are touched off Windows, so a systemd
    /// service or the Ollama app that someone else installed is never stopped from here.
    /// </summary>
    public async Task StopAsync(CancellationToken cancel)
    {
        var entries = await _lister.ListAsync(ProcessNames, cancel);
        var ours = FindExecutable();
        foreach (var entry in entries)
        {
            var isOurs = OperatingSystem.IsWindows() || (ours is not null && string.Equals(entry.Executable, ours, StringComparison.Ordinal));
            if (isOurs)
                _runner.Kill(entry.Pid, tree: true);
        }
        ForgetServe();
    }

    [GeneratedRegex(@"^\s*managed\s*=\s*1")]
    private static partial Regex ManagedLine();
}
