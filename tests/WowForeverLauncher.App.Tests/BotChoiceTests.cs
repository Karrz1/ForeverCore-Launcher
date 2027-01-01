using System.Reflection;
using System.Text.RegularExpressions;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Tests;

/// <summary>The bot choice of the first start: its texts in every language of the launcher, and the pick kept in the settings.</summary>
public sealed class BotChoiceTests
{
    private static Dictionary<string, string[]> Labels() =>
        (Dictionary<string, string[]>)typeof(TortoiseStrings).GetField("Labels", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    [Fact]
    public void Every_text_has_all_seven_languages_with_the_same_placeholders()
    {
        foreach (var (key, texts) in Labels())
        {
            Assert.True(texts.Length == 7, $"{key} has {texts.Length} languages");
            Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t), key));
            var english = Placeholders(texts[0]);
            Assert.All(texts, t => Assert.Equal(english, Placeholders(t)));
        }
    }

    [Fact]
    public void The_choice_credits_the_TortoiseBots_author_and_source_in_every_language()
    {
        foreach (var text in Labels()["choice.tortoise.what"])
        {
            Assert.Contains("TortoiseBots by Sagiroth", text);
            Assert.Contains("gitlab.com/tortoisebots/TortoiseBots", text);
        }
    }

    [Fact]
    public void The_pick_is_kept_and_an_old_settings_file_reads_as_not_asked()
    {
        var dir = Directory.CreateTempSubdirectory("botchoice");
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            var settings = new LauncherSettings();
            Assert.Equal(BotFlavor.Unasked, settings.Bots);
            settings.Save(path);
            File.WriteAllText(path, Regex.Replace(File.ReadAllText(path), @"\s*""Bots"":\s*\d+,?", ""));
            Assert.Equal(BotFlavor.Unasked, LauncherSettings.Load(path).Bots);
            settings.Bots = BotFlavor.Tortoise;
            settings.Save(path);
            Assert.Equal(BotFlavor.Tortoise, LauncherSettings.Load(path).Bots);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static string Placeholders(string text) => string.Join(",", Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Order());
}
