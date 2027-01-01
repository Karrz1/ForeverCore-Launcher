using System.ComponentModel;
using System.Diagnostics;

namespace WowForeverLauncher.Core.Game;

/// <summary>
/// Starts the game with the player's launch command (see <see cref="LaunchTemplate"/>) and finds the game's own process. The launcher knows
/// nothing about what the command is: a compatibility layer, a container, a native binary. It only needs the command to leave a process
/// that the platform's <see cref="GameProcessFinder"/> takes for the game: named like the game executable below the launcher on Linux; on macOS,
/// where Wine daemonises and nothing keeps the game below the launcher, any new process of the machine that is the game or a Wine loader running it.
/// </summary>
public sealed class CommandGameRunner(string template, IReadOnlyDictionary<string, string>? environment = null, string? processName = null) : IGameRunner
{
    public TimeSpan FindTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>The search for the game's process; the platform's own unless a test gives one.</summary>
    internal GameProcessFinder? Finder { get; init; }

    public async Task<IGameProcess> StartAsync(GameLaunch launch, CancellationToken cancel = default)
    {
        if (!File.Exists(launch.ExePath))
            throw new InvalidOperationException($"{launch.ExeName} was not found in {launch.GameDir}");

        List<string> command;
        try
        {
            command = LaunchTemplate.Expand(template, launch);
        }
        catch (FormatException e)
        {
            throw new InvalidOperationException(e.Message);
        }
        var info = new ProcessStartInfo(command[0])
        {
            WorkingDirectory = launch.GameDir,
            UseShellExecute = false,
            // the output is only drained, never read. Windows: not redirected at all, because a redirect hands the game this launcher's
            // standard input as well, and a launcher opened again by the update window (a hidden PowerShell) has none that is valid:
            // CreateProcess then failed with "The handle is invalid" (a player, 0.1.37.4)
            RedirectStandardOutput = !OperatingSystem.IsWindows(),
            RedirectStandardError = !OperatingSystem.IsWindows(),
        };
        foreach (var arg in command.Skip(1))
            info.ArgumentList.Add(arg);
        foreach (var (key, value) in environment ?? new Dictionary<string, string>())
            info.Environment[key] = LaunchTemplate.ExpandText(value, launch);

        // ExeName can carry folders (World of Warcraft.app/Contents/MacOS/World of Warcraft): the process is named after the file
        var name = string.IsNullOrWhiteSpace(processName) ? Path.GetFileName(launch.ExeName) : processName.Trim();
        var finder = Finder ?? GameProcessFinder.Create();
        var before = finder.Find(name).ToHashSet();
        if (OperatingSystem.IsLinux())
            ChildSubreaper.Enable();   // adopt processes the command leaves behind, so they remain ours to patch

        Process root;
        try
        {
            root = Process.Start(info) ?? throw new InvalidOperationException("The launch command did not start.");
        }
        catch (Win32Exception e)
        {
            // Windows refused CreateProcess for this program ("The request is not supported", "requires elevation": compatibility
            // settings such as "Run as administrator" on Wow.exe, or a security tool; a player, 0.1.37.4). Explorer's way of starting a
            // program applies those settings and works where a double-click works; the game is found by its name as always.
            if (!OperatingSystem.IsWindows() || !ShellFallback(e) || StartThroughShell(info) is not { } shell)
                throw new InvalidOperationException($"Could not run \"{command[0]}\": {e.Message}");
            root = shell;
        }
        if (OperatingSystem.IsLinux())
            ChildSubreaper.Keep[root.Id] = 0;
        if (info.RedirectStandardOutput && !info.UseShellExecute)
        {
            root.OutputDataReceived += static (_, _) => { };
            root.ErrorDataReceived += static (_, _) => { };
            root.BeginOutputReadLine();
            root.BeginErrorReadLine();
        }

        var deadline = DateTime.UtcNow + FindTimeout;
        while (DateTime.UtcNow < deadline)
        {
            cancel.ThrowIfCancellationRequested();
            var pid = finder.Find(name).FirstOrDefault(p => !before.Contains(p));
            if (pid > 0)
            {
                if (TryOpen(finder, pid) is { } game)
                    return game;
                // the process ended between the search and the open (a player, 0.1.39.1 on client 71091: "ArgumentException: Process with an
                // id of 9320 is not running" closed the launcher): it is passed over and the search goes on, so a game that starts itself
                // again is found, and one that has ended for good is said below
                before.Add(pid);
            }
            if (root.HasExited && root.ExitCode != 0)
                throw new InvalidOperationException(ExitMessage(root.ExitCode));
            await Task.Delay(250, cancel);
        }
        throw new InvalidOperationException($"The game process ({name}) did not appear within {FindTimeout.TotalSeconds:0} s.");
    }

    private static IGameProcess? TryOpen(GameProcessFinder finder, int pid)
    {
        try
        {
            return finder.Open(pid);
        }
        catch (ArgumentException)
        {
            return null;   // Process.GetProcessById: no such process (any more)
        }
    }

    private const int AccessViolation = unchecked((int)0xC0000005);

    /// <summary>A Windows exit code that is an error status (0xC0000005 and the like) in the hex form people search for, else the number.</summary>
    internal static string ExitCodeText(int code) => code < 0 ? $"0x{code:X8}" : code.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static string ExitMessage(int code) => code == AccessViolation
        ? $"The game closed right after it started (exit code {ExitCodeText(code)}, an access violation). Press PLAY again; if it happens " +
          "every time, an antivirus may be stopping the game: allow the game folder in it."
        : $"The launch command exited with code {ExitCodeText(code)} before the game started.";

    // ERROR_NOT_SUPPORTED (50), ERROR_ELEVATION_REQUIRED (740), ERROR_ACCESS_DENIED (5): CreateProcess said no, a shell start may not.
    // A missing file (2, 3) stays an error: the shell would fail the same way, with a box of its own.
    // ERROR_INVALID_HANDLE (6): the standard handles this launcher was given are not valid (see the start info above).
    internal static bool ShellFallback(Win32Exception e) => e.NativeErrorCode is 50 or 740 or 5 or 6;

    private static Process? StartThroughShell(ProcessStartInfo info)
    {
        var shell = new ProcessStartInfo(info.FileName) { WorkingDirectory = info.WorkingDirectory, UseShellExecute = true };
        foreach (var arg in info.ArgumentList)
            shell.ArgumentList.Add(arg);
        info.UseShellExecute = true;   // tells the caller there is no output to read
        try
        {
            return Process.Start(shell);
        }
        catch (Win32Exception)
        {
            return null;   // the first error is the one the player sees
        }
    }
}
