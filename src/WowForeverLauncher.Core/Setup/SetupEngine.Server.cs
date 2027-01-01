using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Setup;

/// <summary>What the server folder holds.</summary>
/// <param name="Missing">Every piece not found, named as a player would (for example "worldserver.conf").</param>
/// <param name="Ports">The ports the conf files set (the servers' own defaults where they do not).</param>
public sealed record ServerFolderReport(
    string Dir,
    bool LoginBinary,
    bool WorldBinary,
    bool LoginConf,
    bool WorldConf,
    bool ConfFolder,
    IReadOnlyList<string> Missing,
    ServerPorts Ports);

public sealed partial class SetupEngine
{
    /// <summary>
    /// Checks the server folder in <see cref="SetupState.Server"/>: the login and world server programs and their conf files.
    /// The server is optional; <see cref="SetupState.SkipServer"/> skips this step.
    /// </summary>
    public SetupResult<ServerFolderReport> ConfigureServer(SetupState state)
    {
        if (state.SkipServer)
        {
            return state.Record(SetupStep.Server, Result<ServerFolderReport>(SetupStatus.Skipped,
                "No server on this PC: you join servers of friends.", null));
        }

        var server = state.Server;
        if (!server.IsConfigured)
        {
            return state.Record(SetupStep.Server, Result<ServerFolderReport>(SetupStatus.Failed, "Choose the server folder.", null,
                "It holds bnetserver, worldserver and their .conf files. Without an own server, skip this step."));
        }

        var problem = server.Validate();
        var missing = new List<string>();
        foreach (var path in new[] { server.LoginBinaryPath, server.WorldBinaryPath, server.LoginConfPath, server.WorldConfPath })
        {
            if (!File.Exists(path))
                missing.Add(Path.GetFileName(path));
        }
        var report = new ServerFolderReport(
            server.ServerDir,
            File.Exists(server.LoginBinaryPath),
            File.Exists(server.WorldBinaryPath),
            File.Exists(server.LoginConfPath),
            File.Exists(server.WorldConfPath),
            Directory.Exists(server.WorldConfPath + ".d"),
            missing,
            server.ResolvePorts());

        if (problem is not null)
        {
            var hint = Directory.Exists(server.ServerDir) ? FolderHint(server) : null;
            return state.Record(SetupStep.Server, Result(SetupStatus.Failed, problem, report,
                missing.Count > 0 ? $"Missing: {string.Join(", ", missing)}." + (hint is null ? "" : " " + hint) : null));
        }

        var notRunnable = new[] { server.LoginBinaryPath, server.WorldBinaryPath }.Where(p => !IsRunnable(p)).ToList();
        if (notRunnable.Count > 0)
        {
            return state.Record(SetupStep.Server, Result(SetupStatus.Warning,
                $"{string.Join(" and ", notRunnable.Select(Path.GetFileName))} is not allowed to run.", report,
                $"Run: chmod +x {string.Join(' ', notRunnable.Select(p => $"\"{p}\""))}"));
        }
        return state.Record(SetupStep.Server, Result(SetupStatus.Ok,
            $"Server found in {server.ServerDir} (login port {report.Ports.Login}, world port {report.Ports.World}).", report));
    }

    /// <summary>A build installed with "make install" keeps its programs in bin and its confs in etc.</summary>
    private static string? FolderHint(ServerSettings server)
    {
        var bin = Path.Combine(server.ServerDir, "bin");
        if (File.Exists(Path.Combine(bin, Path.GetFileName(server.WorldBinaryPath))))
            return $"The programs are in {bin}: choose that folder, and keep the conf files next to them.";
        return null;
    }
}
