using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Client;

/// <param name="Kept">Add-ons of <see cref="AddonInstaller.KeepNewer"/> left as they were, because the game already had a newer copy.</param>
public sealed record AddonInstallResult(IReadOnlyList<string> Installed, IReadOnlyDictionary<string, string> Failed, IReadOnlyList<string> Kept);

/// <summary>Copies the launcher's addons into the game's Interface/AddOns, replacing older copies.</summary>
public static class AddonInstaller
{
    /// <summary>
    /// The add-ons of the package: ForeverBots (Remastered from 1.0, with ForeverBotsLang, where it keeps the chosen language), ForeverDots,
    /// Forever Combat Nameplates, Oxide's (Tempritscher's) ForeverBots Panel and ForeverGM Panel, and the TortoiseBots team's
    /// TortoiseBotsForeverManager (by Sagiroth, MIT), the panel for the TortoiseBots beta's bots (it does nothing on our bots).
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultAddons =
        ["ForeverBots", "ForeverBotsLang", "ForeverDots", "ForeverCombatNameplates", "ForeverBotsPanel", "ForeverGMPanel", "TortoiseBotsForeverManager"];

    /// <summary>Add-ons that also come out on their own between our releases (Oxide's, the TortoiseBots team's): a newer copy already in the game is kept.</summary>
    public static readonly IReadOnlyList<string> KeepNewer = ["ForeverBotsPanel", "ForeverGMPanel", "TortoiseBotsForeverManager"];

    private static readonly Regex VersionLine = new(@"^##\s*Version:\s*v?(\d+)(?:\.(\d+))?(?:\.(\d+))?", RegexOptions.IgnoreCase);

    /// <summary>The version in an add-on's .toc (<c>## Version: 2.11.0</c>, <c>## Version: 1.0.1 Remastered</c>), or null.</summary>
    public static Version? TocVersion(string addonDir, string name)
    {
        var toc = Path.Combine(addonDir, name + ".toc");
        if (!File.Exists(toc))
            return null;
        try
        {
            foreach (var line in File.ReadLines(toc))
            {
                var m = VersionLine.Match(line);
                if (!m.Success)
                    continue;
                int Part(int i) => m.Groups[i].Success && int.TryParse(m.Groups[i].Value, out var v) ? v : 0;
                return new Version(Part(1), Part(2), Part(3));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    /// <summary>
    /// Installs each addon of <paramref name="names"/> that exists in <paramref name="addonsDir"/>: removes its folder in AddOns and the ones
    /// named like it with a suffix (<c>ForeverBots-1.2</c>), then copies the files. An addon that cannot be copied is listed in <c>Failed</c>; the others still install.
    /// An addon of <see cref="KeepNewer"/> whose copy in the game has a higher .toc version is left alone and listed in <c>Kept</c>.
    /// </summary>
    public static AddonInstallResult Install(string addonsDir, string gameDir, IEnumerable<string>? names = null)
    {
        var installed = new List<string>();
        var failed = new Dictionary<string, string>();
        var kept = new List<string>();
        foreach (var name in names ?? DefaultAddons)
        {
            var source = Path.Combine(addonsDir, name);
            if (!Directory.Exists(source))
                continue;
            try
            {
                var target = Path.Combine(gameDir, "Interface", "AddOns");
                if (KeepNewer.Contains(name, StringComparer.OrdinalIgnoreCase)
                    && TocVersion(Path.Combine(target, name), name) is { } have && TocVersion(source, name) is { } ours && have > ours)
                {
                    kept.Add(name);
                    continue;
                }
                Directory.CreateDirectory(target);
                var variant = new Regex("^" + Regex.Escape(name) + "($|[^A-Za-z0-9])", RegexOptions.IgnoreCase);
                foreach (var old in Directory.GetDirectories(target))
                {
                    var folder = Path.GetFileName(old);
                    if (!string.Equals(folder, name, StringComparison.OrdinalIgnoreCase) && variant.IsMatch(folder))
                        TryDelete(old);
                }
                var destination = Path.Combine(target, name);
                if (Directory.Exists(destination))
                    Directory.Delete(destination, recursive: true);
                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var to = Path.Combine(destination, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to, overwrite: true);
                }
                installed.Add(name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed[name] = e.Message;
            }
        }
        return new AddonInstallResult(installed, failed, kept);
    }

    private static void TryDelete(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
