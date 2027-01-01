using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class SettingsTests
{
    private static (TempDir Dir, LocalConfEditor Conf) Setup()
    {
        var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("server", "worldserver.conf.d"));
        return (dir, new LocalConfEditor(dir.Combine("server")));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(8, 0)]
    [InlineData(15, 0)]
    [InlineData(16, 1)]
    [InlineData(29, 1)]
    [InlineData(30, 2)]
    [InlineData(64, 2)]
    public void Recommended_follows_the_memory(int ramGb, int preset)
        => Assert.Equal(preset, BotCountSetting.Recommended(ramGb));

    [Fact]
    public void Bot_count_presets_round_trip()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new BotCountSetting(conf);
        Assert.Equal(BotCountSetting.NoLines, setting.Read().Preset);

        for (var preset = 0; preset < 3; preset++)
        {
            setting.Write(preset);
            var state = setting.Read();
            Assert.Equal(preset, state.Preset);
            Assert.Equal(BotCountSetting.Values[preset], state.Numbers);
        }

        setting.Write(BotCountSetting.Off);
        Assert.Equal(BotCountSetting.Off, setting.Read().Preset);
        Assert.DoesNotContain("Bots.Reserve", File.ReadAllText(conf.LocalConfPath));

        setting.Write(1);
        Assert.DoesNotContain("Bots.Size", File.ReadAllText(conf.LocalConfPath));
    }

    [Fact]
    public void Own_numbers_are_reported_as_custom()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nBots.Reserve = 600\nBots.ActiveCap = 99\n");
        var state = new BotCountSetting(conf).Read();
        Assert.Equal(BotCountSetting.Custom, state.Preset);
        Assert.Equal("99", state.Numbers[1]);
        Assert.Equal("up to 99 awake, 30-45 per zone, 80 in a city", BotCountSetting.Describe(state.Numbers));
    }

    [Fact]
    public void Pick_for_pc_writes_low_once_on_a_small_pc_with_a_conf_file_and_no_bot_lines()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new BotCountSetting(conf);
        Assert.False(setting.PickForPc(8)); // no conf file yet

        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nSomething = 1\n");
        Assert.False(setting.PickForPc(32)); // big PC
        Assert.False(setting.PickForPc(0));  // unknown
        Assert.True(setting.PickForPc(8));
        Assert.Equal(0, setting.Read().Preset);
        Assert.False(setting.PickForPc(8)); // already set
    }

    [Fact]
    public void Pick_for_pc_leaves_old_style_numbers_alone()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nPlayerbot.World.MaxBots = 250\n");
        Assert.False(new BotCountSetting(conf).PickForPc(8));
    }

    [Fact]
    public void Too_many_warns_only_on_small_pcs_with_bots_on_and_a_big_setting()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var count = new BotCountSetting(conf);
        var master = new BotSwitchSetting(conf);

        Assert.Equal(new BotCountWarning("default", "Normal (the server's default)"), count.TooMany(8, master));
        Assert.Null(count.TooMany(32, master));

        count.Write(1);
        Assert.Equal(new BotCountWarning("Normal", "Normal"), count.TooMany(8, master));
        count.Write(2);
        Assert.Equal("High", count.TooMany(8, master)!.Key);
        count.Write(0);
        Assert.Null(count.TooMany(8, master));
        count.Write(BotCountSetting.Off);
        Assert.Null(count.TooMany(8, master));

        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nBots.ActiveCap = 400\nBots.Reserve = 1\n");
        Assert.Equal("own400", count.TooMany(8, master)!.Key);
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nBots.ActiveCap = 100\n");
        Assert.Null(count.TooMany(8, master));

        count.Write(1);
        master.Write(false);
        Assert.Null(count.TooMany(8, master));
    }

    [Fact]
    public void Old_numbers_migrate_to_the_nearest_preset()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new BotCountSetting(conf);
        Assert.Equal(-1, setting.MigrateOld());

        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nPlayerbot.World.MaxBots = 430\n");
        Assert.Equal(2, setting.MigrateOld());
        Assert.Equal(2, setting.Read().Preset);
        Assert.DoesNotContain("Playerbot.World.MaxBots", File.ReadAllText(conf.LocalConfPath));
        Assert.Equal(-1, setting.MigrateOld()); // Bots.* lines exist now
    }

    [Fact]
    public void Master_switch_off_writes_the_plain_server_block_and_on_gives_the_players_lines_back()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nAuctionHouseBot.Seller.Enabled = 1\nRoadGraph.Enable = 1\n");
        var master = new BotSwitchSetting(conf);
        Assert.True(master.IsOn);

        master.Write(false);
        Assert.False(master.IsOn);
        var off = conf.Read(BotSwitchSetting.OffKeys).Values;
        Assert.Equal(new string?[] { "0", "0", "0", "0.0", "0", "0" }, off);
        Assert.Contains("yours before: AuctionHouseBot.Seller.Enabled = 1; RoadGraph.Enable = 1", File.ReadAllText(conf.LocalConfPath));

        master.Write(true);
        Assert.True(master.IsOn);
        var lines = File.ReadAllLines(conf.LocalConfPath);
        Assert.Contains("AuctionHouseBot.Seller.Enabled = 1", lines);
        Assert.Contains("RoadGraph.Enable = 1", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith(BotSwitchSetting.OffMark));
        Assert.DoesNotContain("AuctionHouseBot.Buyer.Enabled", File.ReadAllText(conf.LocalConfPath));
    }

    [Theory]
    [InlineData("0", true)] [InlineData("no", true)] [InlineData("\"Off\"", true)] [InlineData("false", true)]
    [InlineData("1", false)] [InlineData("yes", false)] [InlineData(null, false)]
    public void Master_off_values(string? value, bool off) => Assert.Equal(off, BotSwitchSetting.IsOffValue(value));

    [Fact]
    public void Realm_type_round_trip_and_legacy_values()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new RealmTypeSetting(conf);
        Assert.Equal(new RealmTypeSetting.State(0, 0, null), setting.Read()); // nothing set: Normal

        setting.Write(3);
        Assert.Equal(new RealmTypeSetting.State(3, 8, null), setting.Read());

        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nGameType = 4\n");
        Assert.Equal(0, setting.Read().Index);
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nGameType = 3\n");
        Assert.Equal(new RealmTypeSetting.State(RealmTypeSetting.Unknown, 3, null), setting.Read());
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nGameType = abc\n");
        Assert.Equal(RealmTypeSetting.Unknown, setting.Read().Index);
    }

    [Fact]
    public void Realm_type_adopts_a_later_files_value()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n");
        dir.Write("server/worldserver.conf.d/zz-9-zlater.conf", "[worldserver]\nGameType = 16\n");
        var setting = new RealmTypeSetting(conf);
        Assert.Equal("zz-9-zlater.conf", Assert.Single(setting.Adopt()));
        Assert.Equal(4, setting.Read().Index);
        Assert.Null(setting.Read().LaterFile);
        Assert.True(RealmTypeSetting.OneFaction(4));
        Assert.False(RealmTypeSetting.OneFaction(0));
    }

    [Fact]
    public void Bot_count_adopts_a_later_files_numbers()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n");
        dir.Write("server/worldserver.conf.d/zz-9-zlater.conf", "[worldserver]\nBots.Reserve = 3000\nBots.ActiveCap = 500\nBots.PerZone = 50-70\nBots.InCity = 120\n");
        var setting = new BotCountSetting(conf);
        Assert.Single(setting.Adopt());
        var state = setting.Read();
        Assert.Equal(2, state.Preset);
        Assert.Null(state.LaterFile);
    }
}
