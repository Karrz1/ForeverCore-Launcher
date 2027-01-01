using System.Globalization;

namespace WowForeverLauncher.Core.Localization;

/// <summary>
/// Looks UI strings up by key in the selected language, falling back to English, then to the key itself. English and Russian are written in
/// the code; French, Spanish, Simplified and Traditional Chinese and Korean come from the players' string files (<see cref="LauncherTranslations"/>).
/// </summary>
public sealed class Localizer
{
    public const string English = "en", Russian = "ru", French = "fr", Spanish = "es", Chinese = "zh", ChineseTraditional = "zh-TW", Korean = "ko";

    /// <summary>The languages the player can pick, in the order of the language menu, each with its name written in itself.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } =
        [(English, "English"), (Russian, "Русский"), (French, "Français"), (Spanish, "Español"), (Chinese, "简体中文"), (ChineseTraditional, "繁體中文"), (Korean, "한국어")];

    public static Localizer Current { get; } = new();

    private readonly IReadOnlyDictionary<string, (string En, string Ru)> _table;

    public Localizer() : this(LocalizationTable.Entries)
    {
    }

    internal Localizer(IReadOnlyDictionary<string, (string En, string Ru)> table) => _table = table;

    public string Language { get; private set; } = English;

    /// <summary>Selects one of <see cref="Languages"/>; any other code selects English.</summary>
    public void SetLanguage(string? code) => Language = Normalize(code);

    /// <summary><paramref name="code"/> when it is one of <see cref="Languages"/>, else English.</summary>
    public static string Normalize(string? code) => Languages.Any(l => l.Code == code) ? code! : English;

    /// <summary>
    /// The text of an (English, Russian) string table entry in <paramref name="language"/> (the current one when null): the Russian column,
    /// or the translation in the players' string file for <paramref name="file"/> and <paramref name="key"/> while its English still matches;
    /// English otherwise.
    /// </summary>
    public static string Pick(string file, string key, (string En, string Ru) entry, string? language = null)
    {
        language ??= Current.Language;
        if (language == English)
            return entry.En;
        if (language == Russian)
            return entry.Ru.Length > 0 ? entry.Ru : entry.En;
        return LauncherTranslations.Find(language, file, key, entry.En) ?? entry.En;
    }

    public bool Has(string key) => _table.ContainsKey(key);

    public IEnumerable<string> Keys => _table.Keys;

    /// <summary>The text of <paramref name="key"/> in English regardless of the selected language.</summary>
    public string EnglishText(string key) => _table.TryGetValue(key, out var e) ? e.En : key;

    public string T(string key)
    {
        if (!_table.TryGetValue(key, out var entry))
            return key;
        return Pick("LocalizationTable.cs", key, (entry.En, entry.Ru ?? ""), Language);
    }

    /// <summary>Formats the text with <paramref name="args"/>; a text whose placeholders do not fit the arguments is returned unformatted.</summary>
    public string T(string key, params object[] args)
    {
        var text = T(key);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, text, args);
        }
        catch (FormatException)
        {
            return text;
        }
    }

    /// <summary>
    /// The UI culture's language when the launcher has it (Russian, French, Spanish, Chinese, Korean), else "ru" when the server ships Russian
    /// client data (data/dbc/ruRU), else "en". Chinese is Traditional (zh-TW) for a Traditional Chinese culture (zh-Hant, Taiwan, Hong Kong,
    /// Macau) and Simplified (zh) for every other one.
    /// </summary>
    public static string DetectLanguage(string? serverDir, CultureInfo? uiCulture = null)
    {
        var culture = uiCulture ?? CultureInfo.CurrentUICulture;
        var own = culture.TwoLetterISOLanguageName;
        if (own == Chinese && IsTraditionalChinese(culture))
            return ChineseTraditional;
        if (own != English && Languages.Any(l => l.Code == own))
            return own;
        try
        {
            if (serverDir != null && Directory.Exists(Path.Combine(serverDir, "data", "dbc", "ruRU")))
                return Russian;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return English;
    }

    /// <summary>A Chinese culture written in Traditional characters: zh-Hant and its children, or Taiwan, Hong Kong and Macau without a script.</summary>
    internal static bool IsTraditionalChinese(CultureInfo culture)
    {
        for (var c = culture; !string.IsNullOrEmpty(c.Name); c = c.Parent)
        {
            if (c.Name.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase) || c.Name.Equals("zh-CHT", StringComparison.OrdinalIgnoreCase))
                return true;
            if (c.Name.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) || c.Name.Equals("zh-CHS", StringComparison.OrdinalIgnoreCase))
                return false;
            if (c.Name is "zh-TW" or "zh-HK" or "zh-MO")
                return true;
            if (c.Parent == c)
                break;
        }
        return false;
    }
}
