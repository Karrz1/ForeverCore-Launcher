using Avalonia.Controls;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.App.Main;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Setup;

internal static class InstallOffer
{
    /// <summary>The folder of the package this launcher sits in when it was unpacked but never installed (<see cref="PackageCheck.NeedsInstall"/>); else null.</summary>
    public static string? PendingRoot() =>
        PackageCheck.FindRoot(Path.GetDirectoryName(Environment.ProcessPath)) is { } root && PackageCheck.NeedsInstall(root) ? root : null;

    /// <summary>
    /// Before the install window opens: a path the install refuses or the download's quarantine mark (<see cref="PackageCheck.InstallProblem"/>) is
    /// told, and true says the install is not opened. The start checks these only while this PC's own server is selected, so a player who first
    /// joined a friend's server meets them here. The launcher stays open: PLAY on the friend's server keeps working.
    /// </summary>
    public static async Task<bool> RefusedAsync(Window owner, string root)
    {
        if (await Task.Run(() => PackageCheck.InstallProblem(root)) is not { } problem)
            return false;
        var text = MainStrings.T(problem.Kind switch
        {
            PackageProblemKind.Quarantined => "pkg.quarantined",
            PackageProblemKind.Cloud => "pkg.cloud",
            _ => "pkg.spaces",
        }, problem.Folder);
        await ConfirmWindow.Tell(owner, Localizer.Current.T("app"), text);
        return true;
    }
}
