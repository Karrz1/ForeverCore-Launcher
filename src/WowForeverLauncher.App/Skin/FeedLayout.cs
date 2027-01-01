using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.App.Skin;

internal static class FeedLayout
{
    // Logical units in the shared, scaled page canvas.
    public const double BodySize = 9;
    public const double LineHeight = 12;
    private const int WordsPerLine = 10;

    // Each call formats a paragraph or a news summary. Preserve paragraph breaks
    // and list items. The renderer can still wrap an unusually wide word or CJK run.
    private static readonly Regex ListStart = new(@"^(?:[-*+•▪]|\d{1,3}[.)])\s+");
    private static readonly Regex Word = new(@"\S+");

    public static string Wrap(string source)
    {
        var lines = new List<string>();
        var words = new List<string>(WordsPerLine);
        void Flush()
        {
            if (words.Count == 0) return;
            lines.Add(string.Join(" ", words));
            words.Clear();
        }

        foreach (string raw in source.ReplaceLineEndings("\n").Split('\n'))
        {
            string row = raw.Trim();
            if (row.Length == 0)
            {
                Flush();
                if (lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
                continue;
            }
            if (ListStart.IsMatch(row)) Flush();
            foreach (Match token in Word.Matches(row))
            {
                words.Add(token.Value);
                if (words.Count == WordsPerLine) Flush();
            }
        }
        Flush();
        return string.Join("\n", lines).TrimEnd();
    }
}
