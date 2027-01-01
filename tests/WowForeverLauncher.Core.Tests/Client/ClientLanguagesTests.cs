using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class ClientLanguagesTests
{
    private const string Tags = "Windows x86_64 EU? acct-FRA? frFR speech?:Windows x86_64 EU? enUS speech?:Windows x86_64 EU? frFR text?:Windows x86_64 EU? ruRU text?";

    private static string Client(TempDir dir, string tags = Tags) => ClientFixture.MakeClient(dir.Path,
        ("wow", "11.0.0.1", "enUS text? deDE text? deDE speech?"), ("wowf", "1.60.1.70888", tags));

    [Fact]
    public void ReadsTheLanguagesOfTheGamesOwnRow()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir), "_forever_");
        Assert.Equal(["frFR", "ruRU"], ClientLanguages.Read(game, LanguageKind.Text));
        Assert.Equal(["frFR", "enUS"], ClientLanguages.Read(game, LanguageKind.Speech));
        Assert.Equal(["frFR", "ruRU"], ClientLanguages.Read(game + "/", LanguageKind.Text));
    }

    [Fact]
    public void NullWhenNothingCanBeRead()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir, "no languages here"), "_forever_");
        Assert.Null(ClientLanguages.Read(game, LanguageKind.Text));
        using var other = new TempDir();
        Assert.Null(ClientLanguages.Read(other.Combine("_forever_"), LanguageKind.Text));
        File.WriteAllText(Path.Combine(dir.Path, ".build.info"), "Product!STRING:0\n");
        Assert.Null(ClientLanguages.Read(game, LanguageKind.Text));
    }

    [Theory]
    [InlineData(null, null, "enUS")]
    [InlineData("ruRU", null, "enUS")]
    [InlineData("deDE", null, "deDE")]
    [InlineData("deDE", new[] { "deDE", "frFR" }, "deDE")]
    [InlineData("ruRU", new[] { "ruRU" }, "ruRU")]
    [InlineData("ruRU", new[] { "ruRU", "enUS" }, "enUS")]
    [InlineData("deDE", new[] { "frFR", "enGB" }, "enGB")]
    [InlineData(null, new[] { "frFR", "enUS", "enGB" }, "enUS")]
    [InlineData(null, new[] { "frFR", "deDE" }, "frFR")]
    public void KeepLocaleFollowsTheOriginalRule(string? now, string[]? have, string expected) => Assert.Equal(expected, ClientLanguages.KeepLocale(now, have));

    [Fact]
    public void ResolveLocalesKeepsInstalledOnesAndHonoursGivenOnes()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir), "_forever_");
        Directory.CreateDirectory(Path.Combine(game, "WTF"));
        File.WriteAllLines(Path.Combine(game, "WTF", "Config.wtf"), ["SET textLocale \"ruRU\"", "SET audioLocale \"deDE\""]);
        Assert.Equal(("ruRU", "enUS"), ClientLanguages.ResolveLocales(game)); // ruRU text installed (no enUS text); deDE speech is not: English
        Assert.Equal(("frFR", "enUS"), ClientLanguages.ResolveLocales(game, "frFR", "enUS"));
        Assert.Equal(("enUS", "enUS"), ClientLanguages.ResolveLocales(game, "enUS"));
        File.WriteAllLines(Path.Combine(game, "WTF", "ForeverLauncher.wtf"), ["SET textLocale \"frFR\""]); // takes over Config.wtf
        Assert.Equal(("frFR", "enUS"), ClientLanguages.ResolveLocales(game));
    }

    [Fact]
    public void ServerTableLocaleFollowsTheThreeSteps()
    {
        using var dir = new TempDir();
        var game = Path.Combine(Client(dir), "_forever_");
        var wtf = Path.Combine(game, "WTF");
        Assert.Equal("frFR", ClientLanguages.ForServerTables(game).Locale); // first installed
        Assert.Contains("installed", ClientLanguages.ForServerTables(game).Source);
        Directory.CreateDirectory(wtf);
        File.WriteAllLines(Path.Combine(wtf, "Config.wtf"), ["SET textLocale \"deDE\""]);
        Assert.Equal("frFR", ClientLanguages.ForServerTables(game).Locale); // deDE not downloaded for this game
        File.WriteAllLines(Path.Combine(wtf, "Config.wtf"), ["SET textLocale \"ruRU\""]);
        var ru = ClientLanguages.ForServerTables(game);
        Assert.Equal("ruRU", ru.Locale);
        Assert.Contains("Config.wtf", ru.Source);
        File.WriteAllLines(Path.Combine(wtf, "ForeverLauncher.wtf"), ["  SET textLocale \"enGB\""]);
        File.WriteAllText(Path.Combine(dir.Path, ".build.info"), "Product!STRING:0\n"); // list unreadable: the file wins
        Assert.Equal("enUS", ClientLanguages.ForServerTables(game).Locale); // enGB reads as enUS
        using var empty = new TempDir();
        Assert.Equal("enUS", ClientLanguages.ForServerTables(empty.Combine("_forever_")).Locale);
    }
}
