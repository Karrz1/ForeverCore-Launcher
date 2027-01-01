using System.Diagnostics;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Main;

public sealed partial class MainWindow
{
    /// <summary>
    /// When the launcher opens on its own installed server and that server is down: what would stop the next start is said before it does, with a
    /// button that puts it right. Nothing is changed without the player's yes, and a running server is left alone.
    /// </summary>
    private async Task HelpBeforeStartAsync()
    {
        if (Program.AutoPlay || !_settings.Current.IsLocal || PackagePrepare.RootOf(ServerSession.Settings.ServerDir) is not { } root || !PackageCheck.HasOwnServer(root))
            return;
        if ((await Task.Run(ServerSession.Controller.GetSnapshot)).AnyRunning)
            return;
        await HelpRuntimeAsync(root);
    }

    /// <summary>
    /// The Visual C++ runtime (<see cref="VcRuntime"/>). A server that runs with an old one keeps running for many players, so that question comes once
    /// per version; a missing file is asked every time, because nothing starts without it.
    /// </summary>
    private async Task HelpRuntimeAsync(string root)
    {
        if (await Task.Run(() => VcRuntime.Check(root)) is not { State: not VcRuntimeState.Ok } report)
            return;
        Log($"Visual C++ runtime: {report.State} ({report.Detail})");
        var old = report.State == VcRuntimeState.Old;
        if (old && _settings.RuntimeAsked == report.Detail)
            return;
        var canInstall = VcRuntime.CanInstall(root);
        var yes = await ConfirmWindow.Ask(this, L.T("app"), StartHelpStrings.T(old ? "help.runtime.old" : "help.runtime.missing", report.Detail),
            StartHelpStrings.T(canInstall ? "help.btn.install" : "help.btn.download"), StartHelpStrings.T("help.btn.later"));
        if (old)
        {
            _settings.RuntimeAsked = report.Detail;
            SaveSettings();
        }
        if (!yes)
            return;
        if (canInstall && ServerTabContent is { } tab)
        {
            var good = false;
            await tab.RunFixAsync(StartHelpStrings.T("help.runtime.work"), async log => good = await VcRuntime.InstallAsync(root, log, CancellationToken.None));
            if (good || !await ConfirmWindow.Ask(this, L.T("app"), StartHelpStrings.T("help.runtime.failed"), StartHelpStrings.T("help.btn.download"), StartHelpStrings.T("help.btn.later")))
                return;
        }
        OpenAddress(VcRuntime.DownloadUrl);
    }

    private void OpenAddress(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log($"Could not open {address}: {e.Message}");
        }
    }
}
