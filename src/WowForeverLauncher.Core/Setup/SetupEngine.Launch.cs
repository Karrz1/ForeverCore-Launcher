using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Setup;

/// <summary>What a dry run of the launch command found: the command line the game would start with.</summary>
/// <param name="CommandLine">Program first; the words after expanding the placeholders for the chosen game.</param>
/// <param name="Program">The program as found on disk (absolute path); null when the command is empty or the program is missing.</param>
public sealed record LaunchCheck(IReadOnlyList<string> CommandLine, string? Program);

public sealed partial class SetupEngine
{
    private static readonly string[] Placeholders = ["exe", "exeName", "gameDir", "args"];

    [GeneratedRegex(@"\{([^{}\s]*)\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex VariableName();

    /// <summary>Checks the launch command and environment in <paramref name="state"/>.</summary>
    public SetupResult<LaunchCheck> ChooseLaunchCommand(SetupState state) =>
        state.Record(SetupStep.Launch, CheckCommand(state.LaunchCommand, state.LaunchEnvironment, state.Game));

    /// <summary>
    /// A dry run of a launch command (see <see cref="LaunchTemplate"/>): the quotes close, every placeholder is known and the program is
    /// a file that exists (an absolute path, or found on PATH). It never starts anything, least of all the game.
    /// </summary>
    /// <param name="game">The game the placeholders expand to; null expands them for an example folder.</param>
    public SetupResult<LaunchCheck> CheckCommand(string template, IReadOnlyDictionary<string, string> environment, GameFolder? game = null)
    {
        var launch = game is null ? new GameLaunch("/game", "Wow.exe") : new GameLaunch(game.Dir, game.Exe);

        var unknown = PlaceholderPattern().Matches(template + "\n" + string.Join('\n', environment.Values))
            .Select(m => m.Groups[1].Value).Where(n => !Placeholders.Contains(n)).Distinct().ToList();
        if (unknown.Count > 0)
        {
            return Result(SetupStatus.Failed, $"The command uses {string.Join(", ", unknown.Select(n => "{" + n + "}"))}, which the launcher does not know.",
                new LaunchCheck([], null), "Known placeholders: {exe} (full path of the game program), {exeName}, {gameDir} (the game folder) and {args} (the game's arguments).");
        }
        var badNames = environment.Keys.Where(k => !VariableName().IsMatch(k)).ToList();
        if (badNames.Count > 0)
        {
            return Result(SetupStatus.Failed, $"\"{badNames[0]}\" is not a valid name for an environment variable.",
                new LaunchCheck([], null), "Use letters, digits and underscores, not starting with a digit.");
        }

        List<string> words;
        try
        {
            words = LaunchTemplate.Split(template);
        }
        catch (FormatException e)
        {
            return Result(SetupStatus.Failed, e.Message, new LaunchCheck([], null), "Close the quote, or remove it.");
        }

        var commandLine = LaunchTemplate.Expand(template, launch);
        if (words.Count == 0)
        {
            // The native macOS client is a Mach-O that runs by itself: an empty command is its normal way to start. (Not codesign-verified:
            // the launcher starts the game from an isolated workspace.)
            if (game is not null ? ClientLayout.IsMacProgram(game.Exe) : OperatingSystem.IsMacOS())
                return CheckNativeProgram(commandLine, game);
            var direct = Result(SetupStatus.Ok, "The game program is started directly.", new LaunchCheck(commandLine, commandLine[0]));
            return OperatingSystem.IsWindows()
                ? direct
                : Result(SetupStatus.Warning, "An empty command starts the game program itself.", new LaunchCheck(commandLine, commandLine[0]),
                    "That only works when this system can run Windows programs directly. Otherwise pick one of the suggested start commands.");
        }

        var program = FindProgram(commandLine[0], launch.GameDir);
        if (program is null)
        {
            return Result(SetupStatus.Failed, $"The program \"{commandLine[0]}\" was not found.", new LaunchCheck(commandLine, null),
                Path.IsPathRooted(commandLine[0]) || commandLine[0].Contains(Path.DirectorySeparatorChar)
                    ? "Check the path. The file must exist and be allowed to run."
                    : "It is not in any folder of PATH. Install it, or write its full path.");
        }

        var notes = new List<string>();
        if (!words.Any(w => w.Contains("{exe}", StringComparison.Ordinal) || w.Contains("{exeName}", StringComparison.Ordinal)))
            notes.Add("The command never names the game program ({exe}), so the game is not handed to it.");
        if (game is not null && !File.Exists(game.ExePath))
            notes.Add($"{game.ExePath} does not exist.");
        foreach (var (key, value) in environment)
        {
            // a list of folders (STEAM_COMPAT_LIBRARY_PATHS, STEAM_COMPAT_MOUNTS) is checked folder by folder
            foreach (var path in LaunchTemplate.ExpandText(value, launch).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Path.IsPathRooted(path) && !File.Exists(path) && !Directory.Exists(path))
                    notes.Add($"{key} points at {path}, which does not exist yet. Some programs create it on the first start, others need it to exist.");
            }
        }
        return notes.Count == 0
            ? Result(SetupStatus.Ok, $"The command is fine: it starts {program}.", new LaunchCheck(commandLine, program))
            : Result(SetupStatus.Warning, $"The command starts {program}, but check this:", new LaunchCheck(commandLine, program), string.Join("\n", notes));
    }

    /// <summary>
    /// The file a program name stands for: itself when it has a folder part (relative ones count from the game folder), else the first match on PATH
    /// (on macOS also the folders of <see cref="MacToolPath"/>: the PATH of an app opened from the Finder is short).
    /// </summary>
    private string? FindProgram(string name, string gameDir)
    {
        if (Path.IsPathRooted(name) || name.Contains('/') || name.Contains(Path.DirectorySeparatorChar))
            // GetFullPath with a base throws when the base is not fully qualified (no game folder yet, a "/games/..." on Windows)
            return Candidates(Path.GetFullPath(name, Path.IsPathFullyQualified(gameDir) ? gameDir : Directory.GetCurrentDirectory())).FirstOrDefault(IsRunnable);
        var path = services.PathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "";
        if (services.PathVariable is null && OperatingSystem.IsMacOS())
            path = MacToolPath.Extend(path);
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => Candidates(Path.Combine(dir, name))).FirstOrDefault(IsRunnable);
    }

    /// <summary>The native macOS client started directly: its Mach-O program must be there and may be run. With no game folder yet there is nothing to look at.</summary>
    private SetupResult<LaunchCheck> CheckNativeProgram(IReadOnlyList<string> commandLine, GameFolder? game)
    {
        var check = new LaunchCheck(commandLine, commandLine[0]);
        if (game is null)
            return Result(SetupStatus.Ok, "The game program is started directly.", check);
        var path = game.ExePath;
        if (!File.Exists(path))
            return Result(SetupStatus.Failed, $"The game program {path} does not exist.", new LaunchCheck(commandLine, null),
                "Let Battle.net repair or update the game, then choose its folder again.");
        if (!IsRunnable(path))
            return Result(SetupStatus.Failed, $"The game program {path} may not be run.", new LaunchCheck(commandLine, null),
                $"Run: chmod +x \"{path}\"");
        return Result(SetupStatus.Ok, $"The game program is started directly: {path}.", check);
    }

    private static IEnumerable<string> Candidates(string path)
    {
        yield return path;
        if (!OperatingSystem.IsWindows() || Path.HasExtension(path))
            yield break;
        foreach (var extension in new[] { ".exe", ".cmd", ".bat", ".com" })
            yield return path + extension;
    }

    private static bool IsRunnable(string path) =>
        File.Exists(path) && (OperatingSystem.IsWindows() ||
                              (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);
}
