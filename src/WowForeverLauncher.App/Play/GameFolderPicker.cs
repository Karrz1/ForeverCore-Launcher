using WowForeverLauncher.App.Main;
using Avalonia.Platform.Storage;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Play;

/// <summary>
/// The original's PickGameFolder: the player chooses the folder with Wow.exe (in _forever_) or WowB.exe (in _classic_beta_). A folder
/// whose build is not accepted is a question first (the list can lag behind a Battle.net update); the choice is remembered as picked,
/// so no automatic find replaces it.
/// </summary>
internal static class GameFolderPicker
{
    /// <summary>The chosen game folder, saved in the settings and the saved-client file; null when the player cancelled or declined.</summary>
    public static async Task<string?> PickAsync(MainWindow window, LauncherSettings settings, GameDirectoryFinder finder, BuildCatalog catalog)
    {
        var l = Localizer.Current;
        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = MainStrings.T("game.pick"), AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } path)
            return null;
        var choice = finder.Evaluate(path);
        if (choice.Error is not null)
        {
            await ConfirmWindow.Tell(window, l.T("app"), choice.Error, MainStrings.T("ok"));
            return null;
        }
        // a build this package does not list is the player's call: the list can lag behind a Battle.net update
        if (choice.NeedsConfirmation && choice.Game is { } other
            && !await ConfirmWindow.Ask(window, l.T("app"), catalog.AskOtherBuild(other.Dir, other.Version, l.T("build.ask.folder")), MainStrings.T("yes"), MainStrings.T("no")))
            return null;
        var dir = choice.Game!.Dir;
        try
        {
            finder.SavePicked(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await ConfirmWindow.Tell(window, l.T("app"), l.T("bots.failed", e.Message), MainStrings.T("ok"));
        }
        settings.GameDir = dir;
        window.SaveSettings();
        window.SettingsChanged();
        return dir;
    }
}
