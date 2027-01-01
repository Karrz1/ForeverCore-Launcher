using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.News;

/// <summary>One GitHub release as the NEWS and PATCH NOTES tabs show it.</summary>
/// <param name="Title">The release name, else its tag, else "Release".</param>
/// <param name="Date">yyyy-MM-dd of the publication (empty when unknown).</param>
/// <param name="Summary">The first paragraph of the notes, at most 260 characters.</param>
/// <param name="Notes">All of the notes.</param>
public sealed record ReleaseEntry(string Title, string Date, string Summary, string Notes);

/// <summary>The text of the two tabs, plus the entries it was made from.</summary>
public sealed record ReleaseNews(IReadOnlyList<ReleaseEntry> Entries, string NewsText, string NotesText);

/// <summary>Turns the GitHub releases JSON into the texts of the NEWS and PATCH NOTES tabs (the original's ParseReleases and CleanMarkdown).</summary>
public static class ReleaseFeed
{
    /// <summary>How many releases the tabs show; also the page size asked of GitHub.</summary>
    public const int MaxReleases = 6;

    public const string NoDescription = "(no description)";
    private const int SummaryLimit = 260;

    /// <summary>Drops the markdown marks <c>#*`&gt;</c>, squeezes three or more line breaks into one blank line and trims; line breaks become "\n".</summary>
    public static string CleanMarkdown(string? text)
    {
        if (text is null)
            return "";
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        text = Regex.Replace(text, "[#*`>]+", "");
        text = Regex.Replace(text, "\n{3,}", "\n\n");
        return text.Trim();
    }

    /// <summary>Null when <paramref name="json"/> is not a JSON array or holds no release object. Line breaks in the texts are "\n".</summary>
    public static ReleaseNews? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return null;
            var entries = new List<ReleaseEntry>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || entries.Count >= MaxReleases)
                    continue;
                entries.Add(Entry(item));
            }
            if (entries.Count == 0)
                return null;
            var news = new StringBuilder();
            var notes = new StringBuilder();
            foreach (var e in entries)
            {
                var head = $"{e.Title}   {e.Date}\n";
                news.Append(head).Append(e.Summary).Append("\n\n");
                notes.Append(head).Append(e.Notes).Append("\n\n");
            }
            return new ReleaseNews(entries, news.ToString().TrimEnd(), notes.ToString().TrimEnd());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ReleaseEntry Entry(JsonElement release)
    {
        var title = Str(release, "name", Str(release, "tag_name", "Release"));
        var date = Str(release, "published_at", "");
        if (date.Length >= 10)
            date = date[..10];
        var notes = CleanMarkdown(Str(release, "body", ""));
        var summary = notes;
        var paragraph = summary.IndexOf("\n\n", StringComparison.Ordinal);
        if (paragraph > 0)
            summary = summary[..paragraph];
        if (summary.Length > SummaryLimit)
            summary = summary[..(SummaryLimit - 3)] + "...";
        return new ReleaseEntry(title, date, summary.Length > 0 ? summary : NoDescription, notes.Length > 0 ? notes : NoDescription);
    }

    /// <summary>The string value of <paramref name="key"/> (numbers and booleans are written out), or <paramref name="fallback"/> when missing, null or empty.</summary>
    internal static string Str(JsonElement obj, string key, string fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var value))
            return fallback;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
            _ => null,
        };
        return string.IsNullOrEmpty(text) ? fallback : text;
    }
}
