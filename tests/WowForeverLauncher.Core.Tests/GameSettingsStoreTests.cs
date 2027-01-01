using WowForeverLauncher.Core.Config;
using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Tests;

public sealed class GameSettingsStoreTests : IDisposable
{
    private readonly string _server = Directory.CreateTempSubdirectory("gamesettings").FullName;
    private readonly GameSettingsStore _store;

    public GameSettingsStoreTests() => _store = new GameSettingsStore(new ConfFile(new ServerLayout(_server)));

    public void Dispose() => Directory.Delete(_server, true);

    private string Local => Path.Combine(_server, "worldserver.conf.d", "zz-9-local.conf");

    private void Put(string relative, string text)
    {
        var path = Path.Combine(_server, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static GameSettingsEdit Unchanged(GameSettingsState s) => new(s.RateTexts, s.SkillPreset, s.MailInstant);

    private static GameSettingsEdit With(GameSettingsState s, string rateLabelKey, string text)
    {
        var texts = s.RateTexts.ToList();
        texts[GameSettingsStore.Rates.ToList().FindIndex(r => r.LabelKey == rateLabelKey)] = text;
        return new GameSettingsEdit(texts, s.SkillPreset, s.MailInstant);
    }

    [Theory]
    [InlineData("1", 0f, true, 1f)]
    [InlineData("2,5", 0f, true, 2.5f)]
    [InlineData(" 0.5 ", 0f, true, 0.5f)]
    [InlineData("100", 0f, true, 100f)]
    [InlineData("100.5", 0f, false, 0f)]
    [InlineData("-1", 0f, false, 0f)]
    [InlineData("0", 0.01f, false, 0f)]
    [InlineData("abc", 0f, false, 0f)]
    [InlineData("", 0f, false, 0f)]
    [InlineData(null, 0f, false, 0f)]
    public void TryParseRate(string? text, float min, bool ok, float expected)
    {
        Assert.Equal(ok, GameSettingsStore.TryParseRate(text, min, out var value));
        if (ok)
            Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(1f, "1")]
    [InlineData(2.5f, "2.5")]
    [InlineData(0.01f, "0.01")]
    [InlineData(1.234f, "1.23")]
    [InlineData(10f, "10")]
    public void Format(float value, string expected) => Assert.Equal(expected, GameSettingsStore.Format(value));

    [Fact]
    public void RatesKeepTheOriginalColumns()
    {
        Assert.Equal(6, GameSettingsStore.Left.Count);
        Assert.Equal(4, GameSettingsStore.Right.Count);
        Assert.Equal(10, GameSettingsStore.Rates.Count);
        Assert.Equal(0.01f, GameSettingsStore.Rates.Single(r => r.LabelKey == "game.auctiontime").Min);
        Assert.Equal(8, GameSettingsStore.Rates.Single(r => r.LabelKey == "game.drops").Keys.Length);
    }

    [Fact]
    public void AllKeysCoverRatesSkillsAndMail()
    {
        Assert.Equal(19 + 4 + 1, GameSettingsStore.AllKeys.Count);
        Assert.Contains("Rate.XP.Kill", GameSettingsStore.AllKeys);
        Assert.Contains("SkillChance.Grey", GameSettingsStore.AllKeys);
        Assert.Equal("MailDeliveryDelay", GameSettingsStore.AllKeys[^1]);
        Assert.Equal(GameSettingsStore.AllKeys.Count, GameSettingsStore.AllKeys.Distinct().Count());
    }

    [Fact]
    public void LoadDefaultsWhenNothingIsSet()
    {
        var state = _store.Load();
        Assert.All(state.RateTexts, t => Assert.Equal("1", t));
        Assert.Equal(0, state.SkillPreset);
        Assert.False(state.MailInstant);
        Assert.Null(state.OverriddenBy);
    }

    [Fact]
    public void LoadReadsValuesMixedRatesAndPresets()
    {
        Put("worldserver.conf", "[worldserver]\nRate.XP.Kill = 3\nRate.XP.Quest = 3\nRate.XP.Explore = 2\nRate.Drop.Money = \"2,5\"\nRate.Auction.Time = 0.5\n"
            + "SkillChance.Orange = 100\nSkillChance.Yellow = 100\nSkillChance.Green = 100\nSkillChance.Grey = 25\nMailDeliveryDelay = 0\n");
        var state = _store.Load();
        var rates = GameSettingsStore.Rates.ToList();
        Assert.Equal("", state.RateTexts[rates.FindIndex(r => r.LabelKey == "game.xp")]);
        Assert.Equal("2.5", state.RateTexts[rates.FindIndex(r => r.LabelKey == "game.gold")]);
        Assert.Equal("0.5", state.RateTexts[rates.FindIndex(r => r.LabelKey == "game.auctiontime")]);
        Assert.Equal(2, state.SkillPreset);
        Assert.True(state.MailInstant);
    }

    [Fact]
    public void LoadFlagsCustomSkillChances()
    {
        Put("worldserver.conf", "[worldserver]\nSkillChance.Orange = 90\n");
        var state = _store.Load();
        Assert.Equal(-1, state.SkillPreset);
        Assert.Equal(["90", "75", "25", "0"], state.SkillValues);
    }

    [Fact]
    public void LoadFallsBackToDefaultForUnparsableRate()
    {
        Put("worldserver.conf", "[worldserver]\nRate.Honor = lots\nRate.Reputation.Gain = 500\n");
        var state = _store.Load();
        Assert.All(state.RateTexts, t => Assert.Equal("1", t));
    }

    [Fact]
    public void LoadReportsAFileThatOverridesTheDropin()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nRate.Honor = 2\n");
        Put("worldserver.conf.d/zz-z.conf", "[worldserver]\nRate.Honor = 9\n");
        Assert.Equal(Path.Combine(_server, "worldserver.conf.d", "zz-z.conf"), _store.Load().OverriddenBy);
    }

    [Fact]
    public void SaveWritesOnlyWhatChanged()
    {
        var state = _store.Load();
        var edit = With(state, "game.xp", "5") with { SkillPreset = 1, MailInstant = true };
        var result = _store.Save(state, edit);
        Assert.Equal(GameSettingsSaveStatus.Saved, result.Status);

        var text = File.ReadAllText(Local);
        Assert.Contains("Rate.XP.Kill = 5", text);
        Assert.Contains("Rate.XP.Quest = 5", text);
        Assert.Contains("Rate.XP.Explore = 5", text);
        Assert.Contains("SkillChance.Yellow = 100", text);
        Assert.Contains("MailDeliveryDelay = 0", text);
        Assert.DoesNotContain("Rate.Honor", text);

        var reloaded = _store.Load();
        Assert.Equal(1, reloaded.SkillPreset);
        Assert.True(reloaded.MailInstant);
        Assert.Equal("5", reloaded.RateTexts[0]);
    }

    [Fact]
    public void SaveWithoutChangesDoesNothing()
    {
        var state = _store.Load();
        var result = _store.Save(state, Unchanged(state) with { RateTexts = [.. state.RateTexts.Select((t, i) => i == 0 ? "" : t)] });
        Assert.Equal(GameSettingsSaveStatus.NothingChanged, result.Status);
        Assert.False(File.Exists(Local));
    }

    [Fact]
    public void SaveRejectsBadNumberAndNamesTheRate()
    {
        var state = _store.Load();
        var result = _store.Save(state, With(state, "game.auctiontime", "0"));
        Assert.Equal(GameSettingsSaveStatus.InvalidNumber, result.Status);
        Assert.Equal(GameSettingsStore.Rates.ToList().FindIndex(r => r.LabelKey == "game.auctiontime"), result.BadRate);
        Assert.False(File.Exists(Local));
    }

    [Fact]
    public void SaveEditsExistingLineInPlaceAndTurnsOffLaterOverride()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\n# hand written\nRate.Honor = 2\nOther = 1\n");
        Put("worldserver.conf.d/zz-z.conf", "[worldserver]\nRate.Honor = 9\n");
        var state = _store.Load();
        var result = _store.Save(state, With(state, "game.honor", "4"));
        Assert.Equal(["zz-z.conf"], result.Change!.LaterFilesOff);
        var lines = File.ReadAllLines(Local);
        Assert.Equal(["[worldserver]", "# hand written", "Rate.Honor = 4", "Other = 1"], lines);
    }

    [Fact]
    public void StandardValuesAreTheDefaults()
    {
        var standard = GameSettingsStore.Standard();
        Assert.All(standard.RateTexts, t => Assert.Equal("1", t));
        Assert.Equal(0, standard.SkillPreset);
        Assert.False(standard.MailInstant);
    }
}
