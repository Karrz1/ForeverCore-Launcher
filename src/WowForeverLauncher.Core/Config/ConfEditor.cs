namespace WowForeverLauncher.Core.Config;

/// <summary>Result of <see cref="ConfEditor.SetInPlace"/>.</summary>
/// <param name="SectionFound">False when the file has no leading [worldserver] section; nothing was edited then.</param>
/// <param name="Changed">True when a line was rewritten, so the file must be saved.</param>
/// <param name="Disabled">Number of lines commented out because the setting appears again further down.</param>
/// <param name="Missing">Keys (with values) that have no line in the section yet.</param>
public sealed record InPlaceEdit(bool SectionFound, bool Changed, int Disabled, IReadOnlyList<KeyValuePair<string, string>> Missing);

/// <summary>
/// Pure text edits of a launcher-owned worldserver drop-in. The server uses the last line that sets a key, and a second
/// [worldserver] header stops it, so every edit keeps exactly one section and comments out (never deletes) shadowed lines.
/// </summary>
public static class ConfEditor
{
    public const string WorldserverHeader = "[worldserver]";
    private const string SetAgainNote = "   (set again further down; the later line is used)";

    /// <summary>
    /// Replaces every line that sets one of <paramref name="keys"/> (and the block starting with <paramref name="mark"/>) by a fresh
    /// block "<paramref name="mark"/><paramref name="note"/>" plus one <c>Key = value</c> line per key, kept where the old block was.
    /// Lines setting a <paramref name="drop"/> key or starting with one of <paramref name="oldMarks"/> are removed.
    /// </summary>
    /// <returns>The number of other lines that had to be commented out.</returns>
    public static int WriteBlock(List<string> lines, string mark, string note, IReadOnlyList<string> keys, IReadOnlyList<string> values,
        IReadOnlyList<string> drop, IReadOnlyList<string> oldMarks)
    {
        if (mark.Length == 0)
            throw new ArgumentException("The mark must not be empty.", nameof(mark));
        if (keys.Count != values.Count)
            throw new ArgumentException("keys and values differ in length.", nameof(values));

        bool wasEmpty = lines.Count == 0;
        int disabled = 0, ownAt = -1, staleAt = -1;
        for (int i = 0; i < lines.Count;)
        {
            bool own = ConfSyntax.SettingIndex(lines[i], keys) >= 0 || lines[i].StartsWith(mark, StringComparison.Ordinal);
            bool stale = ConfSyntax.SettingIndex(lines[i], drop) >= 0 || oldMarks.Any(m => lines[i].StartsWith(m, StringComparison.Ordinal));
            if (!own && !stale)
            {
                i++;
                continue;
            }
            if (own && ownAt < 0)
                ownAt = i;
            if (!own && staleAt < 0)
                staleAt = i;
            lines.RemoveAt(i);
        }
        int insertAt = ownAt >= 0 ? ownAt : staleAt;

        int header = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!ConfSyntax.IsWorldserverHeader(lines[i]))
                continue;
            if (header < 0)
            {
                header = i;
                continue;
            }
            lines[i] = "# " + lines[i].Trim() + "   (a second one stops the server; turned off by the launcher)";
            disabled++;
        }
        if (header < 0)
        {
            lines.Insert(0, WorldserverHeader);
            header = 0;
            if (wasEmpty)
            {
                lines.Add("# Your own settings. Anything here overrides the realm settings and survives updates.");
                insertAt = lines.Count;
            }
            else if (insertAt >= 0)
            {
                insertAt++;
            }
        }

        // The old block only keeps its place when it sat inside the worldserver section.
        if (insertAt <= header)
            insertAt = -1;
        for (int i = header + 1; insertAt >= 0 && i < insertAt && i < lines.Count; i++)
            if (ConfSyntax.IsHeader(lines[i]))
                insertAt = -1;

        disabled += CommentShadowedLines(lines, header + 1);

        var block = new List<string> { mark + note };
        for (int i = 0; i < keys.Count; i++)
            block.Add(keys[i] + " = " + values[i]);
        lines.InsertRange(insertAt >= 0 && insertAt <= lines.Count ? insertAt : header + 1, block);
        return disabled;
    }

    /// <summary>
    /// Sets the given keys where they already are in the leading [worldserver] section (comments and order stay), commenting out
    /// earlier duplicates. Keys without a line are returned in <see cref="InPlaceEdit.Missing"/> for the caller to add as a block.
    /// </summary>
    public static InPlaceEdit SetInPlace(List<string> lines, IReadOnlyList<string> keys, IReadOnlyList<string> values)
    {
        int start = -1, end = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!ConfSyntax.IsHeader(lines[i]))
                continue;
            if (start >= 0)
            {
                end = i;
                break;
            }
            if (!ConfSyntax.IsWorldserverHeader(lines[i]))
                break;
            start = i;
        }
        if (start < 0)
            return new InPlaceEdit(false, false, 0, []);

        var lastLine = new int[keys.Count];
        Array.Fill(lastLine, -1);
        for (int i = start + 1; i < end; i++)
            if (ConfSyntax.SettingIndex(lines[i], keys) is var k and >= 0)
                lastLine[k] = i;

        int disabled = 0;
        bool changed = false;
        for (int i = start + 1; i < end; i++)
        {
            int k = ConfSyntax.SettingIndex(lines[i], keys);
            if (k < 0)
                continue;
            if (lastLine[k] != i)
            {
                lines[i] = "# " + lines[i].Trim() + SetAgainNote;
                disabled++;
            }
            else
            {
                lines[i] = keys[k] + " = " + values[k];
            }
            changed = true;
        }

        var missing = new List<KeyValuePair<string, string>>();
        for (int k = 0; k < keys.Count; k++)
            if (lastLine[k] < 0)
                missing.Add(new(keys[k], values[k]));
        return new InPlaceEdit(true, changed, disabled, missing);
    }

    /// <summary>
    /// Removes the block that starts with the line beginning <paramref name="mark"/> and the setting lines of <paramref name="keys"/>
    /// right under it. Returns the mark line, or null when there is no such block.
    /// </summary>
    public static string? RemoveBlock(List<string> lines, string mark, IReadOnlyList<string> keys)
    {
        int start = lines.FindIndex(l => l.StartsWith(mark, StringComparison.Ordinal));
        if (start < 0)
            return null;
        int end = start + 1;
        while (end < lines.Count && ConfSyntax.SettingIndex(lines[end], keys) >= 0)
            end++;
        var markLine = lines[start];
        lines.RemoveRange(start, end - start);
        return markLine;
    }

    /// <summary>
    /// The <c>Key = value</c> lines of <paramref name="keys"/> in the first section that are not part of the block started by
    /// <paramref name="mark"/>: settings the player wrote by hand.
    /// </summary>
    public static List<string> OwnLines(IEnumerable<string> lines, string mark, IReadOnlyList<string> keys)
    {
        var own = new List<string>();
        bool inBlock = false;
        int headers = 0;
        foreach (var line in lines)
        {
            if (ConfSyntax.IsHeader(line))
            {
                if (++headers > 1)
                    break;
                inBlock = false;
                continue;
            }
            if (line.StartsWith(mark, StringComparison.Ordinal))
            {
                inBlock = true;
                continue;
            }
            bool isOurKey = ConfSyntax.TryParseSetting(line, out var key, out var value) && ConfSyntax.IndexOfKey(keys, key) >= 0;
            if (inBlock && isOurKey)
                continue;
            inBlock = false;
            if (isOurKey)
                own.Add(key + " = " + value);
        }
        return own;
    }

    /// <summary>
    /// Values of <paramref name="keys"/> set in the first section of a file (the last line wins); entries stay as they are
    /// when the key is not set. Quotes and spaces around a value are stripped.
    /// </summary>
    public static bool ReadValues(IEnumerable<string> lines, IReadOnlyList<string> keys, string?[] values)
    {
        bool any = false;
        int headers = 0;
        foreach (var line in lines)
        {
            if (ConfSyntax.IsHeader(line))
            {
                if (++headers > 1)
                    break;
                continue;
            }
            if (ConfSyntax.TryParseSetting(line, out var key, out var value) && ConfSyntax.IndexOfKey(keys, key) is var k and >= 0)
            {
                values[k] = value.Trim('"', ' ');
                any = true;
            }
        }
        return any;
    }

    /// <summary>True when the first section sets one of <paramref name="keys"/>.</summary>
    public static bool SetsAnyKey(IEnumerable<string> lines, IReadOnlyList<string> keys) => ReadValues(lines, keys, new string?[keys.Count]);

    /// <summary>Comments out every setting line of <paramref name="keys"/>; true when a line changed.</summary>
    public static bool TurnOff(string[] lines, IReadOnlyList<string> keys, string fileName)
    {
        bool changed = false;
        for (int i = 0; i < lines.Length; i++)
        {
            if (ConfSyntax.SettingIndex(lines[i], keys) < 0)
                continue;
            lines[i] = "# " + lines[i].Trim() + "   (turned off by the launcher: " + fileName + " holds this setting; choose in the launcher)";
            changed = true;
        }
        return changed;
    }

    /// <summary>From <paramref name="from"/> to the next header, comments out all but the last line of each setting.</summary>
    private static int CommentShadowedLines(List<string> lines, int from)
    {
        int end = from;
        while (end < lines.Count && !ConfSyntax.IsHeader(lines[end]))
            end++;
        var last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = from; i < end; i++)
            if (ConfSyntax.TryParseSetting(lines[i], out var key, out _))
                last[key] = i;
        int disabled = 0;
        for (int i = from; i < end; i++)
        {
            if (!ConfSyntax.TryParseSetting(lines[i], out var key, out _) || last[key] == i)
                continue;
            lines[i] = "# " + lines[i].Trim() + SetAgainNote;
            disabled++;
        }
        return disabled;
    }
}
