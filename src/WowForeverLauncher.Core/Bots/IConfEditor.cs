namespace WowForeverLauncher.Core.Bots;

/// <param name="Values">One entry per requested key: the effective value (quotes stripped), null when no file sets it.</param>
/// <param name="LaterFile">A file read after the launcher's own conf that sets one of the keys too, and so wins; null when none does.</param>
public sealed record ConfReadResult(string?[] Values, string? LaterFile);

/// <param name="Tidied">Lines that would have stopped the server (duplicate keys, a second [worldserver]) and were commented out.</param>
/// <param name="LaterOff">Names of later files whose copy of the same keys was commented out so the launcher's value wins.</param>
public sealed record ConfWriteResult(int Tidied, IReadOnlyList<string> LaterOff);

/// <summary>A block of settings the launcher owns in its conf file, found again later by its first-line <paramref name="Mark"/>.</summary>
/// <param name="Drop">Keys of older versions to remove from the file.</param>
/// <param name="OldMarks">Comment lines of older versions to remove.</param>
public sealed record ConfBlock(string Mark, string Note, IReadOnlyList<string> Keys, IReadOnlyList<string> Values)
{
    public IReadOnlyList<string> Drop { get; init; } = [];
    public IReadOnlyList<string> OldMarks { get; init; } = [];
}

/// <summary>
/// The server's configuration as the AI bots, bot count and realm type settings need it: one launcher-owned drop-in conf
/// that overrides the realm settings. <see cref="LocalConfEditor"/> is the implementation for the worldserver.conf.d layout.
/// </summary>
public interface IConfEditor
{
    string LocalConfPath { get; }

    ConfReadResult Read(IReadOnlyList<string> keys);

    /// <summary>Replaces the block (and the same keys anywhere in the file) with the new one, then turns the keys off in later files.</summary>
    ConfWriteResult Write(ConfBlock block);

    /// <summary>Changes the keys where they already are in the file (keeping the block they sit in); appends the missing ones.</summary>
    ConfWriteResult SetInPlace(string mark, IReadOnlyList<string> keys, IReadOnlyList<string> values);

    /// <summary>Removes the block that starts with <paramref name="mark"/>; returns its first line, or null when there was none.</summary>
    string? RemoveBlock(string mark, IReadOnlyList<string> keys);

    /// <summary>The player's own <c>key = value</c> lines for these keys: those that are not part of the launcher's block.</summary>
    IReadOnlyList<string> OwnLines(string mark, IReadOnlyList<string> keys);

    /// <summary>Lines of the launcher's conf file; empty when it does not exist yet.</summary>
    IReadOnlyList<string> ReadLocalLines();
}

public static class ConfEditorExtensions
{
    /// <summary>
    /// When a later file sets keys, the launcher's block does not win. Moves the effective values into the launcher's block and turns the
    /// later lines off, so nothing changes for the server. Returns the files that were changed.
    /// </summary>
    public static IReadOnlyList<string> Adopt(this IConfEditor conf, string mark, Func<string?[], string> note, IReadOnlyList<string> keys)
    {
        var read = conf.Read(keys);
        if (read.LaterFile is null)
            return [];
        var present = Enumerable.Range(0, keys.Count).Where(i => read.Values[i] is not null).ToList();
        return conf.Write(new ConfBlock(mark, note(read.Values), present.Select(i => keys[i]).ToList(), present.Select(i => read.Values[i]!).ToList())).LaterOff;
    }
}
