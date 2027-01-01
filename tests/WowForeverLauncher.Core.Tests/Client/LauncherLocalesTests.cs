using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class LauncherLocalesTests
{
    private static string Client(TempDir dir, string tags) => ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.70888", tags));

    [Fact]
    public void AnEnglishLauncherKeepsThePlayersLanguages()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir, "enUS text? ruRU text?"), "_forever_");
        Assert.Equal(new LauncherLocales(null, null, false), ClientLanguages.ForLauncherLanguage(game, "en"));
    }

    [Fact]
    public void ARussianLauncherAsksForRussianTextAndSpeechWhenInstalled()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir, "enUS text? ruRU text? enUS speech? ruRU speech?"), "_forever_");
        Assert.Equal(new LauncherLocales("ruRU", "ruRU", false), ClientLanguages.ForLauncherLanguage(game, "ru"));
    }

    [Fact]
    public void RussianTextWithoutRussianSpeechKeepsTheSpeech()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir, "enUS text? ruRU text? enUS speech?"), "_forever_");
        Assert.Equal(new LauncherLocales("ruRU", null, false), ClientLanguages.ForLauncherLanguage(game, "ru"));
    }

    [Fact]
    public void WithoutTheRussianPackTheGameKeepsItsLanguageAndThePlayerIsTold()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir, "enUS text? enUS speech?"), "_forever_");
        Assert.Equal(new LauncherLocales(null, null, true), ClientLanguages.ForLauncherLanguage(game, "ru"));
    }

    [Fact]
    public void AnUnreadableListKeepsThePlayersLanguages()
    {
        using var dir = new TempDir();
        Assert.Equal(new LauncherLocales(null, null, false), ClientLanguages.ForLauncherLanguage(Path.Combine(dir.Path, "_forever_"), "ru"));
    }

    [Fact]
    public void ARussianLanguageThePlayerDidNotPickKeepsThePlayersLanguages()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir, "enUS text? ruRU text? enUS speech? ruRU speech?"), "_forever_");
        Assert.Equal(new LauncherLocales(null, null, false), ClientLanguages.ForLauncherLanguage(game, "ru", chosen: false));
    }
}
