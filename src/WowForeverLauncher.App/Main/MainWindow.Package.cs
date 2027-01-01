using WowForeverLauncher.App.Setup;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Main;

public sealed partial class MainWindow
{
    /// <summary>
    /// What <see cref="PackageCheck"/> finds (the launcher runs from a temporary folder, the package was not unpacked completely, a path the
    /// install refuses) is told once and the launcher closes. The launcher program itself is not part of the file check. The path and quarantine
    /// checks of a package that was never installed apply only while this PC's own server is selected: on a friend's server the package is just the
    /// game's launcher (issue #27), and <see cref="InstallOffer.RefusedAsync"/> tells them when the install is opened.
    /// </summary>
    private async Task<bool> PackageProblemAsync()
    {
        var serverDir = SafeServerDir();
        var server = _settings.Current;
        var ownServer = server.IsLocal && TunnelOf(server) is null;
        var problem = await Task.Run(() => PackageCheck.Find(
            AppContext.BaseDirectory,
            [
                Path.GetDirectoryName(Environment.ProcessPath),
                serverDir is null ? null : Path.GetDirectoryName(serverDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            ],
            ownServer: ownServer));
        if (problem is null)
            return false;
        var text = problem.Kind switch
        {
            PackageProblemKind.Temp => MainStrings.T("pkg.temp", problem.Folder),
            PackageProblemKind.Missing => MainStrings.T("pkg.missing", problem.Missing.Count, "    " + string.Join("\n    ", problem.Missing.Take(3))),
            PackageProblemKind.Translocated => MainStrings.T("pkg.translocated", problem.Folder),
            PackageProblemKind.DiskImage => MainStrings.T("pkg.diskimage", problem.Folder),
            PackageProblemKind.Quarantined => MainStrings.T("pkg.quarantined", problem.Folder),
            PackageProblemKind.Cloud => MainStrings.T("pkg.cloud", problem.Folder),
            _ => MainStrings.T("pkg.spaces", problem.Folder),
        };
        await ConfirmWindow.Tell(this, Localizer.Current.T("app"), text);
        _closeConfirmed = true;
        Close();
        return true;
    }

    /// <summary>
    /// The folder of the package this launcher sits in while it was unpacked but never installed (<see cref="PackageCheck.NeedsInstall"/>), else
    /// null. The realm card, the line at the bottom and PLAY say so, and the card's Install button (like the first choice of the Welcome form)
    /// opens the install window on every system.
    /// </summary>
    private string? _installRoot;

    /// <summary>The package this launcher sits in has not been installed: there is no server to start yet.</summary>
    public bool NeedsInstall => _installRoot is not null;

    /// <summary>
    /// The package has not been installed and the selected server is this PC's own one, which then does not exist yet: PLAY waits for the
    /// install. A friend's server (joined with a code or added by hand) needs only the game, so PLAY works without the install
    /// (a player, Steam Deck, issue #27: Login and World green, PLAY greyed out with "Not installed").
    /// </summary>
    private bool InstallBlocksPlay => NeedsInstall && IsLocalServer(_settings.Current);

    /// <summary>Looks again whether the package still has to be installed (after the install or the first-run setup) and redraws what depends on it.</summary>
    private void RefreshInstallState()
    {
        _installRoot = InstallOffer.PendingRoot();
        Recompute();
    }

    /// <summary>The Install button of the realm card: the install window, then everything that depends on the answer is read again.</summary>
    private async Task RunInstallAsync()
    {
        if (_installRoot is not { } root || await InstallOffer.RefusedAsync(this, root))
            return;
        await BotInstall.InstallAsync(this, _settings, root, fromWelcome: false);
        RefreshInstallState();
        SettingsChanged();
    }
}
