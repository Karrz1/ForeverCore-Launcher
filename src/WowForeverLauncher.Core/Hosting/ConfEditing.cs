using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>
/// Reads and sets "key = value" lines of a server .conf file. Values are the raw text after the equals sign, quotes included
/// (<c>"0.0.0.0"</c>). The full conf file model belongs to another part of the launcher; hosting only needs these two calls.
/// </summary>
public interface IConfEditor
{
    /// <summary>The raw value of the last uncommented line with this key, or null when the file or the key is missing.</summary>
    string? Get(string path, string key);

    /// <summary>Replaces every uncommented line with this key (or appends one). Does nothing when the file is missing. Other lines are kept.</summary>
    void Set(string path, string key, string value);
}

/// <summary>Line based editor: keeps comments, order and line endings of everything it does not change.</summary>
public sealed class SimpleConfEditor : IConfEditor
{
    public string? Get(string path, string key)
    {
        if (!File.Exists(path))
            return null;
        string? value = null;
        foreach (var line in File.ReadAllLines(path))
            if (Pattern(key).Match(line) is { Success: true } match)
                value = match.Groups[1].Value.Trim();
        return value;
    }

    public void Set(string path, string key, string value)
    {
        if (!File.Exists(path))
            return;
        var text = File.ReadAllText(path);
        var eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var trailing = lines.Count > 0 && lines[^1].Length == 0;
        if (trailing)
            lines.RemoveAt(lines.Count - 1);
        var pattern = Pattern(key);
        var replaced = false;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!pattern.IsMatch(lines[i]))
                continue;
            lines[i] = $"{key} = {value}";
            replaced = true;
        }
        if (!replaced)
            lines.Add($"{key} = {value}");
        var updated = string.Join(eol, lines) + (trailing || !replaced ? eol : "");
        if (updated != text)
            File.WriteAllText(path, updated, new UTF8Encoding(false));
    }

    private static Regex Pattern(string key) => new($@"^\s*{Regex.Escape(key)}\s*=(.*)$", RegexOptions.CultureInvariant);
}
