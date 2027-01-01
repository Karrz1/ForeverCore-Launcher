using System.Text.Json;
using System.Text.Json.Serialization;

namespace WowForeverLauncher.Core.Settings;

public sealed class ServerEntry
{
    public string Name { get; set; } = "This PC (own server)";
    public string Address { get; set; } = "127.0.0.1";
    /// <summary>Login host the client connects to; must end in .actual.battle.net and match the server certificate.</summary>
    public string Portal { get; set; } = "trinity.actual.battle.net";
    /// <summary>Ed25519 public key of the server, 64 hex characters.</summary>
    public string PublicKey { get; set; } = DefaultPublicKey;
    public int RegionGroup { get; set; } = DefaultRegionGroup;
    public int LoginPort { get; set; } = 1119;
    public int RestPort { get; set; } = 8081;
    public int WorldPort { get; set; } = 8085;

    /// <summary>The region group every server we ship signs with (Network.EnterEncryptedModeRegionGroup = 8 since 0.1.41).</summary>
    public const int DefaultRegionGroup = 8;

    public const string DefaultPublicKey = "02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69";

    [JsonIgnore]
    public bool IsLocal => Address is "127.0.0.1" or "localhost";

    /// <summary>The portal is a *.actual.battle.net name: the hosts line, the certificate rules and the login self-test apply. Servers moved over from ForeverLauncher may have another.</summary>
    [JsonIgnore]
    public bool UsesBattleNetPortal =>
        System.Text.RegularExpressions.Regex.IsMatch(Portal, @"^[a-z0-9.-]+\.actual\.battle\.net$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A portal that is not a battle.net name but equals the address: written into the game's config as it is, no hosts line.</summary>
    [JsonIgnore]
    public bool IsImportedPortal =>
        !UsesBattleNetPortal && string.Equals(Portal, Address, StringComparison.OrdinalIgnoreCase)
        && System.Text.RegularExpressions.Regex.IsMatch(Portal, @"^[A-Za-z0-9.-]+$");

    /// <summary>Null when valid, else a message for the player.</summary>
    public string? Validate()
    {
        // a server moved over from ForeverLauncher keeps its own portal name, which is also its address (ForeverImport)
        if (!UsesBattleNetPortal && !IsImportedPortal)
            return "The portal name must end in .actual.battle.net.";
        if (!System.Text.RegularExpressions.Regex.IsMatch(PublicKey, "^[0-9A-Fa-f]{64}$"))
            return "The public key must be 64 hex characters.";
        if (RegionGroup is < 2 or > 12 or 9)
            return "The region group must be 2-12 (not 9).";
        return null;
    }

    public byte[] PublicKeyBytes() => Convert.FromHexString(PublicKey);
}

public sealed class LauncherSettings
{
    public string GameDir { get; set; } = "";
    /// <summary>Command that starts the game, see <see cref="WowForeverLauncher.Core.Game.LaunchTemplate"/>. Empty: run the executable directly.</summary>
    public string LaunchCommand { get; set; } = "";
    /// <summary>Extra environment variables for the launch command; values may use the same placeholders.</summary>
    public Dictionary<string, string> LaunchEnvironment { get; set; } = new();
    /// <summary>Name of the game's own process when it differs from the executable's name.</summary>
    public string GameProcessName { get; set; } = "";
    public List<ServerEntry> Servers { get; set; } = [new ServerEntry()];
    /// <summary>True once the first-run wizard has finished (or the player skipped it).</summary>
    public bool SetupDone { get; set; }
    public string SelectedServer { get; set; } = "This PC (own server)";
    /// <summary>UI language: "en", "ru", "fr", "es", "zh", "zh-TW" or "ko" (Localizer.Languages). Null until the player picks one; the launcher then guesses it from the system language.</summary>
    public string? Language { get; set; }
    /// <summary>
    /// The look of the UI: "slate" (Universal, the default) or "nightelf" (Allure). Kept under its own name in the file: up to 0.1.39 every
    /// settings file held "Look": "nightelf", the default of the old violet look, which nobody chose as Allure, so that value is not taken
    /// over and an update opens Universal like a new install (27 Nov 2026). Older values ("ember", the retired Horde look) open Universal.
    /// </summary>
    [JsonPropertyName("LookChoice")]
    public string Look { get; set; } = "slate";
    /// <summary>The Home scene, rain and pulsing lights move. Null until the player picks: then <see cref="Motion.IsStill"/> decides from
    /// the PC (still on slow PCs).</summary>
    public bool? MovingBackground { get; set; }
    /// <summary>Hide the main window in the system tray while the game runs (the original's "tray" setting). Off by default where no tray is guaranteed (Linux, macOS).</summary>
    public bool HideToTray { get; set; } = OperatingSystem.IsWindows();
    /// <summary>Read the news and look for a newer package when the launcher starts (the original's "checkupdate" setting).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Start the launcher's own server when the launcher opens (the original's "autostart" setting).</summary>
    public bool AutoStartServer { get; set; }

    /// <summary>The Stop buttons stop the repack's own MySQL too, after the servers (the check box of the MySQL window).</summary>
    public bool StopMySqlWithServer { get; set; }

    /// <summary>The package version (version.json) the launcher saw when it last opened: a different one means an update ran since.</summary>
    public string LastPackageVersion { get; set; } = "";

    /// <summary>The old Visual C++ runtime version the launcher already offered to replace, so the question comes once per version.</summary>
    public string RuntimeAsked { get; set; } = "";

    /// <summary>
    /// The player's own server folder, kept while the TortoiseBots beta's server folder is in use, so "Back to Forever bots" knows where to go
    /// (<see cref="WowForeverLauncher.Core.Bots.TortoiseBeta"/>). Empty when the beta was never switched to.
    /// </summary>
    public string MainServerDir { get; set; } = "";

    /// <summary>
    /// Which bots the player picked: <see cref="BotFlavor.Forever"/> (our bots, in the player's own package) or <see cref="BotFlavor.Tortoise"/>
    /// (the TortoiseBots beta package beside it). <see cref="BotFlavor.Unasked"/> until the first start asked, or for an install made before the
    /// choice existed (those players have our bots and are not asked again; the Settings tab button still switches).
    /// </summary>
    public BotFlavor Bots { get; set; } = BotFlavor.Unasked;

    /// <summary>The realm card on Home shows its details (realm choice, Start, Login and World); false folds it to its title row.</summary>
    public bool RealmExpanded { get; set; } = true;

    [JsonIgnore]
    public ServerEntry Current => Servers.FirstOrDefault(s => s.Name == SelectedServer) ?? Servers[0];

    /// <summary>Names a folder that replaces the launcher's settings folder (the UI tests set it).</summary>
    public const string ConfigDirVariable = "FOREVER_LAUNCHER_CONFIG_DIR";

    public static string DefaultPath
    {
        get
        {
            // a folder of its own for the settings (the UI tests, a portable copy): never the player's real settings
            if (Environment.GetEnvironmentVariable(ConfigDirVariable) is { Length: > 0 } own)
                return Path.Combine(own, "settings.json");
            var root = OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
                    ? xdg
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            return Path.Combine(root, "forever-launcher", "settings.json");
        }
    }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static LauncherSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), Options) is { Servers.Count: > 0 } s)
                return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new LauncherSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}

/// <summary>The bots a player's server runs: picked at the first start, changed later with the bots button of the Settings tab.</summary>
public enum BotFlavor
{
    /// <summary>Not asked yet (or an install from before the choice): our bots.</summary>
    Unasked = 0,
    /// <summary>Forever bots: our own bots, in the player's package.</summary>
    Forever = 1,
    /// <summary>The TortoiseBots beta, made by the TortoiseBots team: its own package beside the player's.</summary>
    Tortoise = 2,
}
