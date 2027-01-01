using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class RespawnSettingTests
{
    private static (TempDir Dir, LocalConfEditor Conf) Setup()
    {
        var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("server", "worldserver.conf.d"));
        return (dir, new LocalConfEditor(dir.Combine("server")));
    }

    [Fact]
    public void No_line_means_on()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        Assert.Equal(new RespawnSetting.State(true, null), new RespawnSetting(conf).Read());
    }

    [Fact]
    public void The_realm_conf_turns_it_on_and_the_local_conf_off_wins()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        const string realm = "[worldserver]\nRespawn.DynamicMode = 1\n";
        dir.Write("server/worldserver.conf.d/zz-1-wow-forever-realm.conf", realm);
        var setting = new RespawnSetting(conf);
        Assert.True(setting.Read().On);
        setting.Write(false);
        Assert.Equal(new RespawnSetting.State(false, null), setting.Read());
        Assert.Equal(realm, File.ReadAllText(dir.Combine("server", "worldserver.conf.d", "zz-1-wow-forever-realm.conf")));   // shipped file untouched
    }

    [Theory]
    [InlineData(false, "0")]
    [InlineData(true, "1")]
    public void Choices_are_written_as_Respawn_DynamicMode_and_read_back(bool on, string value)
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new RespawnSetting(conf);
        setting.Write(on);
        Assert.Contains($"Respawn.DynamicMode = {value}", File.ReadAllLines(conf.LocalConfPath).Select(l => l.Trim()));
        Assert.Equal(new RespawnSetting.State(on, null), setting.Read());
    }

    [Fact]
    public void Switching_keeps_one_line_and_the_launchers_comment()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new RespawnSetting(conf);
        setting.Write(false);
        setting.Write(true);
        setting.Write(false);
        var lines = File.ReadAllLines(conf.LocalConfPath);
        Assert.Single(lines, l => l.StartsWith("Respawn.DynamicMode", StringComparison.Ordinal));
        Assert.Single(lines, l => l.StartsWith("# Fast respawns: off", StringComparison.Ordinal));
        Assert.False(setting.Read().On);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("1", true)]
    [InlineData(" 0 ", false)]
    [InlineData("0", false)]
    [InlineData("yes", true)]
    public void Only_zero_is_off(string? value, bool on) => Assert.Equal(on, RespawnSetting.IsOn(value));

    [Fact]
    public void A_later_file_wins_and_is_turned_off_by_a_write()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n");
        dir.Write("server/worldserver.conf.d/zz-9-zlater.conf", "[worldserver]\nRespawn.DynamicMode = 0\n");
        var setting = new RespawnSetting(conf);
        Assert.Equal("zz-9-zlater.conf", Path.GetFileName(setting.Read().LaterFile));
        var result = setting.Write(true);
        Assert.Equal("zz-9-zlater.conf", Assert.Single(result.LaterOff));
        Assert.Equal(new RespawnSetting.State(true, null), setting.Read());
    }

    [Fact]
    public void The_realm_default_is_off_and_the_players_on_survives_a_new_realm_conf()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var realm = "server/worldserver.conf.d/zz-1-wow-forever-realm.conf";
        dir.Write(realm, "[worldserver]\nRespawn.DynamicMode = 0\n");
        var setting = new RespawnSetting(conf);
        Assert.False(setting.Read().On);   // the shipped default

        setting.Write(true);
        dir.Write(realm, "[worldserver]\n# a newer release\nRespawn.DynamicMode = 0\n");   // an update replaces the realm conf
        Assert.Equal(new RespawnSetting.State(true, null), setting.Read());   // the player's choice in zz-9-local.conf still wins
    }

    [Fact]
    public void The_switch_also_sets_the_low_level_speed_up_and_replaces_the_template_lines()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        // a zz-9-local.conf written from the old template, with the speed-up lines further down
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nClassic.Respawn.Level1to10Pct = 50\nClassic.Respawn.Level11to20Pct = 70\n"
            + "Classic.Respawn.Level21to30Pct = 85\nClassic.Respawn.Level31to60Pct = 100\n");
        var setting = new RespawnSetting(conf);

        setting.Write(false);
        var values = conf.Read(RespawnSetting.LevelKeys).Values;
        Assert.Equal(["100", "100", "100", "100"], values);
        foreach (var key in RespawnSetting.LevelKeys)
            Assert.Single(File.ReadAllLines(conf.LocalConfPath), l => l.TrimStart().StartsWith(key, StringComparison.Ordinal));

        setting.Write(true);
        Assert.Equal(["50", "70", "85", "100"], conf.Read(RespawnSetting.LevelKeys).Values);
        Assert.True(setting.Read().On);
    }
}
