using System.Globalization;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Tests;

public class LocalizerTests
{
    [Fact]
    public void KeyLookupPerLanguage()
    {
        var l = new Localizer();
        Assert.Equal("Start server", l.T("btn.start"));
        l.SetLanguage("ru");
        Assert.Equal("Запустить сервер", l.T("btn.start"));
        l.SetLanguage("en");
        Assert.Equal("Start server", l.T("btn.start"));
    }

    [Fact]
    public void UnknownLanguageIsEnglish()
    {
        var l = new Localizer();
        l.SetLanguage("ru");
        l.SetLanguage("de");
        Assert.Equal("en", l.Language);
        l.SetLanguage(null);
        Assert.Equal("en", l.Language);
    }

    [Fact]
    public void UnknownKeyIsReturnedAsIs() => Assert.Equal("no.such.key", new Localizer().T("no.such.key"));

    [Fact]
    public void FormatsArguments()
    {
        var l = new Localizer();
        Assert.Equal("120 ms", l.T("status.ms", 120));
        l.SetLanguage("ru");
        Assert.Equal("120 мс", l.T("status.ms", 120));
        Assert.Equal("Auto-restart: on   (the server is started again by itself if it crashes)", new Localizer().T("server.hint", "on"));
    }

    [Fact]
    public void BadFormatFallsBackToUnformattedText()
    {
        var l = new Localizer();
        Assert.Equal("{0} ms", l.T("status.ms"));
        Assert.Equal("{0} ms", l.T("status.ms", Array.Empty<object>()));
    }

    [Fact]
    public void KeyWithoutRussianFallsBackToEnglish()
    {
        var table = new Dictionary<string, (string, string)> { ["a"] = ("only english", ""), ["b"] = ("two {0}", "два {0}") };
        var l = new Localizer(table);
        l.SetLanguage("ru");
        Assert.Equal("only english", l.T("a"));
        Assert.Equal("два 5", l.T("b", 5));
    }

    [Fact]
    public void EveryKeyHasEnglishText()
    {
        var l = new Localizer();
        Assert.True(l.Keys.Count() >= 400);
        foreach (var key in l.Keys)
            Assert.False(string.IsNullOrWhiteSpace(l.EnglishText(key)), key);
    }

    [Fact]
    public void EveryRussianTextKeepsTheEnglishPlaceholders()
    {
        foreach (var (key, (en, ru)) in LocalizationTable.Entries)
        {
            if (string.IsNullOrEmpty(ru))
                continue;
            for (int i = 0; i < 6; i++)
                Assert.Equal(en.Contains("{" + i), ru.Contains("{" + i));
        }
    }

    [Fact]
    public void DetectsLanguage()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal("en", Localizer.DetectLanguage(dir, new CultureInfo("en-US")));
            Assert.Equal("ru", Localizer.DetectLanguage(dir, new CultureInfo("ru-RU")));
            Directory.CreateDirectory(Path.Combine(dir, "data", "dbc", "ruRU"));
            Assert.Equal("ru", Localizer.DetectLanguage(dir, new CultureInfo("en-US")));
            Assert.Equal("en", Localizer.DetectLanguage(null, new CultureInfo("de-DE")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
