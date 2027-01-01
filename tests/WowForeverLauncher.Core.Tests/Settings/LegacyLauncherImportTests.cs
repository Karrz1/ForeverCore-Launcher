using WowForeverLauncher.Core.Tests.Bots;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Settings;

public sealed class LegacyLauncherImportTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Package => _dir.Combine("package");
    private string Config => Path.Combine(Package, "config");
    private string SettingsPath => _dir.Combine("new", "settings.json");
    private string JoinPath => _dir.Combine("new", "join-servers.json");
    private string AiHome => _dir.Combine("data", "ai-bots");

    private LegacyImportResult? Run(string? launcherDir = null) => LegacyLauncherImport.Run(SettingsPath, launcherDir ?? Package, AiHome, JoinPath);

    public LegacyLauncherImportTests()
    {
        Directory.CreateDirectory(Path.Combine(Package, "repack"));
        Directory.CreateDirectory(Config);
    }

    private const string Token = "0123456789abcdef0123";
    private const string Ca = "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789";

    private static string Servers => $$"""
        { "selected": "Pals", "servers": [
          { "name": "Pals", "address": "203.0.113.7", "portal": "pals.actual.battle.net", "publicKey": "aa596f0d0c061a8b30745988fd72c59e29ec367fb0f341f28e0f08d037bafc69", "regionGroup": 5, "loginPort": "1120", "worldPort": 8086, "ca": "{{Ca}}" },
          { "name": "Tunnelled", "address": "fox.trycloudflare.com", "portal": "fox.actual.battle.net", "tunnel": "fox-one-two", "token": "{{Token}}" },
          { "name": "BadTunnel", "address": "x", "portal": "bad.actual.battle.net", "tunnel": "fox", "token": "nope" },
          { "name": "BadPortal", "address": "x", "portal": "example.com" },
          { "name": "Pals", "address": "dup", "portal": "dup.actual.battle.net" },
          { "name": "This PC (own server)", "address": "1.2.3.4", "portal": "own.actual.battle.net" },
          { "address": "noname", "portal": "noname.actual.battle.net" }
        ] }
        """;

    [Fact]
    public void Takes_over_settings_servers_certificates_tunnels_and_the_chosen_server()
    {
        File.WriteAllText(Path.Combine(Config, "launcher-settings.txt"), "tray=0\ncheckupdate=0\nautostart=1\ntheme=ember\nlang=ru\nlook=ember\nunknown=1\n");
        File.WriteAllText(Path.Combine(Config, "launcher-servers.json"), Servers);

        var result = Run();

        Assert.Equal(2, result!.Servers);
        var settings = LauncherSettings.Load(SettingsPath);
        Assert.True(settings.SetupDone);
        Assert.False(settings.HideToTray);
        Assert.False(settings.CheckForUpdates);
        Assert.True(settings.AutoStartServer);
        Assert.Equal("slate", settings.Look);   // the old look is not taken over
        Assert.Equal("ru", settings.Language);
        Assert.Equal(["This PC (own server)", "Pals", "Tunnelled"], settings.Servers.Select(s => s.Name));
        Assert.Equal("Pals", settings.SelectedServer);
        var pals = settings.Servers[1];
        Assert.Equal(("203.0.113.7", "pals.actual.battle.net", 5, 1120, 8086), (pals.Address, pals.Portal, pals.RegionGroup, pals.LoginPort, pals.WorldPort));
        Assert.Equal("AA596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69", pals.PublicKey);

        var store = JoinedServerStore.Load(JoinPath);
        Assert.Equal(Ca[..32].ToLowerInvariant(), store.Get("Pals")!.CaHash);
        Assert.False(store.Get("Pals")!.IsTunnel);
        Assert.Equal(("fox-one-two", Token), (store.Get("Tunnelled")!.Tunnel, store.Get("Tunnelled")!.Token));
        Assert.Null(store.Get("BadTunnel"));
    }

    [Fact]
    public void Takes_over_a_server_list_exactly_as_the_old_launcher_wrote_it_and_notes_what_it_left_out()
    {
        // the old launcher's SaveServers (JavaScriptSerializer): one line, numbers as numbers, the full CA hash, no tunnel fields
        File.WriteAllText(Path.Combine(Config, "launcher-servers.json"),
            "{\"selected\":\"Mate\",\"servers\":[{\"name\":\"Mate\",\"address\":\"192.168.1.20\",\"portal\":\"mate.actual.battle.net\","
            + "\"publicKey\":\"02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69\",\"regionGroup\":8,\"loginPort\":1119,\"worldPort\":8085,"
            + $"\"ca\":\"{Ca}\"}},{{\"name\":\"Odd\",\"address\":\"10.0.0.2\",\"portal\":\"EU\"}}]}}");

        Assert.Equal(1, Run()!.Servers);

        var settings = LauncherSettings.Load(SettingsPath);
        Assert.Equal(["This PC (own server)", "Mate"], settings.Servers.Select(s => s.Name));
        Assert.Equal("Mate", settings.SelectedServer);
        Assert.Equal(Ca[..32].ToLowerInvariant(), JoinedServerStore.Load(JoinPath).Get("Mate")!.CaHash);
        var report = File.ReadAllText(Path.Combine(Path.GetDirectoryName(SettingsPath)!, LegacyLauncherImport.ReportName));
        Assert.Contains("server \"Mate\": 192.168.1.20, mate.actual.battle.net", report);
        Assert.Contains("left out \"Odd\": The portal name must end in .actual.battle.net.", report);
    }

    [Fact]
    public void Takes_over_the_players_own_server_the_game_folder_and_the_ai_bots_files()
    {
        var game = Directory.CreateDirectory(_dir.Combine("wow")).FullName;
        File.WriteAllText(Path.Combine(Config, "server.json"), """{ "host": "localhost", "portal": "mine.actual.battle.net", "regionGroup": 6, "loginPort": 1130, "worldPort": 8095 }""");
        File.WriteAllText(Path.Combine(Config, "client.txt"), game + "\npicked\n");
        File.WriteAllText(Path.Combine(Config, "ai-bots.txt"), "on=1\ntier=low\n");
        File.WriteAllText(Path.Combine(Config, "bot-chat.txt"), "managed=1\n");
        File.WriteAllText(Path.Combine(Config, "launcher-settings.txt"), "ramwarned=bots.many\n");

        Assert.NotNull(Run());

        var own = LauncherSettings.Load(SettingsPath).Servers[0];
        Assert.Equal(("localhost", "mine.actual.battle.net", 6, 1130, 8095), (own.Address, own.Portal, own.RegionGroup, own.LoginPort, own.WorldPort));
        var saved = SavedClient.Load(Path.GetDirectoryName(SettingsPath)!);
        Assert.Equal(new SavedClient(game, true), saved);
        Assert.Equal("on=1\ntier=low\n", File.ReadAllText(Path.Combine(AiHome, "ai-bots.txt")).Replace("\r\n", "\n"));
        Assert.Equal("bots.many", File.ReadAllText(Path.Combine(AiHome, "bots-warned.txt")).Trim());
        Assert.Equal("managed=1", File.ReadAllText(Path.Combine(AiHome, "bot-chat.txt")).Trim());
    }

    [Fact]
    public void An_own_server_the_launcher_would_refuse_keeps_the_defaults()
    {
        File.WriteAllText(Path.Combine(Config, "server.json"), """{ "portal": "example.com", "regionGroup": 9 }""");
        File.WriteAllText(Path.Combine(Config, "launcher-settings.txt"), "tray=1\n");

        Run();

        var own = LauncherSettings.Load(SettingsPath).Servers[0];
        Assert.Equal(new ServerEntry().Portal, own.Portal);
        Assert.Equal(8, own.RegionGroup);
    }

    [Fact]
    public void Is_done_once_and_changes_nothing_in_the_old_folder()
    {
        File.WriteAllText(Path.Combine(Config, "launcher-settings.txt"), "lang=ru\n");
        Assert.NotNull(Run());
        File.WriteAllText(Path.Combine(Config, "launcher-settings.txt"), "lang=en\n");

        Assert.Null(Run());
        Assert.Equal("ru", LauncherSettings.Load(SettingsPath).Language);
        Assert.Equal("lang=en\n", File.ReadAllText(Path.Combine(Config, "launcher-settings.txt")));
    }

    [Fact]
    public void Does_nothing_without_a_package_config_folder_or_files_in_it()
    {
        Assert.Null(Run());   // an empty config folder
        Assert.False(File.Exists(SettingsPath));

        var alone = Directory.CreateDirectory(_dir.Combine("alone")).FullName;
        Directory.CreateDirectory(Path.Combine(alone, "config"));
        File.WriteAllText(Path.Combine(alone, "config", "launcher-settings.txt"), "lang=ru\n");
        Assert.Null(Run(alone));   // no repack folder: the launcher alone has no old setup
    }

    [Fact]
    public void Finds_the_config_folder_from_the_repack_folder_too()
    {
        File.WriteAllText(Path.Combine(Config, "launcher-settings.txt"), "lang=ru\n");

        Assert.NotNull(Run(Path.Combine(Package, "repack")));
        Assert.Equal("ru", LauncherSettings.Load(SettingsPath).Language);
    }
}
