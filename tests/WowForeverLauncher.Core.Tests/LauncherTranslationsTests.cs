using System.Globalization;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Tests;

public class LauncherTranslationsTests
{
    private const string Sample =
        "# header line\tthat\tis\tskipped\n" +
        "LocalizationTable.cs\tbtn.start\tStart server\tDémarrer le serveur\r\n" +
        "LocalizationTable.cs\tjoin.done\t\\\"{0}\\\" is added and picked\t\\\"{0}\\\" est ajouté\\net choisi\n" +
        "LocalizationTable.cs\tempty\tStays English\t\n" +
        "LocalizationTable.cs\tlost\tPort {0} of {1}\tPort {0}\n" +
        "LocalizationTable.cs\tstray\tPort {0}\tPort {0} {\n" +
        "MainStrings.cs\thosts.steps.linux\tRun: echo '127.0.0.1 {0}'\\r\\n\tExécutez : echo \\'127.0.0.1 {0}\\'\\r\\n\n" +
        "MainStrings.cs\tbtn.start\tStart server\tLancer\n";

    [Fact]
    public void Reads_rows_with_their_escapes_and_refuses_changed_placeholders()
    {
        var t = LauncherTranslations.Parse(Sample);
        Assert.Equal(7, t.Rows);
        Assert.Equal(4, t.Translated);
        Assert.Equal(["LocalizationTable.cs lost", "LocalizationTable.cs stray"], t.Refused);
        Assert.Equal(("\"{0}\" is added and picked", "\"{0}\" est ajouté\net choisi"), t.ByFile[("LocalizationTable.cs", "join.done")]);
        Assert.Equal("Exécutez : echo '127.0.0.1 {0}'\r\n", t.ByFile[("MainStrings.cs", "hosts.steps.linux")].Text);
        // the same key in two string tables keeps each table's own text
        Assert.Equal("Lancer", t.ByFile[("MainStrings.cs", "btn.start")].Text);
        Assert.Equal("Démarrer le serveur", t.ByKey["btn.start"].Text);
    }

    [Fact]
    public void A_text_that_follows_another_keeps_its_blanks()
    {
        var t = LauncherTranslations.Parse("SetupText.cs\tunfinished\t (not finished)\t (incomplètes)\nMainStrings.cs\tadd\t  (add {0})\t(ajoutez {0})\n");
        Assert.Equal(" (incomplètes)", t.ByKey["unfinished"].Text);
        Assert.Equal("  (ajoutez {0})", t.ByKey["add"].Text);
    }

    [Fact]
    public void Placeholders_must_match_in_number_and_format()
    {
        Assert.True(LauncherTranslations.SamePlaceholders("{1} of {0}", "{0} sur {1}"));
        Assert.True(LauncherTranslations.SamePlaceholders("{0:N0} MB", "{0:N0} Mo"));
        Assert.False(LauncherTranslations.SamePlaceholders("{0:N0} MB", "{0} Mo"));
        Assert.False(LauncherTranslations.SamePlaceholders("{0} and {0}", "{0}"));
        Assert.False(LauncherTranslations.SamePlaceholders("plain", "{0}"));
        Assert.True(LauncherTranslations.SamePlaceholders("{{literal}} {0}", "{{littéral}} {0}"));
        Assert.False(LauncherTranslations.SamePlaceholders("x {0}", "x {0}}"));
    }

    [Theory]
    [InlineData("fr", "Démarrer le serveur")]
    [InlineData("es", "Iniciar servidor")]
    [InlineData("zh-TW", "啟動伺服器")]
    [InlineData("ko", "서버 시작")]
    public void The_shipped_files_are_complete_and_clean(string language, string startServer)
    {
        var table = LauncherTranslations.Languages[language];
        Assert.True(table.Rows >= 800, $"{language}: {table.Rows} rows");
        Assert.True(table.Translated >= 790, $"{language}: {table.Translated} translated");
        Assert.Empty(table.Refused);
        Assert.Equal(startServer, LauncherTranslations.Find(language, "LocalizationTable.cs", "btn.start", "Start server"));
    }

    [Fact]
    public void Every_language_of_the_menu_but_english_and_russian_has_a_file()
    {
        Assert.Equal(["en", "ru", "fr", "es", "zh", "zh-TW", "ko"], Localizer.Languages.Select(l => l.Code));
        foreach (var (code, _) in Localizer.Languages.Skip(2))
            Assert.True(LauncherTranslations.Languages.ContainsKey(code), code);
    }

    [Fact]
    public void A_text_whose_english_changed_since_stays_english()
    {
        Assert.Null(LauncherTranslations.Find("fr", "LocalizationTable.cs", "btn.start", "Start the server"));
        Assert.Equal("Start the server", Localizer.Pick("LocalizationTable.cs", "btn.start", ("Start the server", "Запустить сервер"), "fr"));
        Assert.Equal("Démarrer le serveur", Localizer.Pick("LocalizationTable.cs", "btn.start", ("Start server", "Запустить сервер"), "fr"));
        Assert.Equal("Запустить сервер", Localizer.Pick("LocalizationTable.cs", "btn.start", ("Start server", "Запустить сервер"), "ru"));
        Assert.Equal("Start server", Localizer.Pick("LocalizationTable.cs", "btn.start", ("Start server", ""), "ru"));
        Assert.Null(LauncherTranslations.Find("de", null, "btn.start", "Start server"));
    }

    [Fact]
    public void Localizer_shows_and_formats_the_translation()
    {
        var l = new Localizer();
        l.SetLanguage("fr");
        Assert.Equal("fr", l.Language);
        Assert.Equal("Démarrer le serveur", l.T("btn.start"));
        Assert.Equal("Redémarrage automatique : oui   (le serveur redémarre tout seul en cas de plantage)", l.T("server.hint", "oui"));
        l.SetLanguage("es");
        Assert.Equal("Iniciar servidor", l.T("btn.start"));
        l.SetLanguage("zh");
        Assert.NotEqual("Start server", l.T("btn.start"));
        l.SetLanguage("zh-TW");
        Assert.Equal("zh-TW", l.Language);
        Assert.Equal("啟動伺服器", l.T("btn.start"));
        l.SetLanguage("ko");
        Assert.Equal("서버 시작", l.T("btn.start"));
        Assert.Equal("no.such.key", l.T("no.such.key"));
    }

    [Fact]
    public void Detects_the_new_languages_from_the_system()
    {
        Assert.Equal("fr", Localizer.DetectLanguage(null, new CultureInfo("fr-FR")));
        Assert.Equal("es", Localizer.DetectLanguage(null, new CultureInfo("es-ES")));
        Assert.Equal("es", Localizer.DetectLanguage(null, new CultureInfo("es-MX")));
        Assert.Equal("zh", Localizer.DetectLanguage(null, new CultureInfo("zh-CN")));
        Assert.Equal("zh", Localizer.DetectLanguage(null, new CultureInfo("zh-SG")));
        Assert.Equal("zh-TW", Localizer.DetectLanguage(null, new CultureInfo("zh-TW")));
        Assert.Equal("zh-TW", Localizer.DetectLanguage(null, new CultureInfo("zh-HK")));
        Assert.Equal("zh-TW", Localizer.DetectLanguage(null, new CultureInfo("zh-Hant")));
        Assert.Equal("ko", Localizer.DetectLanguage(null, new CultureInfo("ko-KR")));
        Assert.Equal("en", Localizer.DetectLanguage(null, new CultureInfo("de-DE")));
    }
}
