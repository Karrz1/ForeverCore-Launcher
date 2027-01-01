using System.Diagnostics;
using Avalonia.Platform.Storage;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.News;
using WowForeverLauncher.Core.Update;

namespace WowForeverLauncher.App.Main;

/// <summary>
/// UPDATE with a server package installed: the package's own updater runs (as the original launcher's DoUpdate did), instead of only
/// opening the release page. When it put a new launcher in place, this one opens the new one and closes.
/// </summary>
public sealed partial class MainWindow
{
    private bool _packageUpdating;

    /// <summary>
    /// Runs the package's update and waits for it. False when there is no package here or this system cannot run its updater
    /// (the caller then opens the release page); true when it was handled (run, refused, or the player said no).
    /// <paramref name="upToDate"/>: the version the release check found nothing newer than. Only an update package the player picks can be
    /// installed then (the download has nothing to fetch), so a package without update.ps1 returns false and the caller says "nothing to update".
    /// </summary>
    public async Task<bool> RunPackageUpdateAsync(string? upToDate = null)
    {
        var serverDir = SafeServerDir();
        var programDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (PackageUpdate.FindRoot(serverDir, AppContext.BaseDirectory, programDir) is not { } root)
        {
            // written down: the one clue when a player says Update opened the web page (a player)
            if (upToDate is null)
                Log($"Update: no package found (server folder {serverDir ?? "-"}, launcher folder {AppContext.BaseDirectory}): the release page is opened");
            return false;
        }
        // the TortoiseBots beta is its own package: the normal update would put our release over it. It gets the newest beta release instead.
        if (WowForeverLauncher.Core.Bots.TortoiseBeta.IsBeta(root))
        {
            await WowForeverLauncher.App.Bots.TortoiseSwitch.UpdateBetaAsync(this, root);
            return true;
        }
        // update.ps1 runs hidden on every OS (PowerShell 7 through run-ps.sh on Linux and macOS); the update window exists on Windows only
        var script = File.Exists(Path.Combine(root, "repack", "update.ps1")) && ServerTabContent is { } tab ? tab : null;
        var start = script is null ? PackageUpdate.WindowStart(root, OperatingSystem.IsWindows()) : null;
        if (script is null && (start is null || upToDate is not null))
            return false;
        var l = Localizer.Current;
        if (_packageUpdating)
            return true;
        if (GameRunning)
        {
            await ConfirmWindow.Tell(this, l.T("app"), l.T("ask.update.game"));
            return true;
        }
        // with update.ps1 the player may also give an update package they already have (a zip), instead of the download
        string? zipPath = null;
        if (script is not null)
        {
            if (upToDate is not null)
            {
                // nothing newer to download: say so, and offer only the zip
                if (!await ConfirmWindow.Ask(this, l.T("app"), MainStrings.T("update.none", upToDate) + "\n\n" + MainStrings.T("update.zip.ask"), MainStrings.T("update.fromzip"), MainStrings.T("hosts.cancel")))
                    return true;
                if ((zipPath = await PickUpdateZipAsync()) is null)
                    return true;
            }
            else
            {
                var choice = await ConfirmWindow.Choose(this, l.T("app"), l.T("ask.update"), MainStrings.T("update.download"), MainStrings.T("update.fromzip"), MainStrings.T("hosts.cancel"));
                if (choice < 0)
                    return true;
                if (choice == 1 && (zipPath = await PickUpdateZipAsync()) is null)
                    return true;
            }
        }
        else if (!await AskAsync(l.T("ask.update")))
            return true;
        var program = PackageUpdate.WithoutDeletedMark(Environment.ProcessPath);
        var before = PackageUpdate.Stamp(program);
        _packageUpdating = true;
        UpdateButton.IsEnabled = false;
        try
        {
            // as the old launcher: update.ps1 runs hidden and its text goes to the Server tab's log (no second window, no second button);
            // the update window is only for a package without update.ps1
            if (script is not null)
            {
                Log($"Package update started: {root}");
                await script.RunPackageUpdateAsync(root, zipPath);
            }
            else
            {
                using var process = Process.Start(start!);
                if (process is null)
                    return false;
                Log($"Package update started (window): {root}");
                await process.WaitForExitAsync();
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // there is a package: its own Update-WoWForever.cmd is the way, not the release page
            Log($"Package update could not start ({start?.FileName ?? "update.ps1"}): {e.Message}");
            await ConfirmWindow.Tell(this, l.T("app"), $"{l.T("update.cmd")}\n\n{e.Message}");
            return true;
        }
        finally
        {
            _packageUpdating = false;
            UpdateButton.IsEnabled = true;
        }
        // the version the package has now; nothing newer left means the button goes
        var now = PackageVersion.Read(Path.Combine(root, "server"));
        if (now is not null && now != _installedVersion)
        {
            Log($"Package updated: {_installedVersion} -> {now}");
            _installedVersion = now;
            _latestVersion = null;
            Recompute();
        }
        if (program is not null && PackageUpdate.LauncherReplaced(program, before))
            _replacedSeen = await OpenNewLauncherAsync(program);
        return true;
    }

    private bool _replacedSeen;
    private (long Length, DateTime Written)? _replacedStamp;

    /// <summary>
    /// Linux: the launcher's own file was replaced while it stayed open (Update-WoWForever.sh or update.ps1 run in a terminal, or an
    /// update that started before this check existed). This process can no longer read the parts of itself it has not loaded yet, so
    /// the next Start or Stop would fail; the new launcher opens in its place. Called by the status timer (every 2.5 s). Waits while the
    /// game, an update in this launcher or a server task runs, while update.ps1 still holds the package's update.lock (a lock left by a
    /// crashed update does not count: <see cref="PackageUpdate.UpdateRunning"/>), and until the new file has stopped changing between
    /// two checks (tar may still be writing it). Tries again on the next check until the new launcher has started.
    /// </summary>
    private async Task CheckLauncherReplacedAsync()
    {
        if (_replacedSeen || _packageUpdating || GameRunning || ServerTabContent is { IsBusy: true } || !PackageUpdate.RunningProgramReplaced())
            return;
        var program = PackageUpdate.WithoutDeletedMark(Environment.ProcessPath);
        var programDir = Path.GetDirectoryName(program);
        if (PackageUpdate.UpdateRunning(PackageUpdate.FindRoot(programDir)) || PackageUpdate.UpdateRunning(PackageUpdate.FindRoot(SafeServerDir())))
        {
            _replacedStamp = null;
            return;
        }
        var stamp = PackageUpdate.Stamp(program);
        if (stamp is null || stamp.Value.Length == 0 || stamp != _replacedStamp)
        {
            // not there (yet), empty, or changed since the last check: look again in 2.5 s
            _replacedStamp = stamp;
            return;
        }
        Log($"The launcher's program file was replaced while it was open (an update): opening the new launcher ({program}).");
        // no question first: a box would wait for a click while this launcher can fail at anything it has not loaded yet
        _replacedSeen = await OpenNewLauncherAsync(program!, tell: false);
        if (!_replacedSeen)
            _replacedStamp = null;
    }

    /// <summary>
    /// As the old launcher: one message, then the new launcher opens in this one's place and this one closes. The message is skipped
    /// when this process cannot load what it needs any more (its file was replaced): the new launcher still opens.
    /// </summary>
    private async Task<bool> OpenNewLauncherAsync(string program, bool tell = true)
    {
        try
        {
            if (tell)
                await ConfirmWindow.Tell(this, Localizer.Current.T("app"), Localizer.Current.T("update.relaunch"));
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            Log($"The launcher was updated; opening the new one ({e.Message}).");
        }
        try
        {
            Process.Start(new ProcessStartInfo(program) { WorkingDirectory = Path.GetDirectoryName(program) ?? ".", UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException or FileLoadException)
        {
            Log($"Could not open the new launcher: {e.Message}. Close this one and open it again.");
            return false;
        }
        _closeConfirmed = true;
        Close();
        return true;
    }

    private async Task UpdateClickedAsync()
    {
        if (_selfUpdate is not null)
            await InstallSelfUpdateAsync();
        else if (!await RunPackageUpdateAsync())
            OpenReleasePage();
    }

    /// <summary>The update package (the release's .zip, on Linux also .tar.zst) the player picks; null when they cancel.</summary>
    private async Task<string?> PickUpdateZipAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = MainStrings.T("update.zip.pick"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(MainStrings.T("update.zip.type")) { Patterns = ["*.zip", "*.tar.zst"] }],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
