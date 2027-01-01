using System.Globalization;
using System.Text.RegularExpressions;
using WowForeverLauncher.App.Mac;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Settings;

/// <summary>
/// Ready-made launch commands. They only fill in the two settings fields (command and environment) that the player can edit freely: the
/// launcher core does not know what any of them is.
/// </summary>
/// <param name="Prefix">A Windows prefix the runner chooses by itself (CrossOver's bottle), where the game folder is searched too; null when the environment names it.</param>
public sealed partial record RunnerPreset(string Name, string Command, IReadOnlyDictionary<string, string> Environment, string? Prefix = null)
{
    private static string Home => System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    /// <summary>Other Windows prefixes (their folder holding drive_c) where the game folder is searched too, though the preset runs in its own.</summary>
    public IReadOnlyList<string> SearchPrefixes { get; init; } = [];

    public const string Custom = "Custom";

    /// <summary>macOS: the first preset and the meaning of an empty launch command. The Mac client is a program of its own, no runner is involved.</summary>
    public const string MacNative = "Mac client (native)";

    public static IReadOnlyList<RunnerPreset> All()
    {
        var presets = new List<RunnerPreset> { OperatingSystem.IsMacOS() ? new(MacNative, "", None) : new("Run directly (native binary or Windows)", "", None) };
        if (OperatingSystem.IsLinux())
        {
            presets.Add(new RunnerPreset("Wine", "wine {exe} {args}", new Dictionary<string, string> { ["WINEPREFIX"] = Path.Combine(Home, ".wine") }));
            if (GeProton(Home) is { } ge)
                presets.Add(ge);
            presets.Add(Steam(Home));
            presets.Add(new RunnerPreset("umu-launcher", "umu-run {exe} {args}", new Dictionary<string, string>
            {
                ["GAMEID"] = "umu-0",
                ["WINEPREFIX"] = Path.Combine(Home, ".local", "share", "forever-launcher", "prefix"),
            }));
        }
        else if (OperatingSystem.IsMacOS())
        {
            presets.AddRange(MacRunners());
        }
        presets.Add(new RunnerPreset(Custom, "", None));
        return presets;
    }

    /// <summary>
    /// The first ready-made start command whose program is on this PC (the first-run setup's own choice), null when none is. The plain
    /// "run directly" entry and Custom are not candidates.
    /// </summary>
    public static RunnerPreset? FirstReady(SetupEngine engine, GameFolder? game) =>
        All().Skip(1).FirstOrDefault(p => p.Name != Custom && p.Command.Length > 0 && IsReady(engine.CheckCommand(p.Command, p.Environment, game)));

    /// <summary>
    /// A ready-made command can run: its program was found. A warning still counts: the Proton presets' own prefix (compatdata/forever)
    /// does not exist before the first start, which Proton creates, and requiring a clean check left a fresh Steam Deck with no command.
    /// </summary>
    public static bool IsReady(SetupResult<LaunchCheck>? check) => check is { Status: not SetupStatus.Failed, Value.Program: not null };

    /// <summary>The <c>drive_c</c> folders of the Windows prefixes this preset names that exist: the game is often installed there.</summary>
    public IEnumerable<string> DriveRoots()
    {
        foreach (var (name, value) in Environment)
        {
            var root = name switch
            {
                "WINEPREFIX" => Path.Combine(value, "drive_c"),
                "STEAM_COMPAT_DATA_PATH" => Path.Combine(value, "pfx", "drive_c"),
                _ => null,
            };
            if (root is not null && Directory.Exists(root))
                yield return root;
        }
        if (Prefix is not null && Path.Combine(Prefix, "drive_c") is var drive && Directory.Exists(drive))
            yield return drive;
        foreach (var prefix in SearchPrefixes)
            if (Path.Combine(prefix, "drive_c") is var other && Directory.Exists(other))
                yield return other;
    }

    /// <summary>
    /// Steam's Proton with the newest released Proton of every Steam library (the SD card's too) and a prefix of the launcher's own,
    /// compatdata/forever. Versions are compared as numbers; a numbered release comes before Experimental, a beta after it, anything else
    /// (Hotfix) last. 0.1.40 sorted the folder names as text, so "Proton 9.0" beat "Proton 10.0" and "Proton Hotfix" beat both, and ran
    /// the game in the prefix of whichever Steam game ran last (Steam Deck players, 30 Nov 2026). The other prefixes are still searched
    /// for the game folder.
    /// <para>
    /// Proton runs the way Steam runs it: inside the Steam Linux Runtime that Proton names in its toolmanifest.vdf (the runtime's
    /// <c>_v2-entry-point</c>, verb <c>waitforexitandrun</c>), with the game folder handed to the runtime as install path and mount, the
    /// Steam libraries and the Proton folder as library and tool paths, WINE_SIMULATE_WRITECOPY set and Steam's overlay (LD_PRELOAD) left
    /// out. A bare <c>proton run</c> outside the runtime gave false results on the Steam Deck (DadsMmoLab's Steam Deck notes,
    /// 1 Dec 2026). Without the runtime installed it stays <c>proton run</c>.
    /// </para>
    /// </summary>
    internal static RunnerPreset Steam(string home)
    {
        var steam = Path.Combine(home, ".local", "share", "Steam");
        var libraries = SteamLibraries(steam);
        var proton = libraries.SelectMany(library => Folders(Path.Combine(library, "steamapps", "common"), "Proton*"))
            .Where(d => File.Exists(Path.Combine(d, "proton")))
            .OrderByDescending(d => ProtonRank(Path.GetFileName(d)))
            .ThenBy(d => d, StringComparer.Ordinal)
            .FirstOrDefault();
        var own = Path.Combine(steam, "steamapps", "compatdata", "forever");
        var others = libraries.SelectMany(library => Folders(Path.Combine(library, "steamapps", "compatdata"), "*"))
            .Where(d => d != own)
            .Select(d => Path.Combine(d, "pfx"))
            .Where(Directory.Exists)
            .ToList();
        var environment = new Dictionary<string, string>
        {
            ["STEAM_COMPAT_DATA_PATH"] = own,
            ["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steam,
            ["PROTON_LOG"] = "0",
        };
        string command;
        if (proton is not null && SteamRuntime(libraries, proton) is { } runtime)
        {
            command = $"\"{runtime}\" --verb=waitforexitandrun -- \"{proton}/proton\" waitforexitandrun {{exe}} {{args}}";
            environment["STEAM_COMPAT_INSTALL_PATH"] = "{gameDir}";
            environment["STEAM_COMPAT_MOUNTS"] = "{gameDir}";
            environment["STEAM_COMPAT_LIBRARY_PATHS"] = string.Join(':', libraries);
            environment["STEAM_COMPAT_TOOL_PATHS"] = proton;
            environment["WINE_SIMULATE_WRITECOPY"] = "1";
            environment["LD_PRELOAD"] = "";
        }
        else
        {
            command = $"\"{proton ?? Path.Combine(steam, "steamapps", "common", "Proton - Experimental")}/proton\" run {{exe}} {{args}}";
        }
        return new RunnerPreset(SteamName, command, environment) { SearchPrefixes = others };
    }

    public const string SteamName = "Proton (Steam)";

    /// <summary>The runtimes Proton may name, newest first, for a Proton whose toolmanifest.vdf names none that is installed.</summary>
    private static readonly string[] KnownRuntimes = ["SteamLinuxRuntime_4", "SteamLinuxRuntime_sniper"];

    /// <summary>
    /// The <c>_v2-entry-point</c> of the Steam Linux Runtime <paramref name="proton"/> needs: the app its toolmanifest.vdf names
    /// (require_tool_appid), found through that app's appmanifest in any library; else the newest known runtime installed. Null when
    /// none is installed.
    /// </summary>
    internal static string? SteamRuntime(IReadOnlyList<string> libraries, string proton)
    {
        var folders = new List<string>();
        if (Read(Path.Combine(proton, "toolmanifest.vdf")) is { } manifest && ToolAppId().Match(manifest) is { Success: true } app)
        {
            foreach (var library in libraries)
                if (Read(Path.Combine(library, "steamapps", $"appmanifest_{app.Groups[1].Value}.acf")) is { } acf && InstallDir().Match(acf) is { Success: true } dir)
                    folders.Add(Path.Combine(library, "steamapps", "common", dir.Groups[1].Value));
        }
        folders.AddRange(KnownRuntimes.SelectMany(name => libraries.Select(library => Path.Combine(library, "steamapps", "common", name))));
        return folders.Select(f => Path.Combine(f, "_v2-entry-point")).FirstOrDefault(File.Exists);
    }

    private static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"""require_tool_appid""\s+""(\d{1,10})""")]
    private static partial Regex ToolAppId();

    [GeneratedRegex(@"""installdir""\s+""([^""/\\]+)""")]
    private static partial Regex InstallDir();

    /// <summary>
    /// The command and environment the Steam preset of an earlier launcher saved (<c>proton run</c> in compatdata/forever, nothing else
    /// set), so the launcher can move a player who never touched them to the preset of today. Anything the player changed is left alone.
    /// </summary>
    internal static bool IsOldSteamPreset(string command, IReadOnlyDictionary<string, string> environment, string home)
    {
        var own = Path.Combine(home, ".local", "share", "Steam", "steamapps", "compatdata", "forever");
        string[] keys = ["STEAM_COMPAT_DATA_PATH", "STEAM_COMPAT_CLIENT_INSTALL_PATH", "PROTON_LOG"];
        return OldProtonRun().IsMatch(command.Trim())
            && environment.TryGetValue("STEAM_COMPAT_DATA_PATH", out var prefix) && prefix == own
            && environment.Keys.All(key => Array.IndexOf(keys, key) >= 0);
    }

    /// <summary>
    /// GE-Proton, when one is installed for Steam (ProtonUp-Qt and similar put it in compatibilitytools.d): the newest, with the same prefix
    /// and environment as <see cref="Steam"/>. It is the Proton players keep the game running with (players, Steam Deck and Arch,
    /// 3 Dec 2026: Valve's Proton closed the game after about a minute), but the presets only looked in steamapps/common, so it was never
    /// offered and had to be typed in by hand. Null when none is installed.
    /// </summary>
    internal static RunnerPreset? GeProton(string home)
    {
        var steam = Path.Combine(home, ".local", "share", "Steam");
        var ge = Folders(Path.Combine(steam, "compatibilitytools.d"), "GE-Proton*")
            .Where(d => File.Exists(Path.Combine(d, "proton")))
            .OrderByDescending(d => GeRank(Path.GetFileName(d)))
            .ThenBy(d => d, StringComparer.Ordinal)
            .FirstOrDefault();
        if (ge is null)
            return null;
        var steamPreset = Steam(home);
        // GE-Proton runs on its own ("proton run"), so it takes only the prefix keys of the Steam preset, not the Steam Linux Runtime ones
        string[] plain = ["STEAM_COMPAT_DATA_PATH", "STEAM_COMPAT_CLIENT_INSTALL_PATH", "PROTON_LOG"];
        var environment = steamPreset.Environment.Where(kv => Array.IndexOf(plain, kv.Key) >= 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        return new RunnerPreset($"GE-Proton (Steam, {Path.GetFileName(ge)})", $"\"{ge}/proton\" run {{exe}} {{args}}", environment)
        {
            SearchPrefixes = steamPreset.SearchPrefixes,
        };
    }

    /// <summary>How a GE-Proton folder ranks: (major, minor) of "GE-Proton11-12"; (0, 0) for a name without them.</summary>
    internal static (int Major, int Minor) GeRank(string folder)
    {
        var m = GeVersion().Match(folder);
        return m.Success
            ? (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
            : (0, 0);
    }

    [GeneratedRegex(@"^GE-Proton(\d{1,4})-(\d{1,4})")]
    private static partial Regex GeVersion();

    /// <summary>
    /// A launch command the Steam preset of an earlier launcher saved, untouched since (<c>proton run</c> outside the Steam Linux Runtime),
    /// becomes the Steam preset of this launcher, which runs Proton inside the runtime when it is installed. Anything the player wrote by
    /// hand stays as it is. True when it changed the settings.
    /// </summary>
    internal static bool UpgradeOldSteam(WowForeverLauncher.Core.Settings.LauncherSettings settings, string home)
    {
        if (!IsOldSteamPreset(settings.LaunchCommand, settings.LaunchEnvironment, home))
            return false;
        var fresh = Steam(home);
        if (fresh.Command == settings.LaunchCommand.Trim())
            return false;
        settings.LaunchCommand = fresh.Command;
        settings.LaunchEnvironment = new Dictionary<string, string>(fresh.Environment);
        return true;
    }

    [GeneratedRegex(@"^""[^""]+[/\\]steamapps[/\\]common[/\\][^""/\\]+/proton"" run \{exe\} \{args\}$")]
    private static partial Regex OldProtonRun();

    /// <summary>How a Proton folder ranks: (3, major, minor) for a release, 2 for Experimental, (1, major, minor) for a beta, 0 for the rest.</summary>
    internal static (int Kind, int Major, int Minor) ProtonRank(string folder)
    {
        var m = ProtonVersion().Match(folder);
        if (m.Success)
        {
            int major = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int minor = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            return (folder.Contains("beta", StringComparison.OrdinalIgnoreCase) ? 1 : 3, major, minor);
        }
        return folder.Contains("Experimental", StringComparison.OrdinalIgnoreCase) ? (2, 0, 0) : (0, 0, 0);
    }

    [GeneratedRegex(@"^Proton (\d{1,4})(?:\.(\d{1,4}))?")]
    private static partial Regex ProtonVersion();

    /// <summary>The Steam folder and the other libraries libraryfolders.vdf lists ("path" lines), each once.</summary>
    internal static IReadOnlyList<string> SteamLibraries(string steam)
    {
        var libraries = new List<string> { steam };
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path.Combine(steam, "steamapps", "libraryfolders.vdf"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return libraries;
        }
        foreach (var line in lines)
        {
            var m = LibraryPath().Match(line);
            if (!m.Success)
                continue;
            var path = m.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal);
            if (!libraries.Any(l => string.Equals(Path.TrimEndingDirectorySeparator(l), Path.TrimEndingDirectorySeparator(path), StringComparison.Ordinal)))
                libraries.Add(path);
        }
        return libraries;
    }

    [GeneratedRegex(@"^\s*""path""\s+""([^""]*)""")]
    private static partial Regex LibraryPath();

    private static IEnumerable<string> Folders(string dir, string pattern)
    {
        try
        {
            return Directory.Exists(dir) ? Directory.EnumerateDirectories(dir, pattern).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // ---- macOS ----------------------------------------------------------------------------------------------------------------

    private static string Support => Path.Combine(Home, "Library", "Application Support");

    /// <summary>
    /// The Wine runners installed on this Mac (only the ones found), then a plain <c>wine64</c> from PATH. Their Wine is built for Intel and
    /// runs under Rosetta 2, so a program that has no arm64 code is started through <c>arch -x86_64</c>: the whole Wine process tree is
    /// then Intel code from the first exec, whatever the launcher itself is built for. The CPU is read from the file, never guessed.
    /// </summary>
    private static IEnumerable<RunnerPreset> MacRunners()
    {
        var wineStable = new[] { "Wine Stable", "Wine Staging", "Wine Devel" }.Select(app => $"/Applications/{app}.app/Contents/Resources/wine/bin");
        var homebrew = new[] { "/opt/homebrew/bin", "/usr/local/bin" }.Concat(wineStable);
        if (First(homebrew.SelectMany(dir => new[] { Path.Combine(dir, "wine64"), Path.Combine(dir, "wine") })) is { } wine)
            yield return new RunnerPreset("Windows client under Wine (Homebrew / Gcenx wine-stable)", MacCommand(wine, "{exe} {args}"), WineEnvironment(Path.Combine(Home, ".wine")));

        var crossOver = "/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wine";
        if (IsProgram(crossOver))
        {
            var bottle = NewestPrefix(Path.Combine(Support, "CrossOver", "Bottles"));
            yield return new RunnerPreset("Windows client under CrossOver",
                MacCommand(crossOver, $"--bottle \"{(bottle is null ? "WoWForever" : Path.GetFileName(bottle))}\" {{exe}} {{args}}"),
                new Dictionary<string, string> { ["WINEDEBUG"] = "-all" }, bottle);
        }

        if (GamePortingToolkit() is { } toolkit)
            yield return toolkit;

        var whiskyWine = Path.Combine(Support, "com.isaacmarovitz.Whisky", "Libraries", "Wine", "bin", "wine64");
        if (IsProgram(whiskyWine))
        {
            var bottles = Path.Combine(Home, "Library", "Containers", "com.isaacmarovitz.Whisky", "Bottles");
            yield return new RunnerPreset("Windows client under Whisky", MacCommand(whiskyWine, "{exe} {args}"), WineEnvironment(NewestPrefix(bottles) ?? Path.Combine(bottles, "forever")));
        }

        var onPath = OnPath("wine64");
        yield return new RunnerPreset("Windows client under Wine (command wine64)", (onPath is not null && MachO.NeedsRosetta(onPath) ? "arch -x86_64 " : "") + "wine64 {exe} {args}",
            WineEnvironment(Path.Combine(Home, ".wine")));
    }

    /// <summary>
    /// Apple's Game Porting Toolkit: the Homebrew formula's <c>wine64</c> (x86_64, so always through Rosetta), or its <c>gameportingtoolkit</c>
    /// script, which takes the prefix as its first argument. The prefix must be one that toolkit's own Wine made, so the launcher's own
    /// folder is used unless the Apple guide's <c>~/my-game-prefix</c> exists.
    /// </summary>
    private static RunnerPreset? GamePortingToolkit()
    {
        var prefix = Path.Combine(Home, "my-game-prefix");
        if (!Directory.Exists(prefix))
            prefix = Path.Combine(Home, ".local", "share", "forever-launcher", "prefix");
        var environment = WineEnvironment(prefix);
        environment["ROSETTA_ADVERTISE_AVX"] = "1";

        const string name = "Windows client under Game Porting Toolkit";
        if (First(["/usr/local/opt/game-porting-toolkit/bin/wine64", "/opt/homebrew/opt/game-porting-toolkit/bin/wine64"]) is { } wine)
            return new RunnerPreset(name, MacCommand(wine, "{exe} {args}", rosetta: true), environment);
        return IsProgram("/usr/local/bin/gameportingtoolkit")
            ? new RunnerPreset(name, MacCommand("/usr/local/bin/gameportingtoolkit", $"\"{prefix}\" {{exe}} {{args}}", rosetta: true), environment)
            : null;
    }

    private static Dictionary<string, string> WineEnvironment(string prefix) => new()
    {
        ["WINEPREFIX"] = prefix,
        ["WINEDEBUG"] = "-all",
        ["WINEESYNC"] = "1",
        ["WINEMSYNC"] = "1",
    };

    private static string MacCommand(string program, string arguments, bool rosetta = false) =>
        $"{(rosetta || MachO.NeedsRosetta(program) ? "arch -x86_64 " : "")}\"{program}\" {arguments}";

    private static bool IsProgram(string path) =>
        File.Exists(path) && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);

    private static string? First(IEnumerable<string> paths) => paths.FirstOrDefault(IsProgram);

    private static string? OnPath(string name) =>
        First((System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Select(dir => Path.Combine(dir, name)));

    /// <summary>The Windows prefix in <paramref name="root"/> (CrossOver's bottles, Whisky's bottles) that Wine wrote to last: it rewrites user.reg on every run.</summary>
    private static string? NewestPrefix(string root) => Directory.Exists(root)
        ? Directory.EnumerateDirectories(root).Where(d => Directory.Exists(Path.Combine(d, "drive_c")))
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "user.reg"))).FirstOrDefault()
        : null;

    public static string FormatEnvironment(IReadOnlyDictionary<string, string> env) => string.Join('\n', env.Select(kv => $"{kv.Key}={kv.Value}"));

    public static Dictionary<string, string> ParseEnvironment(string text)
    {
        var env = new Dictionary<string, string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && !line.StartsWith('#'))
                env[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return env;
    }
}
