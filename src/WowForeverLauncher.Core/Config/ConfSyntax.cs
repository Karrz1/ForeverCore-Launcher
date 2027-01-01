using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Config;

/// <summary>Line-level syntax of the server's .conf files: <c>[section]</c> headers and <c>Key = value</c> settings.</summary>
internal static partial class ConfSyntax
{
    public static bool IsHeader(string line) => AnyHeader().IsMatch(line);

    public static bool IsWorldserverHeader(string line) => WorldserverHeader().IsMatch(line);

    public static bool TryParseSetting(string line, out string key, out string value)
    {
        var m = Setting().Match(line);
        key = m.Groups[1].Value;
        value = m.Groups[2].Value;
        return m.Success;
    }

    /// <summary>Index of <paramref name="key"/> in <paramref name="keys"/> (keys are case-insensitive), or -1.</summary>
    public static int IndexOfKey(IReadOnlyList<string> keys, string key)
    {
        for (int i = 0; i < keys.Count; i++)
            if (string.Equals(keys[i], key, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>Index into <paramref name="keys"/> when the line is a setting of one of them, else -1.</summary>
    public static int SettingIndex(string line, IReadOnlyList<string> keys)
        => TryParseSetting(line, out var key, out _) ? IndexOfKey(keys, key) : -1;

    [GeneratedRegex(@"^\s*\[\s*worldserver\s*\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex WorldserverHeader();

    [GeneratedRegex(@"^\s*\[.*\]\s*$")]
    private static partial Regex AnyHeader();

    [GeneratedRegex(@"^\s*([A-Za-z0-9_.]+)\s*=\s*(.*?)\s*$")]
    private static partial Regex Setting();
}
