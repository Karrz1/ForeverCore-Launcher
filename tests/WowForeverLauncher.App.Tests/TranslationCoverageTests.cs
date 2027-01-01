using System.Reflection;
using WowForeverLauncher.Core.Localization;
using Xunit.Abstractions;

namespace WowForeverLauncher.App.Tests;

/// <summary>
/// The players' string files (French, Spanish, Simplified and Traditional Chinese, Korean) against the string tables in the code: every row names a key that still
/// exists, and its English column is the text in the code, so the translation shows. A row whose English changed since stays English in
/// the launcher (and is listed here for the next round of translation).
/// </summary>
public sealed class TranslationCoverageTests(ITestOutputHelper output)
{
    private static readonly string[] AppTables = ["BotStrings", "HostStrings", "JoinStrings", "MainStrings", "ServerStrings", "DayNightStrings", "SetupText", "StartHelpStrings"];

    /// <summary>English text by string table file ("MainStrings.cs") and key, read from the tables themselves.</summary>
    private static Dictionary<(string File, string Key), string> CodeEnglish()
    {
        var all = new Dictionary<(string, string), string>();
        void Add(string file, object? table)
        {
            Assert.NotNull(table);
            foreach (var (key, (en, _)) in (IEnumerable<KeyValuePair<string, (string En, string Ru)>>)table)
                all[(file, key)] = en;
        }
        var core = typeof(Localizer).Assembly.GetType("WowForeverLauncher.Core.Localization.LocalizationTable", throwOnError: true)!;
        Add("LocalizationTable.cs", core.GetField("Entries", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
        foreach (var name in AppTables)
        {
            var type = typeof(Skin.FButton).Assembly.GetTypes().Single(t => t.Name == name);
            Add(name + ".cs", type.GetField("Table", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
        }
        return all;
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("zh")]
    [InlineData("zh-TW")]
    [InlineData("ko")]
    public void Every_row_is_a_text_of_the_launcher(string language)
    {
        var code = CodeEnglish();
        var table = LauncherTranslations.Languages[language];
        var shown = 0;
        var stale = new List<string>();
        var unknown = new List<string>();
        var rows = table.Entries.ToList();
        foreach (var (file, key, english) in rows)
        {
            if (!code.TryGetValue((file, key), out var current))
                unknown.Add($"{file} {key}");
            else if (current != english)
                stale.Add($"{file} {key}");
            else
                shown++;
        }
        output.WriteLine($"{language}: {shown} of {rows.Count} translations shown; English changed since: {(stale.Count == 0 ? "none" : string.Join(", ", stale))}");
        Assert.Empty(unknown);
        // a few texts may change after the file was made; many would mean the file is read wrong (an escape) or is old
        Assert.True(stale.Count <= rows.Count / 20, $"{stale.Count} rows have English that is no longer in the code: {string.Join(", ", stale)}");
    }

    /// <summary>A player who is stuck at the start must be able to read why: these texts are complete in every language.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("zh")]
    [InlineData("zh-TW")]
    [InlineData("ko")]
    public void The_start_help_is_there_in_every_language(string language)
    {
        var missing = CodeEnglish().Where(e => e.Key.File == "StartHelpStrings.cs")
            .Where(e => LauncherTranslations.Find(language, e.Key.File, e.Key.Key, e.Value) is null).Select(e => e.Key.Key);
        Assert.Empty(missing);
    }
}
