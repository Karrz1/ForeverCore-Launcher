using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class DayCycleSettingTests
{
    private static (TempDir Dir, LocalConfEditor Conf) Setup()
    {
        var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("server", "worldserver.conf.d"));
        return (dir, new LocalConfEditor(dir.Combine("server")));
    }

    [Fact]
    public void No_line_means_normal_speed()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        Assert.Equal(new DayCycleSetting.State(0, 1, null), new DayCycleSetting(conf).Read());
    }

    [Theory]
    [InlineData(0, 1, "24")]
    [InlineData(1, 2, "12")]
    [InlineData(2, 3, "8")]
    [InlineData(3, 5, "4.8")]
    [InlineData(4, 10, "2.4")]
    public void Choices_are_written_as_Forever_DayCycle_Speed_and_read_back(int index, int speed, string hours)
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new DayCycleSetting(conf);
        setting.Write(index);
        Assert.Contains($"Forever.DayCycle.Speed = {speed}", File.ReadAllLines(conf.LocalConfPath).Select(l => l.Trim()));
        Assert.Equal(new DayCycleSetting.State(index, speed, null), setting.Read());
        Assert.Equal(hours, DayCycleSetting.Hours(index));
    }

    [Fact]
    public void Changing_the_choice_keeps_one_line_and_the_launchers_comment()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new DayCycleSetting(conf);
        setting.Write(2);
        setting.Write(1);
        var lines = File.ReadAllLines(conf.LocalConfPath);
        Assert.Single(lines, l => l.StartsWith("Forever.DayCycle.Speed", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("# Day and night speed: 2x", StringComparison.Ordinal));
        Assert.Equal(1, setting.Read().Index);
    }

    [Fact]
    public void A_speed_the_launcher_does_not_offer_is_unknown_and_a_word_is_zero()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var setting = new DayCycleSetting(conf);
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nForever.DayCycle.Speed = 6\n");
        Assert.Equal(new DayCycleSetting.State(DayCycleSetting.Unknown, 6, null), setting.Read());
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nForever.DayCycle.Speed = fast\n");
        Assert.Equal(new DayCycleSetting.State(DayCycleSetting.Unknown, 0, null), setting.Read());
    }

    [Fact]
    public void A_later_file_wins_and_is_turned_off_by_a_write()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n");
        dir.Write("server/worldserver.conf.d/zz-9-zlater.conf", "[worldserver]\nForever.DayCycle.Speed = 3\n");
        var setting = new DayCycleSetting(conf);
        Assert.Equal("zz-9-zlater.conf", Path.GetFileName(setting.Read().LaterFile));
        var result = setting.Write(1);
        Assert.Equal("zz-9-zlater.conf", Assert.Single(result.LaterOff));
        Assert.Equal(new DayCycleSetting.State(1, 2, null), setting.Read());
    }
}
