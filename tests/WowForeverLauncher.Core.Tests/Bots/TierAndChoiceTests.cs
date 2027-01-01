using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class TierAndChoiceTests
{
    [Theory]
    [InlineData(0, "cpu")]
    [InlineData(3, "cpu")]
    [InlineData(4, "low")]
    [InlineData(8, "med")]
    [InlineData(12, "med")]
    [InlineData(24, "high")]
    public void Suggest_picks_the_biggest_tier_that_fits(int vramGb, string expected)
        => Assert.Equal(expected, AiTiers.Suggest(AiTiers.Defaults, vramGb));

    [Fact]
    public void Models_file_overrides_known_tiers_and_clamps_workers()
    {
        var tiers = AiTiers.WithOverrides([
            "# comment",
            "med = qwen3:8b | 5.2 | 10 | 40   # note",
            "nope = x | 1 | 1 | 1",
            "garbage",
        ]);
        var med = AiTiers.Find(tiers, "med")!;
        Assert.Equal(new AiTier("med", "qwen3:8b", 5.2, 10, 16), med);
        Assert.Equal(AiTiers.Defaults.Count, tiers.Count);
        Assert.Equal("llama3.2:1b", AiTiers.Find(tiers, "cpu")!.Model);
    }

    [Fact]
    public void Missing_models_file_gives_defaults()
    {
        using var dir = new TempDir();
        Assert.Equal(AiTiers.Defaults, AiTiers.Load(dir.Combine("nope.txt")));
    }

    [Fact]
    public void Choice_round_trips_and_ignores_bad_lines()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        Assert.False(AiChoiceStore.Exists(paths));
        AiChoiceStore.Save(paths, new AiChoice { On = true, Tier = "high", Model = "qwen2.5:14b", Workers = 4, Swearing = true });
        var back = AiChoiceStore.Load(paths);
        Assert.True(back.On);
        Assert.Equal("high", back.Tier);
        Assert.Equal("qwen2.5:14b", back.Model);
        Assert.Equal(4, back.Workers);
        Assert.True(back.Swearing);

        File.WriteAllText(paths.ChoiceFile, "tier=huge\nmodel=bad name!\nworkers=99\non=1\n");
        var bad = AiChoiceStore.Load(paths);
        Assert.Equal("low", bad.Tier);
        Assert.Equal("", bad.Model);
        Assert.Equal(16, bad.Workers);
        Assert.True(bad.On);
    }

    [Fact]
    public void Missing_choice_file_is_off_with_defaults()
    {
        using var dir = new TempDir();
        var choice = AiChoiceStore.Load(dir.BotPaths());
        Assert.False(choice.On);
        Assert.Equal(("low", 2), (choice.Tier, choice.Workers));
    }
}
