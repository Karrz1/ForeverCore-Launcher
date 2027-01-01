using Avalonia.Controls;

namespace WowForeverLauncher.App.Skin;

/// <summary>Keeps a log box at its last line.</summary>
public static class LogScroll
{
    /// <summary>
    /// Scrolls <paramref name="box"/> to its last line. TextBox.ScrollToLine throws for a line the box does not have, which an empty log
    /// (the MySQL window with no log yet, 0.1.39 tests) or a line number counted from the text instead of the box's own lines gives; the
    /// box's own line count is used, and a box that has not laid out its lines yet is left as it is.
    /// </summary>
    public static void ToEnd(TextBox box)
    {
        var lines = box.GetLineCount();
        if (lines > 0)
            box.ScrollToLine(lines - 1);
    }
}
