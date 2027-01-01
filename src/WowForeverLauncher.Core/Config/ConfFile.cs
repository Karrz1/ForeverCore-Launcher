using System.Text;

namespace WowForeverLauncher.Core.Config;

/// <summary>Effective values of some keys across all worldserver conf files.</summary>
/// <param name="Values">One entry per requested key, null when no file sets it.</param>
/// <param name="OverriddenBy">The first file applied after the launcher's own drop-in that sets one of the keys (so the launcher's value is not what the server uses), else null.</param>
public sealed record ConfValues(string?[] Values, string? OverriddenBy);

/// <summary>What a write changed besides the launcher's own drop-in.</summary>
/// <param name="DisabledLines">Lines commented out in the launcher's drop-in because another line sets the same key (or a second [worldserver] header).</param>
/// <param name="LaterFilesOff">Names of later drop-ins in which the launcher commented out a setting that would override its own.</param>
public sealed record ConfChange(int DisabledLines, IReadOnlyList<string> LaterFilesOff);

/// <summary>
/// The launcher's own drop-in (<c>worldserver.conf.d/zz-9-local.conf</c>): reads effective values from every conf file and edits
/// only that drop-in. Files applied after it that set the same key are commented out (a .bak copy is kept) or reported.
/// </summary>
public sealed class ConfFile(ServerLayout layout)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public ServerLayout Layout { get; } = layout;

    /// <summary>Reads the effective value of each key: the last conf file in the server's order that sets it wins.</summary>
    public ConfValues Read(IReadOnlyList<string> keys)
    {
        var values = new string?[keys.Count];
        string? overriddenBy = null;
        bool afterLocal = false;
        foreach (var file in Layout.ConfFiles())
        {
            bool isLocal = Layout.IsLocalConf(file);
            if (TryReadLines(file) is { } lines && ConfEditor.ReadValues(lines, keys, values) && afterLocal)
                overriddenBy ??= file;
            if (isLocal)
                afterLocal = true;
        }
        return new ConfValues(values, overriddenBy);
    }

    /// <summary>Conf files applied after the launcher's drop-in that set one of the keys.</summary>
    public List<string> Later(IReadOnlyList<string> keys)
    {
        var later = new List<string>();
        bool afterLocal = false;
        foreach (var file in Layout.ConfFiles())
        {
            if (Layout.IsLocalConf(file))
                afterLocal = true;
            else if (afterLocal && TryReadLines(file) is { } lines && ConfEditor.SetsAnyKey(lines, keys))
                later.Add(file);
        }
        return later;
    }

    /// <summary>
    /// Writes (or rewrites) the block started by <paramref name="mark"/> with the given settings in the drop-in. <paramref name="drop"/> keys and
    /// <paramref name="oldMarks"/> blocks of earlier launcher versions are removed.
    /// </summary>
    public ConfChange Write(string mark, string note, IReadOnlyList<string> keys, IReadOnlyList<string> values,
        IReadOnlyList<string>? drop = null, IReadOnlyList<string>? oldMarks = null)
    {
        drop ??= [];
        var path = Layout.LocalConfPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var lines = new List<string>();
        var newline = Environment.NewLine;
        if (File.Exists(path))
        {
            lines.AddRange(File.ReadAllLines(path));
            newline = DetectNewline(path);
            Backup(path, overwrite: true);
        }
        int disabled = ConfEditor.WriteBlock(lines, mark, note, keys, values, drop, oldMarks ?? []);
        SaveLines(path, lines, newline);
        return new ConfChange(disabled, TurnOffLater([.. keys, .. drop]));
    }

    /// <summary>
    /// Sets keys where the drop-in already has them, so a setting keeps its place in the player's own file. Keys the file lacks are
    /// added as a block started by <paramref name="mark"/>.
    /// </summary>
    public ConfChange SetInPlace(string mark, IReadOnlyList<string> keys, IReadOnlyList<string> values)
    {
        var path = Layout.LocalConfPath;
        var lines = File.Exists(path) ? new List<string>(File.ReadAllLines(path)) : [];
        var edit = ConfEditor.SetInPlace(lines, keys, values);
        if (!edit.SectionFound)
            return Write(mark, "", keys, values);

        if (edit.Changed)
        {
            Backup(path, overwrite: true);
            SaveLines(path, lines, DetectNewline(path));
        }
        var laterOff = TurnOffLater(keys);
        int disabled = edit.Disabled;
        if (edit.Missing.Count > 0)
        {
            var added = Write(mark, "", edit.Missing.Select(m => m.Key).ToList(), edit.Missing.Select(m => m.Value).ToList());
            disabled += added.DisabledLines;
            foreach (var name in added.LaterFilesOff)
                if (!laterOff.Contains(name))
                    laterOff.Add(name);
        }
        return new ConfChange(disabled, laterOff);
    }

    /// <summary>
    /// When a later file overrides one of the keys, copies the effective values of all keys that are set anywhere into the drop-in
    /// (mark block) and turns the later lines off. Returns the later files turned off; nothing happens when nothing overrides.
    /// </summary>
    public IReadOnlyList<string> Adopt(string mark, Func<string?[], string> note, IReadOnlyList<string> keys)
    {
        var read = Read(keys);
        if (read.OverriddenBy is null)
            return [];
        var setKeys = new List<string>();
        var setValues = new List<string>();
        for (int i = 0; i < keys.Count; i++)
        {
            if (read.Values[i] is not { } value)
                continue;
            setKeys.Add(keys[i]);
            setValues.Add(value);
        }
        return Write(mark, note(read.Values), setKeys, setValues).LaterFilesOff;
    }

    /// <summary>Removes the block started by <paramref name="mark"/>; returns its mark line, or null when there was none.</summary>
    public string? RemoveBlock(string mark, IReadOnlyList<string> keys)
    {
        var path = Layout.LocalConfPath;
        if (!File.Exists(path))
            return null;
        var lines = new List<string>(File.ReadAllLines(path));
        var removed = ConfEditor.RemoveBlock(lines, mark, keys);
        if (removed is null)
            return null;
        Backup(path, overwrite: true);
        SaveLines(path, lines, DetectNewline(path));
        return removed;
    }

    /// <summary>Hand-written lines of <paramref name="keys"/> in the drop-in, outside the block started by <paramref name="mark"/>.</summary>
    public List<string> OwnLines(string mark, IReadOnlyList<string> keys)
        => File.Exists(Layout.LocalConfPath) ? ConfEditor.OwnLines(File.ReadAllLines(Layout.LocalConfPath), mark, keys) : [];

    private List<string> TurnOffLater(IReadOnlyList<string> keys)
    {
        var localName = Path.GetFileName(Layout.LocalConfPath);
        var turnedOff = new List<string>();
        foreach (var file in Later(keys))
        {
            var lines = File.ReadAllLines(file);
            if (!ConfEditor.TurnOff(lines, keys, localName))
                continue;
            Backup(file, overwrite: false);
            SaveLines(file, lines, DetectNewline(file));
            turnedOff.Add(Path.GetFileName(file));
        }
        return turnedOff;
    }

    private static string[]? TryReadLines(string path)
    {
        try
        {
            return File.ReadAllLines(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Backup(string path, bool overwrite)
    {
        try
        {
            if (overwrite || !File.Exists(path + ".bak"))
                File.Copy(path, path + ".bak", overwrite);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The line ending the file already uses, so an edit does not turn a whole Windows file into a diff.</summary>
    private static string DetectNewline(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            for (int c = reader.Read(); c >= 0; c = reader.Read())
            {
                if (c == '\n')
                    return "\n";
                if (c == '\r')
                    return reader.Peek() == '\n' ? "\r\n" : "\r";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return Environment.NewLine;
    }

    private static void SaveLines(string path, IEnumerable<string> lines, string newline)
        => File.WriteAllText(path, string.Join(newline, lines) + newline, Utf8);
}
