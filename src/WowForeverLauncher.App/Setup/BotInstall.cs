using Avalonia.Controls;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Main;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Setup;

/// <summary>
/// The install of a package that was never installed, with the bot choice in front of it: the player picks Forever bots or the TortoiseBots
/// beta (<see cref="BotChoiceWindow"/>, Windows only, while a beta is published, asked until a choice was installed), the package installs as always, and for the beta
/// <see cref="TortoiseSwitch.ToBetaAsync"/> then downloads and installs the beta beside it and switches to it. The player's own package is
/// always installed first: the beta takes its game data from there, and "Back to Forever bots" needs it.
/// </summary>
internal static class BotInstall
{
    /// <summary>True when the package installed (whatever came of the beta after it); false when the player went back or the install did not finish.</summary>
    public static async Task<bool> InstallAsync(Window owner, LauncherSettings settings, string root, bool fromWelcome)
    {
        var pick = BotFlavor.Forever;
        if (TortoiseSwitch.Offered && settings.Bots == BotFlavor.Unasked && await BetaPublishedAsync())
        {
            if (await BotChoiceWindow.Open(owner) is not { } picked)
                return false;
            pick = picked;
        }
        if (!await InstallWindow.Open(owner, settings, root, fromWelcome))
            return false;
        settings.Bots = BotFlavor.Forever;
        Save(settings);
        if (pick == BotFlavor.Tortoise && owner is MainWindow window && !await TortoiseSwitch.ToBetaAsync(window, root, askSwitch: false))
            await BotDialogs.MessageAsync(owner, TortoiseStrings.T("choice.fallback"));
        return true;
    }

    /// <summary>The choice is only shown while a beta is on the release page; without one (or offline) the package installs with Forever bots.</summary>
    private static async Task<bool> BetaPublishedAsync()
    {
        using var http = new HttpClient();
        return await TortoiseBeta.FindAsync(http, CancellationToken.None) is not null;
    }

    private static void Save(LauncherSettings settings)
    {
        try
        {
            settings.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the choice is only remembered to not ask again; the next start asks once more
        }
    }
}
