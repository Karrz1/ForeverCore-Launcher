namespace WowForeverLauncher.App;

/// <summary>
/// Windows only: GPU drawing (ANGLE on Direct3D) or software drawing. Some trimmed Windows builds stop the launcher while it sets up GPU
/// drawing, with a Windows box that only says "Unknown Hard Error" and nothing in launcher.log (issue #15). The launcher leaves a mark
/// (starting.txt) when it starts and takes it away once its window has been up for a few seconds. A mark that is still there at the next
/// start means that start died before its window was up: from then on the launcher draws in software (software-render.txt), which needs
/// no Direct3D. <c>--software</c> does the same for one start. Deleting software-render.txt tries the GPU again.
/// </summary>
internal static class SafeRender
{
    public const string Flag = "--software";
    public const string MarkName = "starting.txt";
    public const string SoftwareName = "software-render.txt";

    /// <summary>What this start does: draw in software, and the line for launcher.log ("" when nothing changed).</summary>
    public sealed record Choice(bool Software, string Log);

    /// <summary>Decides from the flag and the two files in <paramref name="folder"/>, and writes software-render.txt when a start died.</summary>
    public static Choice Decide(string folder, IReadOnlyCollection<string> args)
    {
        var software = Path.Combine(folder, SoftwareName);
        var mark = Path.Combine(folder, MarkName);
        try
        {
            if (File.Exists(mark) && !File.Exists(software))
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(software, "The launcher's last start ended before its window was up, so it draws in software now. "
                    + "Delete this file to try GPU drawing again.\n");
                return new Choice(true, "The last start ended before the window was up: drawing in software from now on (delete "
                    + $"{software} to try the GPU again).");
            }
            if (File.Exists(software))
                return new Choice(true, $"Drawing in software ({SoftwareName}).");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return args.Contains(Flag) ? new Choice(true, $"Drawing in software ({Flag}).") : new Choice(false, "");
    }

    /// <summary>Leaves the mark; called just before the window is made.</summary>
    public static void Starting(string folder) => Try(() =>
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, MarkName), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
    });

    /// <summary>Takes the mark away: the window has been up for a while, so this start got through the GPU setup.</summary>
    public static void Started(string folder) => Try(() => File.Delete(Path.Combine(folder, MarkName)));

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
