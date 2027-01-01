using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Client;

/// <summary>
/// A game folder (the one holding Wow.exe / WowB.exe, or on macOS <c>World of Warcraft.app</c>) and the version its program reports.
/// <see cref="Exe"/> is relative to <see cref="Dir"/> and can hold folders (<c>World of Warcraft.app/Contents/MacOS/World of Warcraft</c>).
/// </summary>
public sealed record GameFolder(string Dir, string Exe, string? Version)
{
    public string ExePath => Path.Combine(Dir, Exe);
}

/// <summary>A product row of a client folder's <c>.build.info</c>: <see cref="Dir"/> is null when its game folder is not there.</summary>
public sealed record ClientProduct(string Product, int? Build, string? Dir);

/// <summary>
/// Reads the build of a game folder: from the version resource of its exe (a macOS app: from its Info.plist), and from the client folder's <c>.build.info</c>.
/// </summary>
public static partial class ClientBuildInfo
{
    /// <summary>
    /// The program's file version (like <c>1.60.1.70888</c>), or null when it cannot be read. A macOS app has no version resource: its
    /// Info.plist is read, and when that fails the Version of the product's row in the client folder's <c>.build.info</c>.
    /// </summary>
    public static string? FileVersion(string gameDir, string exe)
    {
        if (!ClientLayout.IsMacProgram(exe))
            return PeVersionReader.Read(Path.Combine(gameDir, exe))?.Display;
        var normalized = exe.Replace('\\', '/');
        var app = Path.Combine(gameDir, normalized[..(normalized.IndexOf(".app/Contents/MacOS/", StringComparison.OrdinalIgnoreCase) + ".app".Length)]);
        return AppBundleVersion.Read(app) ?? BuildInfoVersion(gameDir);
    }

    /// <summary>The Version of the game folder's product in the <c>.build.info</c> of the folder above it.</summary>
    private static string? BuildInfoVersion(string gameDir)
    {
        var trimmed = gameDir.TrimEnd('/', '\\');
        var layout = ClientLayout.ForFolderName(Path.GetFileName(trimmed));
        var parent = Path.GetDirectoryName(trimmed);
        if (layout is null || string.IsNullOrEmpty(parent))
            return null;
        return BuildInfoFile.Read(parent)?.Rows.FirstOrDefault(r => r.Product == layout.Product)?.Version;
    }

    /// <summary>
    /// On macOS the player can name the app (<c>.../_forever_/World of Warcraft.app</c>) instead of the game folder: it is the folder it sits in. Any other path is returned as it is.
    /// </summary>
    public static string NormalizeMacApp(string dir)
    {
        var trimmed = dir.Length > 1 ? dir.TrimEnd('/', '\\') : dir;
        return trimmed.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(trimmed, "Contents", "MacOS"))
            && Path.GetDirectoryName(trimmed) is { Length: > 0 } parent ? parent : dir;
    }

    /// <summary>The last number of a version: the build. Null when there is none.</summary>
    public static int? BuildNumber(string? version)
    {
        if (version is null)
            return null;
        var m = TrailingNumber().Match(version.Trim());
        return m.Success && int.TryParse(m.Groups[1].ValueSpan, out var build) ? build : null;
    }

    /// <summary>The game folder and program inside <paramref name="dir"/>: a program in the folder itself, or in a _forever_ / _classic_beta_ subfolder. Several: the one with the best-ranked build.</summary>
    public static GameFolder? GameDirIn(string? dir, BuildCatalog catalog)
    {
        if (string.IsNullOrEmpty(dir))
            return null;
        dir = NormalizeMacApp(dir);
        var found = new List<GameFolder>();
        foreach (var layout in ClientLayout.All)
        {
            if (layout.FindProgram(dir) is { } exe)
                found.Add(new GameFolder(dir, exe, FileVersion(dir, exe)));
        }
        foreach (var layout in ClientLayout.All)
        {
            var sub = Path.Combine(dir, layout.Folder);
            if (layout.FindProgram(sub) is { } exe)
                found.Add(new GameFolder(sub, exe, FileVersion(sub, exe)));
        }
        if (found.Count == 0)
            return null;
        var best = found[0];
        int bestRank = -1;
        foreach (var f in found)
        {
            int rank = catalog.Rank(f.Version);
            if (rank >= 0 && (bestRank < 0 || rank < bestRank))
            {
                bestRank = rank;
                best = f;
            }
        }
        return best;
    }

    /// <summary>Rank of the game folder's build in the catalog (0 = preferred), -1 when there is no program or its build is not accepted.</summary>
    public static int DirRank(string? gameDir, BuildCatalog catalog) =>
        GameDirIn(gameDir, catalog) is { } game ? catalog.Rank(game.Version) : -1;

    /// <summary>The client folder (with <c>.build.info</c>) of <paramref name="dir"/>: the folder itself or its parent (when <paramref name="dir"/> is a game folder). Null when neither has one.</summary>
    public static string? ClientBase(string? dir)
    {
        if (string.IsNullOrEmpty(dir))
            return null;
        var trimmed = dir.Length > 1 ? dir.TrimEnd('/', '\\') : dir;
        if (trimmed.Length == 0)
            return null;
        trimmed = NormalizeMacApp(trimmed);
        if (File.Exists(Path.Combine(trimmed, BuildInfoFile.FileName)))
            return trimmed;
        var parent = Path.GetDirectoryName(trimmed);
        return !string.IsNullOrEmpty(parent) && File.Exists(Path.Combine(parent, BuildInfoFile.FileName)) ? parent : null;
    }

    /// <summary>
    /// The products of a client folder's <c>.build.info</c>. <paramref name="clientDir"/> can be the folder with <c>.build.info</c>, or a game
    /// folder in it (then only that product is returned).
    /// </summary>
    public static IReadOnlyList<ClientProduct> Products(string? clientDir)
    {
        if (string.IsNullOrEmpty(clientDir))
            return [];
        var baseDir = NormalizeMacApp(clientDir).TrimEnd('/', '\\');
        string? only = null;
        if (!File.Exists(Path.Combine(baseDir, BuildInfoFile.FileName)))
        {
            only = Path.GetFileName(baseDir);
            baseDir = Path.GetDirectoryName(baseDir) ?? "";
        }
        if (baseDir.Length == 0 || BuildInfoFile.Read(baseDir) is not { } info)
            return [];
        var result = new List<ClientProduct>();
        foreach (var row in info.Rows)
        {
            string? dir = null;
            var layout = ClientLayout.All.FirstOrDefault(l => l.Product == row.Product);
            if (layout is not null)
            {
                var candidate = Path.Combine(baseDir, layout.Folder);
                if (layout.FindProgram(candidate) is not null)
                    dir = candidate;
            }
            if (only is not null && dir is not null && !string.Equals(Path.GetFileName(dir), only, StringComparison.Ordinal))
                continue;
            result.Add(new ClientProduct(row.Product, row.Build, dir));
        }
        return result;
    }

    [GeneratedRegex(@"(\d+)$")]
    private static partial Regex TrailingNumber();
}
