namespace WowForeverLauncher.Core.Client;

/// <summary>
/// The <c>.flavor.info</c> Battle.net writes into each game folder (<c>_forever_\.flavor.info</c>: "Product Flavor!STRING:0" then "wowf"). The
/// game takes its product from it and loads that product's data from the <c>.build.info</c> and Data folder of the install it sits in. In an
/// install that holds another WoW too (retail <c>wow</c>, Classic), a game folder whose file is missing or names another product loads that
/// product's data instead: a player's copied _forever_ next to an installed WoW stopped at once with "Invalid schema WOWSTATIC_12_1_5_70077 for Table
/// StartupFiles" (retail 12.1.5 data), 20 Nov 2026, and worked again only once the other WoW was uninstalled.
/// </summary>
public static class ClientFlavor
{
    public const string FileName = ".flavor.info";

    /// <summary>The product named in <paramref name="gameDir"/>'s <c>.flavor.info</c>, or null when there is none or it cannot be read.</summary>
    public static string? Read(string gameDir)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path.Combine(gameDir, FileName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return lines.Skip(1).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
    }

    /// <summary>
    /// The product the game in <paramref name="game"/> would load when that is not its own, else null: its install also holds another WoW, and
    /// its <c>.flavor.info</c> is missing or names another product, or the install has no row for its product at all. A Windows program of a
    /// known layout only (a macOS app carries its product in the bundle); a folder with no <c>.build.info</c> above it is left to the game.
    /// </summary>
    public static ClientLayout? WrongData(GameFolder game, out string? loads)
    {
        loads = null;
        var layout = ClientLayout.All.FirstOrDefault(l => string.Equals(l.Exe, game.Exe, StringComparison.OrdinalIgnoreCase));
        if (layout is null || Path.GetDirectoryName(game.Dir.TrimEnd('/', '\\')) is not { Length: > 0 } install
            || BuildInfoFile.Read(install) is not { } info)
            return null;
        var others = info.Rows.Select(r => r.Product).Where(p => p.Length > 0 && p != layout.Product).Distinct().ToList();
        if (others.Count == 0)
            return null;
        var flavor = Read(game.Dir);
        if (!info.Rows.Any(r => r.Product == layout.Product))
        {
            loads = flavor is not null && others.Contains(flavor) ? flavor : others[0];
            return layout;
        }
        // only a missing file or one that names another product of this install is a sure miss; a name this check does not know is left to the game
        if (flavor is null || others.Contains(flavor))
        {
            loads = flavor ?? others[0];
            return layout;
        }
        return null;
    }
}
