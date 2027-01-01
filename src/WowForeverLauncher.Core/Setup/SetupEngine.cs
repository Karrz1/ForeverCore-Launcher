using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Setup;

/// <summary>
/// The first-run setup as a list of steps the wizard window walks through, one method per step. A step never throws for a problem the
/// player can fix: it returns a <see cref="SetupResult"/> with a message and advice. Nothing is written to the player's settings
/// before <see cref="Summary"/>; the steps that change other files (certificates, the server's conf, the hosts file, the certificate
/// store, the server's accounts) say so in their message and are safe to run again.
/// </summary>
public sealed partial class SetupEngine(SetupServices services)
{
    public SetupServices Services => services;

    /// <summary>The answers so far, taken from what the player already has set up.</summary>
    public SetupState CreateState(LauncherSettings settings)
    {
        var hosting = HostingState.Load(services.HostingStatePath);
        var server = ServerSettings.Load(services.ServerSettingsPath);
        var entry = settings.Servers.FirstOrDefault(s => s.IsLocal) ?? settings.Current;
        return new SetupState
        {
            GameDir = settings.GameDir,
            LaunchCommand = settings.LaunchCommand,
            LaunchEnvironment = new Dictionary<string, string>(settings.LaunchEnvironment),
            Server = server,
            Portal = entry.Portal,
            CertsDir = hosting.CertsDir,
        };
    }

    /// <summary>The player left the wizard on purpose: it does not open again by itself.</summary>
    public SetupResult Skip(LauncherSettings settings)
    {
        settings.SetupDone = true;
        return Save(settings, "Setup skipped. You can run it again from the menu.");
    }

    /// <summary>Writes the answers into the launcher and server settings and marks the setup as done.</summary>
    public SetupResult<IReadOnlyList<string>> Summary(SetupState state, LauncherSettings settings)
    {
        var lines = new List<string>();
        if (state.Game is { } game)
        {
            settings.GameDir = game.Dir;
            lines.Add($"Game: {game.ExePath}" + (game.Version is null ? "" : $" (build {game.Version})"));
            if (state.GamePicked)
                services.Finder.SavePicked(game.Dir);
        }
        else if (settings.GameDir.Length > 0)
            lines.Add($"Game: {settings.GameDir} (unchanged)");
        else
            lines.Add("Game: not chosen yet. Choose the game folder in the launcher before you play.");

        settings.LaunchCommand = state.LaunchCommand;
        settings.LaunchEnvironment = new Dictionary<string, string>(state.LaunchEnvironment);
        lines.Add(state.LaunchCommand.Length == 0 ? "Start command: the game program itself" : $"Start command: {state.LaunchCommand}");

        if (state.ServerWanted)
        {
            var entry = settings.Servers.FirstOrDefault(s => s.IsLocal);
            if (entry is not null)
            {
                var ports = state.Server.ResolvePorts();
                entry.Portal = state.Portal;
                entry.LoginPort = ports.Login;
                entry.RestPort = ports.Rest;
                entry.WorldPort = ports.World;
                settings.SelectedServer = entry.Name;
            }
            lines.Add($"Server: {state.Server.ServerDir}");
            if (state.Results.TryGetValue(SetupStep.Certificates, out var certs))
                lines.Add($"Certificates: {certs.Message}");
            if (state.AccountEmail.Length > 0)
                lines.Add($"Account: {state.AccountEmail}");
        }
        else
        {
            lines.Add("Server: none on this PC (you join friends' servers).");
        }

        try
        {
            if (state.ServerWanted)
            {
                state.Server.Save(services.ServerSettingsPath);
                var hosting = HostingState.Load(services.HostingStatePath);
                hosting.ServerDir = state.Server.ServerDir;
                hosting.CertsDir = state.EffectiveCertsDir;
                hosting.Portal = state.Portal;
                hosting.Save(services.HostingStatePath);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new SetupResult<IReadOnlyList<string>>(SetupStatus.Failed, $"The server settings could not be saved: {e.Message}",
                "Check that you may write in the launcher's settings folder, then try again.", lines);
        }

        settings.SetupDone = true;
        var saved = Save(settings, "Setup is done.");
        return new SetupResult<IReadOnlyList<string>>(saved.Status, saved.Message, saved.Advice, lines);
    }

    private SetupResult Save(LauncherSettings settings, string doneMessage)
    {
        try
        {
            settings.Save(services.SettingsPath);
            return new SetupResult(SetupStatus.Ok, doneMessage);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new SetupResult(SetupStatus.Failed, $"The settings could not be saved: {e.Message}",
                "Check that you may write in the launcher's settings folder, then try again.");
        }
    }

    private static SetupResult<T> Result<T>(SetupStatus status, string message, T? value, string? advice = null) => new(status, message, advice, value);
}
