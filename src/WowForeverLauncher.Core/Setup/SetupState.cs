using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Setup;

public enum SetupStep { Welcome, Game, Launch, Server, Certificates, Account, Done }

/// <summary>
/// The answers given so far, so the wizard can go back and forth without asking again. Nothing here is written to the player's
/// settings until <see cref="SetupEngine.Summary"/>.
/// </summary>
public sealed class SetupState
{
    public string Language { get; set; } = "en";

    public string GameDir { get; set; } = "";
    public GameFolder? Game { get; set; }
    /// <summary>The player chose the game folder (as opposed to the launcher finding it): it is then never replaced by an automatic find.</summary>
    public bool GamePicked { get; set; }

    public string LaunchCommand { get; set; } = "";
    public Dictionary<string, string> LaunchEnvironment { get; set; } = [];

    /// <summary>The player only joins friends' servers: no server folder, certificates or account here.</summary>
    public bool SkipServer { get; set; }
    public ServerSettings Server { get; set; } = new();

    public string Portal { get; set; } = CertificateGenerator.DefaultPortal;
    /// <summary>Where the portal name points in the hosts file; this PC for an own server.</summary>
    public string Address { get; set; } = "127.0.0.1";
    /// <summary>Folder of the certificate files; empty: see <see cref="EffectiveCertsDir"/>.</summary>
    public string CertsDir { get; set; } = "";

    /// <summary>The login name chosen in the account step (never the password).</summary>
    public string AccountEmail { get; set; } = "";

    public Dictionary<SetupStep, SetupResult> Results { get; } = [];

    public bool ServerWanted => !SkipServer && Server.IsConfigured;

    /// <summary>
    /// The folder the certificate step uses. When none was chosen: the certificate the install already has (in a package, its own
    /// certs folder beside the server folder, which the rest of the package uses; else the folder bnetserver.conf points at), so setup
    /// never makes a second certificate next to the one the realm and the game already work with, and a package whose bnetserver.conf
    /// an older setup pointed elsewhere is pointed back. "certs" in the server folder only when there is none yet.
    /// </summary>
    public string EffectiveCertsDir => CertsDir.Length > 0 ? CertsDir : ExistingCertsDir(Server) ?? Path.Combine(Server.ServerDir, "certs");

    /// <summary>The folder of a complete set of certificate files the server already has, or null.</summary>
    public static string? ExistingCertsDir(ServerSettings server)
    {
        if (server.ServerDir.Length == 0)
            return null;
        try
        {
            var serverDir = Path.GetFullPath(server.ServerDir);
            var candidates = new List<string>();
            // the package: <install>\certs, made by repack\make-certs.ps1 (an install folder holds repack\ beside server\)
            if (Path.GetDirectoryName(serverDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } root
                && Directory.Exists(Path.Combine(root, "repack")))
                candidates.Add(Path.Combine(root, "certs"));
            if (File.Exists(server.LoginConfPath) && ServerConfFile.Load(server.LoginConfPath).Get("CertificatesFile") is { Length: > 0 } chain)
                candidates.Add(Path.GetDirectoryName(Path.GetFullPath(chain, serverDir)) ?? "");
            candidates.Add(Path.Combine(serverDir, "certs"));
            return candidates.FirstOrDefault(dir => dir.Length > 0 && new CertificateFiles(dir).Exists);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Remembers what a step reported (and returns it).</summary>
    public T Record<T>(SetupStep step, T result) where T : SetupResult
    {
        Results[step] = result;
        return result;
    }
}
