using WowForeverLauncher.App.Client;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Update;

namespace WowForeverLauncher.App.Main;

/// <summary>
/// The launcher's own update (the original's SelfUpdate hook in MainForm): for a launcher without a server package, the newest release's
/// signed program replaces this one. The UPDATE button then installs it instead of opening the release page.
/// </summary>
public sealed partial class MainWindow
{
    private SelfUpdate? _selfUpdate;
    private bool _selfUpdating;

    /// <summary>
    /// The tag of a newer signed launcher program in the newest release, or null (also when this program is the launcher of the installed
    /// server package, which the package update keeps new, when this build cannot replace itself, or when offline). A package's version.json
    /// alone no longer skips the check: a renamed or copied launcher next to it is not updated by the package, and was told it had the
    /// newest version (a player 12-08, an 11-29 WoWForeverLauncher_new.exe). Remembers the update for <see cref="InstallSelfUpdateAsync"/>.
    /// </summary>
    private async Task<string?> CheckSelfUpdateAsync()
    {
        if (SelfUpdate.CurrentProgramPath() is not { } program || (_installedVersion is not null && SelfUpdate.IsPackageProgram(program)))
            return null;
        try
        {
            _selfUpdate = await SelfUpdate.CheckAsync(Http, _feed.Repository, program);
        }
        catch (OperationCanceledException)
        {
            _selfUpdate = null;
        }
        return _selfUpdate is { } update ? (update.Tag.Length > 0 ? update.Tag : "?") : null;
    }

    /// <summary>
    /// When this program is a copy beside the package (renamed or kept elsewhere) and the package's own launcher is a newer build: the
    /// message that says to start that one instead, else null. The "newest version" answer names the package's version, which says nothing
    /// about such a copy.
    /// </summary>
    public string? OtherLauncherNote()
    {
        if (SelfUpdate.CurrentProgramPath() is not { } program || SelfUpdate.IsPackageProgram(program))
            return null;
        var serverDir = SafeServerDir();
        var folders = new[] { AppContext.BaseDirectory, serverDir is { Length: > 0 } ? Path.GetDirectoryName(serverDir.TrimEnd('/', '\\')) : null, serverDir };
        // only a copy older than the real launcher (a newer test build kept beside it is the player's choice)
        if (SelfUpdate.OtherPackageProgram(program, folders) is not { } other || File.GetLastWriteTimeUtc(other) <= File.GetLastWriteTimeUtc(program))
            return null;
        var date = File.Exists(program) ? File.GetLastWriteTime(program).ToString("yyyy-MM-dd") : "?";
        return MainStrings.T("update.copy", Path.GetFileName(program), date, other);
    }

    /// <summary>Installs the update <see cref="CheckSelfUpdateAsync"/> found; false when there is none (the Server tab's Update button).</summary>
    public async Task<bool> RunSelfUpdateAsync()
    {
        if (_selfUpdate is null)
            return false;
        await InstallSelfUpdateAsync();
        return true;
    }

    private async Task InstallSelfUpdateAsync()
    {
        if (_selfUpdate is not { } update || _selfUpdating || SelfUpdate.CurrentProgramPath() is not { } program)
            return;
        var l = Localizer.Current;
        if (GameRunning)
        {
            await ConfirmWindow.Tell(this, l.T("app"), l.T("ask.update.game"));
            return;
        }
        if (!await ConfirmWindow.Ask(this, l.T("app"), l.T("update.ask.self", update.Tag), MainStrings.T("yes"), MainStrings.T("no")))
            return;
        _selfUpdating = true;
        UpdateButton.IsEnabled = false;
        try
        {
            // the shared client times out after 15 seconds; the program is tens of megabytes
            using var download = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            await update.InstallAsync(download, program);
        }
        catch (Exception e) when (e is InvalidDataException or HttpRequestException or IOException or UnauthorizedAccessException
                                      or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            Log($"Self-update failed: {e}");
            await ConfirmWindow.Tell(this, l.T("app"), l.T("update.failed", e.Message));
            return;
        }
        finally
        {
            _selfUpdating = false;
            UpdateButton.IsEnabled = true;
        }
        _closeConfirmed = true;
        Close();
    }
}
