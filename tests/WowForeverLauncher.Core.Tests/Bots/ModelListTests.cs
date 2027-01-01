using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class ModelListTests
{
    [Theory]
    [InlineData("llama3.2:1b", true)]
    [InlineData("gemma4:12b", true)]
    [InlineData("user/name:tag", true)]
    [InlineData("hf.co/user/repo:Q4_K_M", true)]
    [InlineData("a/b/c/d", false)]
    [InlineData("", false)]
    [InlineData("-bad", false)]
    [InlineData("has space", false)]
    [InlineData("name:", false)]
    public void ValidModel_accepts_ollama_names(string name, bool valid)
        => Assert.Equal(valid, AiTiers.ValidModel(name));

    [Fact]
    public void ValidModel_rejects_null_and_too_long_names()
    {
        Assert.False(AiTiers.ValidModel(null));
        Assert.False(AiTiers.ValidModel(new string('a', 81)));
        Assert.True(AiTiers.ValidModel(new string('a', 80)));
    }

    [Fact]
    public void High_tier_default_is_gemma()
    {
        var high = AiTiers.Find(AiTiers.Defaults, AiTiers.High)!;
        Assert.Equal(new AiTier(AiTiers.High, "gemma4:12b", 7.7, 16, 4), high);
        Assert.Contains("qwen2.5:14b", AiTiers.Before0136);
    }

    [Fact]
    public void Extras_come_from_models_file_without_duplicates_and_with_trimmed_notes()
    {
        var long40 = new string('x', 55);
        var extras = AiTiers.Extras([
            "# comment",
            "extra = qwen3:8b | 5.2 | 8 | 40 | Fast one | Быстрая",
            "extra = LFM3:1.7B | 1.7 | 4 | 2",
            "extra = qwen3:8b | 9 | 9 | 9",
            "extra = bad name | 1 | 1 | 1",
            $"extra = long:1b | 1 | 0 | 1 | {long40}",
            "med = x:1b | 1 | 1 | 1",
        ], AiTiers.Defaults);

        Assert.Equal(["qwen3:8b", "long:1b"], extras.Select(e => e.Model));
        var first = extras[0];
        Assert.Equal((AiTiers.ExtraKey, 5.2, 8, 16), (first.Key, first.Gb, first.MinVram, first.Workers));
        Assert.Equal(("Fast one", "Быстрая"), (first.Note, first.NoteRu));
        Assert.Equal(40, extras[1].Note.Length);
        Assert.Equal("", extras[1].NoteRu);
    }

    [Fact]
    public void Model_list_puts_the_tiers_model_first_then_smallest_first_then_models_on_this_pc()
    {
        var tiers = AiTiers.Defaults;
        var extras = new List<AiTier> { new(AiTiers.ExtraKey, "tiny:0.5b", 0.5, 0, 1) };
        var list = AiTiers.ModelList(tiers, extras, AiTiers.Medium, ["Zeta:1b", "mine:3b", "nomic-embed-text", "LLAMA3.1:8B", "alpha:1b"]);

        Assert.Equal(["llama3.1:8b", "tiny:0.5b", "llama3.2:1b", "lfm3:1.7b", "gemma4:12b", "alpha:1b", "mine:3b", "Zeta:1b"], list);
        Assert.Equal(["lfm3:1.7b", "tiny:0.5b", "llama3.2:1b", "llama3.1:8b", "gemma4:12b"], AiTiers.ModelList(tiers, extras, AiTiers.Low, null));
    }

    [Fact]
    public void Workers_come_from_the_models_entry_else_the_tier()
    {
        var tiers = AiTiers.Defaults;
        var extras = new List<AiTier> { new(AiTiers.ExtraKey, "tiny:0.5b", 0.5, 0, 7) };
        Assert.Equal(4, AiTiers.WorkersFor(tiers, extras, AiTiers.Low, "GEMMA4:12B"));
        Assert.Equal(7, AiTiers.WorkersFor(tiers, extras, AiTiers.Low, "tiny:0.5b"));
        Assert.Equal(2, AiTiers.WorkersFor(tiers, extras, AiTiers.Low, "typed:by-hand"));
        Assert.Equal(1, AiTiers.WorkersFor(tiers, extras, AiTiers.Cpu, "typed:by-hand"));
        Assert.Equal(2, AiTiers.WorkersFor(tiers, extras, "nope", "typed:by-hand"));
    }

    [Fact]
    public void Pulled_models_round_trip_and_clone_is_deep()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        var choice = new AiChoice { On = true, Model = "qwen3:8b", Pulled = ["qwen3:8b", "other:1b"] };
        AiChoiceStore.Save(paths, choice);
        File.AppendAllText(paths.ChoiceFile, "pulled=qwen3:8b,bad name,third:2b,QWEN3:8B\n");

        var back = AiChoiceStore.Load(paths);
        Assert.Equal(["qwen3:8b", "other:1b", "third:2b"], back.Pulled);

        var copy = choice.Clone();
        copy.Pulled.Add("x:1b");
        Assert.Equal(2, choice.Pulled.Count);
    }
}

public class BotStartupTests
{
    private static (TempDir Dir, BotStartupChecks Checks, LocalConfEditor Conf) Setup()
    {
        var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("server", "worldserver.conf.d"));
        var conf = new LocalConfEditor(dir.Combine("server"));
        return (dir, new BotStartupChecks(dir.BotPaths(), conf), conf);
    }

    [Fact]
    public void Launcher_start_migrates_the_old_numbers_and_gives_a_small_pc_low()
    {
        var (dir, checks, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nPlayerbot.World.MaxBots = 450\n");

        checks.OnLauncherStart(8);

        Assert.Equal(BotCountSetting.Values[2], new BotCountSetting(conf).Read().Numbers);
    }

    [Fact]
    public void Launcher_start_writes_low_when_a_small_pc_has_no_numbers_at_all()
    {
        var (dir, checks, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n");

        checks.OnLauncherStart(8);
        Assert.Equal(0, new BotCountSetting(conf).Read().Preset);
    }

    [Fact]
    public void Too_many_bots_are_asked_about_once_per_setting_and_yes_writes_low()
    {
        var (dir, checks, conf) = Setup();
        using var _ = dir;
        var count = new BotCountSetting(conf);
        count.Write(1);

        var warning = checks.DueWarning(8);
        Assert.Equal("Normal", warning?.Key);
        checks.MarkWarned(warning!);
        Assert.Null(checks.DueWarning(8));

        count.Write(2);
        Assert.Equal("High", checks.DueWarning(8)?.Key);

        checks.SwitchToLow();
        Assert.Equal(0, count.Read().Preset);
        Assert.Null(checks.DueWarning(8));
        Assert.Null(checks.DueWarning(32));
    }
}
