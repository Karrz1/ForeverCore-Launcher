using System.Diagnostics;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;
using WowForeverLauncher.Core.News;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Main;

public sealed partial class MainWindow
{
    /// <summary>Linux: the Steam preset of an earlier launcher, untouched since, becomes today's (<see cref="RunnerPreset.UpgradeOldSteam"/>).</summary>
    private void HealLaunchPreset()
    {
        if (!OperatingSystem.IsLinux())
            return;
        try
        {
            if (!RunnerPreset.UpgradeOldSteam(_settings, System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile)))
                return;
            SaveSettings();
            Log($"Heal: the Proton (Steam) launch command now runs inside the Steam Linux Runtime: {_settings.LaunchCommand}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"Heal of the launch command: {e.Message}");
        }
    }

    /// <summary>
    /// Linux, before the game starts: the certificate authority of the server about to be played (this PC's own, or the one trusted when a
    /// friend's server was added) is trusted in the Wine prefix the launch command runs the game in, when it is not yet. Wine makes the
    /// prefix at the first start, after the setup trusted the authority in the system store, and Proton inside the Steam Linux Runtime may
    /// not read that store. No password is asked: the prefix belongs to the player. A failure is written to the log and the game starts
    /// anyway (the login check then names a certificate problem).
    /// </summary>
    private async Task HealPrefixTrustAsync(ServerEntry server)
    {
        if (!OperatingSystem.IsLinux() || CertificateTrustFactory.LinuxLayerProviders?.Invoke() is not { Count: > 0 } prefixes)
            return;
        try
        {
            if (CaPemFor(server) is not { } pem)
                return;
            foreach (var prefix in prefixes)
            {
                if (prefix.IsTrusted(pem))
                    continue;
                var result = await prefix.TrustAsync(pem);
                Log($"Heal: {result.Message}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Log($"Heal of the certificate in the game's prefix: {e.Message}");
        }
    }

    /// <summary>The certificate authority (PEM) of <paramref name="server"/> this launcher keeps, or null.</summary>
    private static string? CaPemFor(ServerEntry server)
    {
        string? file;
        if (server.IsLocal)
        {
            file = SetupState.ExistingCertsDir(ServerSession.Settings) is { } dir ? new CertificateFiles(dir).CaCertPath : null;
        }
        else
        {
            file = JoinedServerStore.Load().Get(server.Name)?.CaHash is { Length: >= 16 } hash ? AddServerWindow.CaFile(hash) : null;
        }
        return file is not null && File.Exists(file) ? File.ReadAllText(file) : null;
    }

    /// <summary>
    /// When the launcher opens on its own server's package, puts right what an update could leave (<see cref="PackageHeal"/>), with no
    /// question, so pressing Update once ends with the server up and the realm listed, as with the old launcher:
    /// <list type="bullet">
    /// <item>secrets\first-login.txt missing on a folder with a server: written (the old updaters took such a folder for join-only)</item>
    /// <item>the accepted game builds written to the server settings</item>
    /// <item>servers running the old program, or the old list of builds: restarted cleanly (characters are saved)</item>
    /// <item>servers stopped after an update that did not start them: started</item>
    /// </list>
    /// True when it started or restarted the server (the autostart then has nothing to do).
    /// </summary>
    private async Task<bool> HealPackageAsync()
    {
        try
        {
            if (!OperatingSystem.IsWindows() || !_settings.Current.IsLocal || !ServerSession.Settings.IsConfigured)
                return false;
            var serverDir = ServerSession.Settings.ServerDir;
            if (PackagePrepare.RootOf(serverDir) is not { } root || !PackageCheck.HasOwnServer(root))
                return false;

            var wroteFirstLogin = await Task.Run(() => PackageHeal.WriteMissingFirstLogin(root));
            if (wroteFirstLogin)
                Log("Heal: secrets\\first-login.txt was missing on a folder with its own server: written");
            var version = PackageVersion.Read(serverDir) ?? "";
            var updated = wroteFirstLogin || (_settings.LastPackageVersion.Length > 0 && version.Length > 0 && version != _settings.LastPackageVersion);
            if (version.Length > 0 && version != _settings.LastPackageVersion)
            {
                _settings.LastPackageVersion = version;
                SaveSettings();
            }
            var buildsChanged = await Task.Run(() => PackagePrepare.SyncAcceptedBuilds(root));
            if (buildsChanged)
                Log("Heal: the accepted game builds in bnetserver.conf / worldserver.conf were out of date: written");

            if (ServerTabContent is not { IsBusy: false } tab)
                return false;
            var snapshot = await Task.Run(ServerSession.Controller.GetSnapshot);
            if (snapshot.AnyRunning)
            {
                var old = OldProgram(snapshot.World) || OldProgram(snapshot.Login)
                    || await Task.Run(() => PackageHeal.OldProgramInUse(ServerSession.Settings.WorldBinaryPath) | PackageHeal.OldProgramInUse(ServerSession.Settings.LoginBinaryPath));
                if (!old && !buildsChanged)
                    return false;
                Log($"Heal: restarting the server ({(old ? "it runs the program from before the update" : "it was started with the old game builds")})");
                _ = tab.RestartAfterChangeAsync();
                return true;
            }
            if (!updated || snapshot.Login.Listening || snapshot.World.Listening)
                return false;
            Log($"Heal: the update to {version} left the server stopped: starting it");
            _ = tab.StartAfterUpdateAsync();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log($"Heal at start: {e.Message}");
            return false;
        }
    }

    private static bool OldProgram(ServerProcessInfo info)
    {
        if (info.Pid is not { } pid)
            return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            string? path = null;
            try
            {
                path = process.MainModule?.FileName;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
            }
            return PackageHeal.RunsOldProgram(path, ServerSession.Settings.BinaryPath(info.Role), process.StartTime.ToUniversalTime());
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
}
