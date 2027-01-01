using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Setup;

/// <summary>Everything the setup steps touch outside their own logic; tests hand in fakes and temporary folders.</summary>
public sealed record SetupServices
{
    /// <summary>The launcher's config folder: where the saved game folder (client.txt) lives; the <see cref="Finder"/> uses the same one.</summary>
    public required string ConfigDir { get; init; }
    public required BuildCatalog Catalog { get; init; }
    public required GameDirectoryFinder Finder { get; init; }
    public required ICertificateTrust Trust { get; init; }
    public required IHostsFile Hosts { get; init; }
    public required IConfEditor Conf { get; init; }
    public required Func<ServerSettings, IServerController> Controllers { get; init; }

    /// <summary>Where <see cref="SetupEngine.Summary"/> writes the launcher settings.</summary>
    public required string SettingsPath { get; init; }
    public required string ServerSettingsPath { get; init; }
    public required string HostingStatePath { get; init; }

    /// <summary>The PATH to look launch programs up in; null: this process's own.</summary>
    public string? PathVariable { get; init; }
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;

    public TimeSpan GameSearchBudget { get; init; } = GameDirectoryFinder.DefaultSearchBudget;
    /// <summary>How long the account step waits for a loading world server to listen.</summary>
    public TimeSpan WorldReadyTimeout { get; init; } = TimeSpan.FromMinutes(2);
    /// <summary>How long the account step waits for the server's answer to the command.</summary>
    public TimeSpan ConsoleAnswerTimeout { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The game accounts of the server's login database, for the GM rights.</summary>
    public IAuthAccounts Accounts { get; init; } = new MysqlAuthAccounts();

    /// <summary>The real thing: the launcher's own folders, this platform's certificate store and hosts file.</summary>
    /// <param name="settings">Supplies the game folder the player already named, searched first.</param>
    /// <param name="extraRoots">More folders to search for the game (the App fills them from the launch command in use).</param>
    public static SetupServices CreateDefault(LauncherSettings settings, IEnumerable<string>? extraRoots = null)
    {
        var settingsPath = LauncherSettings.DefaultPath;
        var configDir = Path.GetDirectoryName(settingsPath)!;
        var catalog = BuildCatalog.ForLauncher(configDir);
        var userDirs = settings.GameDir.Length > 0 ? new[] { settings.GameDir } : [];
        return new SetupServices
        {
            ConfigDir = configDir,
            Catalog = catalog,
            Finder = new GameDirectoryFinder(catalog, IClientLocator.Create(userDirs, extraRoots), configDir, userDirs),
            Trust = CertificateTrustFactory.CreateDefault(),
            Hosts = HostsFileFactory.Create(),
            Conf = new SimpleConfEditor(),
            Controllers = s => ServerControllers.Create(s),
            SettingsPath = settingsPath,
            ServerSettingsPath = ServerSettings.DefaultPath,
            HostingStatePath = HostingState.DefaultPath(settingsPath),
        };
    }
}
