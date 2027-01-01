using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Localization;

/// <summary>
/// Languages beyond English and Russian, from players' translations (GitHub issue #19: French by Nekorasu77, Spanish by androidcuba, Simplified Chinese by
/// y83800211, Traditional Chinese by EgodPrime, Korean by ionball). Each is the string file the translator filled in, embedded as it came back
/// (Localization/Translations/&lt;code&gt;.tsv): string table file, key, English, translation; a line break, tab, quote or backslash written
/// with a backslash (\n \r \t \" \\) as in the C# source.
/// <para>
/// A translation is used only while its English column still matches the text in the code, so a text that changed since falls back to
/// English instead of showing the old meaning, and only when it keeps every {0} placeholder of the English (a lost or extra one would
/// break the formatting). An empty translation stays English.
/// </para>
/// </summary>
public static partial class LauncherTranslations
{
    private static readonly Lazy<IReadOnlyDictionary<string, Table>> Loaded = new(LoadEmbedded);

    /// <summary>One language's texts: by string table file and key, and by key alone for the lookups that do not name their file.</summary>
    public sealed class Table
    {
        internal Dictionary<(string File, string Key), (string English, string Text)> ByFile { get; } = new();
        internal Dictionary<string, (string English, string Text)> ByKey { get; } = new(StringComparer.Ordinal);

        /// <summary>Rows read, rows with a translation, and rows left out (placeholders changed); for the tests and the log.</summary>
        public int Rows { get; internal set; }
        public int Translated { get; internal set; }
        public IReadOnlyList<string> Refused => _refused;

        /// <summary>The translated rows: string table file, key and the English they were translated from.</summary>
        public IEnumerable<(string File, string Key, string English)> Entries => ByFile.Select(e => (e.Key.File, e.Key.Key, e.Value.English));
        internal readonly List<string> _refused = [];
    }

    /// <summary>The languages that have a string file, by code ("fr", "es", "zh", "zh-TW", "ko"; the file name).</summary>
    public static IReadOnlyDictionary<string, Table> Languages => Loaded.Value;

    /// <summary>
    /// The translation of <paramref name="key"/> (from <paramref name="file"/>'s table, or any table when it is null) whose English is
    /// <paramref name="english"/>, or null: no such language, no translation, or the English changed since it was translated.
    /// </summary>
    public static string? Find(string language, string? file, string key, string english)
    {
        if (!Languages.TryGetValue(language, out var table))
            return null;
        (string English, string Text) row;
        if (!(file is not null && table.ByFile.TryGetValue((file, key), out row)) && !table.ByKey.TryGetValue(key, out row))
            return null;
        return row.English == english ? row.Text : null;
    }

    /// <summary>Reads one string file (tab separated, "#" lines are comments).</summary>
    public static Table Parse(string text)
    {
        var table = new Table();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var f = line.Split('\t');
            if (f.Length < 3)
                continue;
            table.Rows++;
            var translated = f.Length > 3 ? Unescape(f[3].Trim()) : "";
            if (translated.Length == 0)
                continue;
            var english = Unescape(f[2]);
            // a text that follows another one starts with blanks; the column is trimmed, so they come from the English
            translated = english[..^english.TrimStart().Length] + translated;
            if (!SamePlaceholders(english, translated))
            {
                table._refused.Add($"{f[0]} {f[1]}");
                continue;
            }
            table.Translated++;
            table.ByFile[(f[0], f[1])] = (english, translated);
            table.ByKey.TryAdd(f[1], (english, translated));
        }
        return table;
    }

    /// <summary>The same {0}..{9} placeholders (with any format part, e.g. {0:N0}) as often in both texts, and no stray brace.</summary>
    internal static bool SamePlaceholders(string english, string translated)
    {
        static List<string> Holes(string s) => Placeholder().Matches(s).Select(m => m.Value).Order(StringComparer.Ordinal).ToList();
        if (!Holes(english).SequenceEqual(Holes(translated)))
            return false;
        // a brace that is not part of a placeholder breaks string.Format (unless it is doubled, as in the English)
        static int Loose(string s) => Placeholder().Replace(s.Replace("{{", "").Replace("}}", ""), "").Count(c => c is '{' or '}');
        return Loose(translated) == Loose(english);
    }

    private static string Unescape(string s)
    {
        if (!s.Contains('\\'))
            return s;
        var b = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] is 'n' or 'r' or 't' or '"' or '\'' or '\\')
            {
                b.Append(s[++i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var c => c });
                continue;
            }
            b.Append(s[i]);
        }
        return b.ToString();
    }

    private static IReadOnlyDictionary<string, Table> LoadEmbedded()
    {
        var all = new Dictionary<string, Table>(StringComparer.Ordinal);
        var assembly = typeof(LauncherTranslations).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            const string prefix = "Translations.";
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(".tsv", StringComparison.Ordinal))
                continue;
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
                continue;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            all[name[prefix.Length..^4]] = Parse(reader.ReadToEnd());
        }
        return all;
    }

    [GeneratedRegex(@"\{\d+(?:[,:][^{}]*)?\}")]
    private static partial Regex Placeholder();
}
