using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.App.Settings;

namespace WowForeverLauncher.App.Play;

/// <summary>Builds the game folder finder the way the launcher always uses it: the player's folder first, then Battle.net's records, the usual places and the prefixes of the start-command presets.</summary>
internal static class GameFinders
{
    public static GameDirectoryFinder Create(LauncherSettings settings, BuildCatalog? catalog = null)
    {
        var configDir = Path.GetDirectoryName(LauncherSettings.DefaultPath)!;
        var userDirs = settings.GameDir.Length > 0 ? new[] { settings.GameDir } : [];
        return new GameDirectoryFinder(catalog ?? BuildCatalog.ForLauncher(configDir), IClientLocator.Create(userDirs, PrefixRoots()), configDir, userDirs);
    }

    /// <summary>Folders inside the compatibility prefixes the start-command presets name: the game is often installed there.</summary>
    private static IEnumerable<string> PrefixRoots() => RunnerPreset.All().SelectMany(preset => preset.DriveRoots());
}
