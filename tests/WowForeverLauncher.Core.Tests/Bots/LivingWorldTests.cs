using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class LivingWorldTests
{
    private static (TempDir Dir, LocalConfEditor Conf) Setup()
    {
        var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("server", "worldserver.conf.d"));
        return (dir, new LocalConfEditor(dir.Combine("server")));
    }

    private static string LivingPath(LocalConfEditor conf) => Path.Combine(Path.GetDirectoryName(conf.LocalConfPath)!, LivingWorldSetting.FileName);

    [Theory]
    [InlineData(0, LivingWorldFit.Unknown)]
    [InlineData(8, LivingWorldFit.TooSmall)]
    [InlineData(15, LivingWorldFit.TooSmall)]
    [InlineData(16, LivingWorldFit.Tight)]
    [InlineData(23, LivingWorldFit.Tight)]
    [InlineData(24, LivingWorldFit.Fine)]
    [InlineData(64, LivingWorldFit.Fine)]
    public void Fit_follows_the_memory(int ramGb, LivingWorldFit fit)
        => Assert.Equal(fit, LivingWorldSetting.Fit(ramGb));

    [Fact]
    public void The_file_sorts_after_the_realm_bot_file_and_before_the_players_own_file()
    {
        // the server reads worldserver.conf.d in name order and the last file wins
        var names = new List<string> { "zz-9-local.conf", "zz-forever-bots.conf", "zz-forever-lfg.conf", "zz-zzz-local.conf", LivingWorldSetting.FileName };
        names.Sort(StringComparer.Ordinal);
        Assert.Equal(["zz-9-local.conf", "zz-forever-bots.conf", "zz-forever-lfg.conf", LivingWorldSetting.FileName, "zz-zzz-local.conf"], names);
        names.Sort(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(3, names.IndexOf(LivingWorldSetting.FileName));
    }

    [Fact]
    public void Living_world_writes_its_numbers_and_the_continent_file_and_reads_back()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(conf.LocalConfPath)!, "zz-forever-bots.conf"),
            "[worldserver]\nPlayerbot.World.GlobalFill = 0\nPlayerbot.World.MaxBots = 220\n");
        var setting = new BotCountSetting(conf);

        setting.Write(BotCountSetting.Living);
        var state = setting.Read();
        Assert.Equal(BotCountSetting.Living, state.Preset);
        Assert.True(state.LivingFile);
        Assert.Equal(BotCountSetting.LivingValues, state.Numbers);
        Assert.Null(state.LaterFile);
        Assert.Contains("Bots.ActiveCap = 600", File.ReadAllText(conf.LocalConfPath));

        // the continent keys win over the realm file's GlobalFill = 0, which is left as it is
        var effective = conf.Read(LivingWorldSetting.Keys);
        Assert.Equal<string?>(LivingWorldSetting.Values, effective.Values);
        Assert.Contains("Playerbot.World.GlobalFill = 0", File.ReadAllText(Path.Combine(Path.GetDirectoryName(conf.LocalConfPath)!, "zz-forever-bots.conf")));
        Assert.StartsWith("[worldserver]\n", File.ReadAllText(LivingPath(conf)));

        // the window can be opened again without anything being adopted or turned off
        Assert.Empty(setting.Adopt());
        Assert.True(File.Exists(LivingPath(conf)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(BotCountSetting.Off)]
    public void Any_other_pick_removes_the_continent_file(int preset)
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new BotCountSetting(conf);
        setting.Write(BotCountSetting.Living);
        Assert.True(File.Exists(LivingPath(conf)));

        setting.Write(preset);
        Assert.False(File.Exists(LivingPath(conf)));
        var state = setting.Read();
        Assert.Equal(preset, state.Preset);
        Assert.False(state.LivingFile);
        Assert.Null(conf.Read(["Playerbot.World.FollowContinent"]).Values[0]);
    }

    [Fact]
    public void Own_numbers_with_the_file_still_show_the_file()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new BotCountSetting(conf);
        setting.Write(BotCountSetting.Living);
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nBots.Reserve = 3000\nBots.ActiveCap = 450\n");
        var state = setting.Read();
        Assert.Equal(BotCountSetting.Custom, state.Preset);
        Assert.True(state.LivingFile);
    }

    [Fact]
    public void The_same_numbers_without_the_file_are_own_numbers()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nBots.Reserve = 3000\nBots.ActiveCap = 600\nBots.PerZone = 50-70\nBots.InCity = 120\n");
        Assert.Equal(BotCountSetting.Custom, new BotCountSetting(conf).Read().Preset);
    }

    [Fact]
    public void Small_pcs_are_warned_about_living_world_and_switching_to_low_removes_the_file()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var count = new BotCountSetting(conf);
        var master = new BotSwitchSetting(conf);
        count.Write(BotCountSetting.Living);
        Assert.Equal(new BotCountWarning(BotCountSetting.LivingName, BotCountSetting.LivingName), count.TooMany(8, master));
        Assert.Null(count.TooMany(16, master));
        Assert.Null(count.TooMany(32, master));

        count.Write(0);
        Assert.False(File.Exists(LivingPath(conf)));
    }

    [Fact]
    public void Living_numbers_are_high_with_600_awake()
    {
        Assert.Equal(BotCountSetting.Values[2][0], BotCountSetting.LivingValues[0]);
        Assert.Equal("600", BotCountSetting.LivingValues[1]);
        Assert.Equal(BotCountSetting.Values[2][2], BotCountSetting.LivingValues[2]);
        Assert.Equal(BotCountSetting.Values[2][3], BotCountSetting.LivingValues[3]);
        Assert.Equal(BotCountSetting.LivingValues, BotCountSetting.NumbersOf(BotCountSetting.Living));
        Assert.Equal("Living world", BotCountSetting.Name(BotCountSetting.Living));
    }
}
