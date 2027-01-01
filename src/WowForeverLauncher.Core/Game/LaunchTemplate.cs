using System.Text;

namespace WowForeverLauncher.Core.Game;

/// <summary>
/// The command that starts the game, as the player configured it: any wrapper tool, container or none at all. Placeholders:
/// <c>{exe}</c> full path, <c>{exeName}</c> file name, <c>{gameDir}</c> game folder, <c>{args}</c> the game's arguments (as separate
/// arguments when it is a whole word, joined with spaces inside a longer word).
/// </summary>
public static class LaunchTemplate
{
    /// <summary>Splits like a shell would for quotes and backslashes, without any expansion.</summary>
    public static List<string> Split(string template)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        bool inWord = false;
        char quote = '\0';
        for (int i = 0; i < template.Length; i++)
        {
            char c = template[i];
            if (quote == '\'')
            {
                if (c == '\'') quote = '\0'; else current.Append(c);
            }
            else if (quote == '"')
            {
                if (c == '"')
                    quote = '\0';
                else if (c == '\\' && i + 1 < template.Length && template[i + 1] is '"' or '\\')
                    current.Append(template[++i]);
                else
                    current.Append(c);
            }
            else if (char.IsWhiteSpace(c))
            {
                if (inWord) { words.Add(current.ToString()); current.Clear(); inWord = false; }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
                inWord = true;
            }
            else if (c == '\\' && i + 1 < template.Length)
            {
                current.Append(template[++i]);
                inWord = true;
            }
            else
            {
                current.Append(c);
                inWord = true;
            }
        }
        if (quote != '\0')
            throw new FormatException("The launch command has an unclosed quote.");
        if (inWord)
            words.Add(current.ToString());
        return words;
    }

    public static string ExpandText(string text, GameLaunch launch) => text
        .Replace("{exe}", launch.ExePath, StringComparison.Ordinal)
        .Replace("{exeName}", launch.ExeName, StringComparison.Ordinal)
        .Replace("{gameDir}", launch.GameDir, StringComparison.Ordinal)
        .Replace("{args}", launch.Arguments, StringComparison.Ordinal);

    /// <summary>Command line as separate arguments: program first. An empty template runs the game executable directly.</summary>
    public static List<string> Expand(string template, GameLaunch launch)
    {
        var gameArgs = launch.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var words = Split(template);
        if (words.Count == 0)
            return [launch.ExePath, .. gameArgs];
        var result = new List<string>();
        foreach (var word in words)
        {
            if (word == "{args}")
                result.AddRange(gameArgs);
            else
                result.Add(ExpandText(word, launch));
        }
        return result;
    }
}
