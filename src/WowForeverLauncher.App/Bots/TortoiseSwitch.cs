using WowForeverLauncher.App.Main;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Setup;
using WowForeverLauncher.App.Tabs;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Bots;

/// <summary>
/// Moving between the player's own package (Forever bots) and the TortoiseBots beta package beside it (<see cref="TortoiseBeta"/>): used by the
/// bot choice at the first start and by the bots button of the Settings tab. Every move stops the realm and the folder's MySQL first,
/// because both packages use the same ports. <see cref="Core.Settings.LauncherSettings.Bots"/> follows the folder in use.
/// </summary>
internal static class TortoiseSwitch
{
    /// <summary>The package root of the server folder in use, or null.</summary>
    public static string? CurrentRoot() => TortoiseBeta.RootOfServerDir(ServerSession.Settings.ServerDir);

    /// <summary>The beta is built for Windows only, so the choice and the button are shown on Windows only.</summary>
    public static bool Offered => OperatingSystem.IsWindows();

    /// <summary>
    /// To the beta from the package at <paramref name="mainRoot"/>: switches when the beta is installed, else downloads it into its own folder
    /// (after the player said yes to the size), runs its normal install there and switches. <paramref name="askSwitch"/>: ask before switching
    /// to a beta that is already installed. True when the beta's server folder is now the one in use.
    /// </summary>
    public static async Task<bool> ToBetaAsync(MainWindow window, string mainRoot, bool askSwitch)
    {
        if (window.IsGameRunning)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("game"));
            return false;
        }
        var settings = window.Settings;
        var betaRoot = TortoiseBeta.Folder(mainRoot);
        if (!TortoiseBeta.Installed(betaRoot))
        {
            // the install refuses a path with a space on Windows: say so before downloading (the player's own folder may have one)
            if (!PackageCheck.PathUsable(betaRoot))
            {
                await BotDialogs.MessageAsync(window, MainStrings.T("pkg.spaces", betaRoot));
                return false;
            }
            if (!TortoiseBeta.IsBeta(betaRoot))
            {
                using var http = new HttpClient();
                if (await TortoiseBeta.FindAsync(http, CancellationToken.None) is not { } release)
                {
                    await BotDialogs.MessageAsync(window, TortoiseStrings.T("none"));
                    return false;
                }
                var size = release.Size > 0 ? TortoiseBetaWindow.Mb(release.Size) : "?";
                if (!await BotDialogs.ConfirmAsync(window, TortoiseStrings.T("ask.install", betaRoot, size)))
                    return false;
                if (await TortoiseBetaWindow.Open(window, release, betaRoot) is { } failed)
                {
                    if (failed.Length > 0)
                        await BotDialogs.MessageAsync(window, TortoiseStrings.T("failed", failed));
                    return false;
                }
            }
            // the beta's own install: its MySQL data, certificates and first account, as for any package. Our realm and its MySQL stop
            // first, because the beta's MySQL uses the same port.
            if (!await StopAsync(window, mainRoot))
                return false;
            if (!await InstallWindow.Open(window, settings, betaRoot, fromWelcome: false) || !TortoiseBeta.Installed(betaRoot))
                return false;
        }
        else if (await OfferUpdateAsync(window, betaRoot, CurrentRoot() ?? mainRoot) != UpdateResult.Updated
            && askSwitch && !await BotDialogs.ConfirmAsync(window, TortoiseStrings.T("ask.switch")))
        {
            // after an update the player already said yes once: no second question
            return false;
        }
        settings.MainServerDir = Path.Combine(mainRoot, "server");
        return await SwitchFolderAsync(window, mainRoot, Path.Combine(betaRoot, "server"), Core.Settings.BotFlavor.Tortoise);
    }

    internal enum UpdateResult { None, Declined, Updated, Failed }

    /// <summary>A newer beta release than the one at <paramref name="betaRoot"/>, or null (none, or the release page cannot be read).</summary>
    private static async Task<TortoiseBetaRelease?> NewerAsync(string betaRoot)
    {
        using var http = new HttpClient();
        return await TortoiseBeta.FindAsync(http, CancellationToken.None) is { } release && TortoiseBetaUpdate.IsNewer(release, betaRoot)
            ? release
            : null;
    }

    /// <summary>When a newer beta is out, offers to update the installed one (<see cref="UpdateAsync"/>) before switching to it.</summary>
    private static async Task<UpdateResult> OfferUpdateAsync(MainWindow window, string betaRoot, string? runningRoot) =>
        await NewerAsync(betaRoot) is { } release ? await UpdateAsync(window, betaRoot, release, runningRoot) : UpdateResult.None;

    /// <summary>
    /// The Update button while the beta is the server folder in use: updates it when a newer beta is out, else says it is up to date.
    /// </summary>
    public static async Task UpdateBetaAsync(MainWindow window, string betaRoot)
    {
        if (!Offered)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("update"));
            return;
        }
        if (window.IsGameRunning)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("update.game"));
            return;
        }
        using var http = new HttpClient();
        if (await TortoiseBeta.FindAsync(http, CancellationToken.None) is not { } release)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("none"));
            return;
        }
        if (!TortoiseBetaUpdate.IsNewer(release, betaRoot))
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("update.current", TortoiseBeta.InstalledTag(betaRoot) ?? release.Tag));
            return;
        }
        await UpdateAsync(window, betaRoot, release, betaRoot);
    }

    /// <summary>
    /// Puts <paramref name="release"/> over the installed beta at <paramref name="betaRoot"/>, after the player said yes: download and check
    /// (nothing changes yet), stop the realm in use (<paramref name="runningRoot"/>, whose MySQL shares the port), back up the beta's
    /// databases with its own MySQL, stop that MySQL, swap the files (<see cref="TortoiseBetaUpdate"/>). The beta's characters and the
    /// player's settings stay; when any step fails the beta stays as it was and the player is told.
    /// </summary>
    internal static async Task<UpdateResult> UpdateAsync(MainWindow window, string betaRoot, TortoiseBetaRelease release, string? runningRoot)
    {
        var size = release.Size > 0 ? TortoiseBetaWindow.Mb(release.Size) : "?";
        if (!await BotDialogs.ConfirmAsync(window, TortoiseStrings.T("ask.update", release.Tag, size)))
            return UpdateResult.Declined;
        string? newRoot = null;
        if (await TortoiseBetaWindow.Run(window, async (w, http, cancel) =>
                newRoot = await TortoiseBetaUpdate.PrepareAsync(http, release, betaRoot, w.Report, cancel)) is { } failed)
        {
            if (failed.Length > 0)
                await BotDialogs.MessageAsync(window, TortoiseStrings.T("update.failed", failed));
            return UpdateResult.Failed;
        }
        if (!await StopAsync(window, runningRoot))
            return UpdateResult.Failed;
        if (MySqlLayout.FromRoot(betaRoot) is not { } layout)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("update.failed", "config/my.ini"));
            return UpdateResult.Failed;
        }
        var mysql = new MySqlController(layout);
        var swapped = false;
        var error = await TortoiseBetaWindow.Run(window, async (w, _, cancel) =>
        {
            var backup = TortoiseBetaUpdate.NewBackupFolder(betaRoot, release.Tag, DateTime.Now);
            try
            {
                w.Show(TortoiseStrings.T("update.backup"));
                await mysql.StartAsync(cancel);
                await TortoiseBetaUpdate.BackupDatabasesAsync(layout, backup, cancel);
            }
            finally
            {
                if ((await Task.Run(mysql.GetSnapshot)).Running)
                    await mysql.StopAsync(CancellationToken.None);
            }
            w.Show(TortoiseStrings.T("update.files"));
            await Task.Run(() => TortoiseBetaUpdate.Apply(newRoot!, betaRoot, backup, release.Tag), CancellationToken.None);
            swapped = true;
            TortoiseBetaUpdate.PruneBackups(betaRoot);
        });
        TortoiseBeta.DeleteWork(betaRoot);
        if (!swapped)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("update.failed", error is { Length: > 0 } ? error : TortoiseStrings.T("cancel")));
            return UpdateResult.Failed;
        }
        await BotDialogs.MessageAsync(window, TortoiseStrings.T("update.done", release.Tag));
        return UpdateResult.Updated;
    }

    /// <summary>Back from the beta to the player's own package (asked first). True when the player's own server folder is in use again.</summary>
    public static async Task<bool> BackAsync(MainWindow window)
    {
        if (window.IsGameRunning)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("game"));
            return false;
        }
        var main = window.Settings.MainServerDir;
        if (main.Length == 0 || !Directory.Exists(main))
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("nomain"));
            return false;
        }
        if (!await BotDialogs.ConfirmAsync(window, TortoiseStrings.T("ask.back")))
            return false;
        return await SwitchFolderAsync(window, CurrentRoot(), main, Core.Settings.BotFlavor.Forever);
    }

    private static async Task<bool> SwitchFolderAsync(MainWindow window, string? fromRoot, string serverDir, Core.Settings.BotFlavor bots)
    {
        if (!await StopAsync(window, fromRoot))
            return false;
        try
        {
            await ServerSession.ChangeFolderAsync(serverDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("failed", e.Message));
            return false;
        }
        window.Settings.Bots = bots;
        window.SaveSettings();
        window.SettingsChanged();
        return true;
    }

    /// <summary>
    /// Stops the realm and the MySQL of the package at <paramref name="root"/>. Through the Server tab when it is built (it shows the stop);
    /// else directly, as at the first start, when the install may have left the package's MySQL running.
    /// </summary>
    private static async Task<bool> StopAsync(MainWindow window, string? root)
    {
        if (window.GetTabContent(TabId.Server) is ServerTab tab)
            return await tab.StopForFolderSwitchAsync();
        try
        {
            await ServerSession.Controller.SetAutoRestartAsync(false);
            await ServerSession.Controller.StopAsync();
            if (root is not null && MySqlLayout.FromServerDir(Path.Combine(root, "server")) is { } layout)
            {
                var mysql = new MySqlController(layout);
                if ((await Task.Run(mysql.GetSnapshot)).Running)
                    await mysql.StopAsync();
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await BotDialogs.MessageAsync(window, TortoiseStrings.T("failed", e.Message));
            return false;
        }
    }
}
