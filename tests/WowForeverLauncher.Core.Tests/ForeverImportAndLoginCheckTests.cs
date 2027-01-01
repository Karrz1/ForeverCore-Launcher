using WowForeverLauncher.Core.Game;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tests;

public sealed class ForeverImportAndLoginCheckTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("import").FullName;
    private string Launcher => Path.Combine(_dir, "launcher");
    private string Old => Path.Combine(_dir, "old");
    private string SettingsPath => Path.Combine(_dir, "config", "settings.json");

    public void Dispose() => Directory.Delete(_dir, true);

    public ForeverImportAndLoginCheckTests()
    {
        Directory.CreateDirectory(Launcher);
        Directory.CreateDirectory(Old);
    }

    private const string Servers = """
        { "servers": [
          { "name": "Example", "portal": "logon.example.com" },
          { "name": "Mine", "portal": "wow.mine.example", "publicKey": "aa596f0d0c061a8b30745988fd72c59e29ec367fb0f341f28e0f08d037bafc69", "regionGroup": 5, "loginPort": "1120", "worldPort": 8086 },
          { "name": "Mine", "portal": "duplicate.example" },
          { "name": "BadKey", "portal": "bad.example", "publicKey": "xyz", "regionGroup": 40 },
          { "portal": "noname.example" }
        ] }
        """;

    [Fact]
    public void ImportsServersChoiceGameFolderAndLanguageOnce()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        File.WriteAllText(Path.Combine(Launcher, "servers.json"), Servers);
        File.WriteAllText(Path.Combine(Old, "server.txt"), "BadKey\n");
        File.WriteAllText(Path.Combine(Old, "gamedir.txt"), game);
        File.WriteAllText(Path.Combine(Old, "lang.txt"), "es");

        Assert.Equal("2 server(s) from ForeverLauncher", ForeverImport.Run(SettingsPath, Launcher, Old));

        var s = LauncherSettings.Load(SettingsPath);
        Assert.Equal(["Mine", "BadKey"], s.Servers.Select(x => x.Name));
        var mine = s.Servers[0];
        Assert.Equal("wow.mine.example", mine.Portal);
        Assert.Equal("wow.mine.example", mine.Address);   // the portal is the address: no hosts line
        Assert.Equal("AA596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69", mine.PublicKey);
        Assert.Equal(5, mine.RegionGroup);
        Assert.Equal(1120, mine.LoginPort);
        Assert.Equal(8086, mine.WorldPort);
        Assert.Null(mine.Validate());
        Assert.False(mine.UsesBattleNetPortal);
        Assert.Equal(ServerEntry.DefaultPublicKey, s.Servers[1].PublicKey);
        Assert.Equal(8, s.Servers[1].RegionGroup);
        Assert.Equal("BadKey", s.SelectedServer);
        Assert.Equal(game, s.GameDir);
        Assert.Equal("en", s.Language);
        Assert.True(s.SetupDone);

        Assert.Null(ForeverImport.Run(SettingsPath, Launcher, Old));   // only once
    }

    [Fact]
    public void RussianStaysRussianAndAnUnknownChoiceSelectsTheFirstServer()
    {
        File.WriteAllText(Path.Combine(Launcher, "servers.json"), Servers);
        File.WriteAllText(Path.Combine(Old, "server.txt"), "Nobody");
        File.WriteAllText(Path.Combine(Old, "lang.txt"), "ru");
        Assert.NotNull(ForeverImport.Run(SettingsPath, Launcher, Old));
        var s = LauncherSettings.Load(SettingsPath);
        Assert.Equal("Mine", s.SelectedServer);
        Assert.Equal("ru", s.Language);
    }

    [Fact]
    public void TheListInTheOldFolderIsUsedWhenNoneIsBesideTheLauncher()
    {
        File.WriteAllText(Path.Combine(Old, "servers.json"), Servers);
        Assert.NotNull(ForeverImport.Run(SettingsPath, Launcher, Old));
    }

    [Fact]
    public void NothingIsImportedWithARepackOrWithoutUsableServers()
    {
        File.WriteAllText(Path.Combine(Launcher, "servers.json"), Servers);
        Directory.CreateDirectory(Path.Combine(Launcher, "repack"));
        Assert.Null(ForeverImport.Run(SettingsPath, Launcher, Old));
        Directory.Delete(Path.Combine(Launcher, "repack"));

        File.WriteAllText(Path.Combine(Launcher, "servers.json"), """{ "servers": [ { "name": "Example", "portal": "logon.example.com" } ] }""");
        Assert.Null(ForeverImport.Run(SettingsPath, Launcher, Old));
        File.WriteAllText(Path.Combine(Launcher, "servers.json"), "not json");
        Assert.Null(ForeverImport.Run(SettingsPath, Launcher, Old));
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void ABattleNetPortalStillNeedsTheBattleNetName()
    {
        Assert.Null(new ServerEntry().Validate());
        Assert.NotNull(new ServerEntry { Portal = "wow.mine.example" }.Validate());   // portal differs from the address
        Assert.Null(new ServerEntry { Address = "wow.mine.example", Portal = "wow.mine.example" }.Validate());
    }

    // ---- LoginCheck.UnresolvedLoginName ------------------------------------------------------------------------------------------

    [Fact]
    public void TheUnresolvedLoginNameComesFromTheNewestStartOnly()
    {
        var log = Path.Combine(_dir, "Bnet.log");
        Assert.Null(LoginCheck.UnresolvedLoginName(log));   // no log

        File.WriteAllText(log,
            "Using configuration file bnetserver.conf\nCould not resolve LoginREST.ExternalAddress old.actual.battle.net\n");
        Assert.Equal("old.actual.battle.net", LoginCheck.UnresolvedLoginName(log));

        File.AppendAllText(log, "Using configuration file bnetserver.conf\nLoginREST started\n");
        Assert.Null(LoginCheck.UnresolvedLoginName(log));

        File.AppendAllText(log, "Using configuration file bnetserver.conf\nCould not resolve LoginREST.LocalAddress trinity.actual.battle.net\n");
        Assert.Equal("trinity.actual.battle.net", LoginCheck.UnresolvedLoginName(log));
    }

    [Fact]
    public void ANameThatDoesNotLeadToTheServerIsReported()
    {
        // 192.0.2.0/24 is reserved for documentation: "localhost" never resolves to it
        var result = LoginCheck.Run("localhost", "192.0.2.1", 8081, 500);
        Assert.NotNull(result);
        Assert.Equal(LoginCheck.Dns, result.Key);
        Assert.Contains("localhost", result.Detail);
    }

    [Fact]
    public void ThroughTheRelayThePortalOnThisPcIsRight()
    {
        // a friend's server reached through the relay: the portal points at 127.0.0.1 on purpose, so no name warning; the friend's
        // address itself is what gets checked (192.0.2.1 never answers: the port result)
        var result = LoginCheck.Run("localhost", "192.0.2.1", 8081, 300, relayed: true);
        Assert.NotNull(result);
        Assert.Equal(LoginCheck.Port, result.Key);
        Assert.Contains("192.0.2.1", result.Detail);
    }

    [Fact]
    public void ThroughTheRelayAPortalElsewhereIsReported()
    {
        var result = LoginCheck.Run("192.0.2.7", "192.0.2.1", 8081, 300, relayed: true);
        Assert.NotNull(result);
        Assert.Equal(LoginCheck.Dns, result.Key);
        Assert.Contains("127.0.0.1", result.Detail);
    }
}
