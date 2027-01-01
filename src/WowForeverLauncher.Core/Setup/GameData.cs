using System.Text.Json;

namespace WowForeverLauncher.Core.Setup;

/// <summary>What a game data folder (<c>server/data</c>) holds.</summary>
/// <remarks>
/// Complete: <c>.extract-complete</c> and the start-zone files worldserver checks first. Partial: maps and tables, but not that.
/// Stale: complete, but made for another <c>dataVersion</c> than the package needs (never used).
/// </remarks>
public enum GameDataState { None, Partial, Complete, Stale }

/// <param name="Dir">The data folder.</param>
/// <param name="Maps">Number of <c>maps/*.map</c> files.</param>
/// <param name="Mmaps">Number of <c>mmaps/*.mmap</c> files (maps that have pathfinding data).</param>
/// <param name="Note">For a stale folder: why it is not used.</param>
public sealed record GameDataInfo(string Dir, GameDataState State, int Maps, int Mmaps, string Note);

/// <summary>What the install does with game data of an earlier install; the values are those of <c>install.ps1 -Data</c>.</summary>
public enum GameDataChoice
{
    /// <summary>Nothing is passed: the script decides (it copies the best data it finds when nobody can be asked).</summary>
    Auto,
    /// <summary>Copy complete data and skip the extraction.</summary>
    Reuse,
    /// <summary>Copy partial data and build only what is missing.</summary>
    Missing,
    /// <summary>Extract everything again.</summary>
    Rebuild,
}

/// <summary>The game data part of an install: the choice and the folder to copy from (null: none or this folder's own data).</summary>
public sealed record GameDataPlan(GameDataChoice Choice, string? From = null)
{
    public static GameDataPlan Default { get; } = new(GameDataChoice.Auto);
}

/// <summary>
/// Finds and judges game data of other installs, the way <c>install.ps1</c> does (ClientBuild.ps1: <c>Get-GameDataStatus</c>,
/// <c>Find-ExistingGameData</c>), so the install window can show it and let the player choose before the script runs.
/// </summary>
public static class GameData
{
    public const string CompleteMarker = ".extract-complete";

    private static readonly string[] StartTiles = ["0000_43_31", "0000_48_32", "0001_33_39", "0000_28_28", "0001_12_30", "0001_37_32"];

    /// <summary><c>server/data</c> of the package at <paramref name="root"/>.</summary>
    public static string OwnDir(string root) => Path.Combine(root, "server", "data");

    /// <summary>The map data version the package needs (version.json), or "" when it does not say.</summary>
    public static string PackageDataVersion(string root)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "version.json")));
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("dataVersion", out var v))
                return v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return "";
    }

    /// <summary>True when every start-zone file worldserver checks before it starts is in <paramref name="dataDir"/>.</summary>
    public static bool HasStartZoneData(string dataDir)
    {
        foreach (var map in new[] { "0000", "0001" })
            if (!File.Exists(Path.Combine(dataDir, "vmaps", map, map + ".vmtree")))
                return false;
        foreach (var tile in StartTiles)
            if (!File.Exists(Path.Combine(dataDir, "maps", tile + ".map")) || !File.Exists(Path.Combine(dataDir, "vmaps", tile[..4], tile + ".vmtile")))
                return false;
        return true;
    }

    /// <summary>Judges one data folder for the package at <paramref name="root"/>.</summary>
    public static GameDataInfo Inspect(string dataDir, string root)
    {
        var maps = Count(Path.Combine(dataDir, "maps"), "*.map");
        if (maps == 0 || !Directory.Exists(Path.Combine(dataDir, "dbc")))
            return new GameDataInfo(dataDir, GameDataState.None, maps, 0, "");
        var mmaps = Count(Path.Combine(dataDir, "mmaps"), "*.mmap");
        var marker = Path.Combine(dataDir, CompleteMarker);
        if (!File.Exists(marker) || !HasStartZoneData(dataDir))
            return new GameDataInfo(dataDir, GameDataState.Partial, maps, mmaps, "");
        var want = PackageDataVersion(root);
        var have = MarkerDataVersion(marker);
        if (want.Length > 0 && have is not null && have != want)
            return new GameDataInfo(dataDir, GameDataState.Stale, maps, mmaps, $"made for map data version {have}, this package needs {want}");
        return new GameDataInfo(dataDir, GameDataState.Complete, maps, mmaps, "");
    }

    /// <summary>
    /// A folder the player gave: an install folder (its <c>server/data</c> is meant) or a data folder itself. The folder that holds the maps.
    /// </summary>
    public static string Resolve(string folder)
    {
        folder = folder.Trim().Trim('"');
        var inside = Path.Combine(folder, "server", "data");
        return Directory.Exists(Path.Combine(inside, "maps")) ? inside : folder;
    }

    /// <summary>
    /// Data folders of other installs that hold game data, best first: complete, then partial, then stale; the most pathfinding maps first
    /// within a kind. Looked in: <paramref name="extra"/> alone when given, else <c>FOREVER_DATA_DIR</c> and the install folders next to <paramref name="root"/>.
    /// </summary>
    public static IReadOnlyList<GameDataInfo> Find(string root, string? extra = null)
    {
        var own = Normal(OwnDir(root));
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(extra))
            dirs.Add(Resolve(extra));
        else
        {
            if (Environment.GetEnvironmentVariable("FOREVER_DATA_DIR") is { Length: > 0 } fromEnv)
                dirs.Add(Resolve(fromEnv));
            try
            {
                if (Path.GetDirectoryName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } parent)
                    foreach (var sibling in Directory.EnumerateDirectories(parent))
                    {
                        var data = OwnDir(sibling);
                        if (Directory.Exists(Path.Combine(data, "maps")))
                            dirs.Add(data);
                    }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        var found = new List<GameDataInfo>();
        foreach (var dir in dirs)
        {
            string full;
            try
            {
                full = Normal(dir);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            if (full == own || found.Any(f => f.Dir == full))
                continue;
            var info = Inspect(full, root);
            if (info.State != GameDataState.None)
                found.Add(info);
        }
        return [.. found.OrderBy(f => f.State switch { GameDataState.Complete => 0, GameDataState.Partial => 1, _ => 2 }).ThenByDescending(f => f.Mmaps)];
    }

    /// <summary>The package folder a data folder belongs to (<c>.../WoW-Forever-Bots-x/server/data</c> gives that folder's name), for messages.</summary>
    public static string Label(string dataDir)
    {
        var server = Path.GetDirectoryName(Normal(dataDir));
        var install = server is null ? null : Path.GetDirectoryName(server);
        return Path.GetFileName(install ?? "") is { Length: > 0 } name && Path.GetFileName(server) == "server" ? name : dataDir;
    }

    private static string Normal(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static int Count(string dir, string pattern)
    {
        try
        {
            return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, pattern).Count() : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>The <c>dataVersion=</c> line of the marker, or null (an older marker holds only the time).</summary>
    private static string? MarkerDataVersion(string marker)
    {
        try
        {
            foreach (var line in File.ReadLines(marker))
                if (line.StartsWith("dataVersion=", StringComparison.Ordinal))
                    return line["dataVersion=".Length..].Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }
}
