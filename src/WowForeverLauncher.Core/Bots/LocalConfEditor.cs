using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// Edits the launcher's own drop-in (<c>worldserver.conf.d/zz-9-local.conf</c> by default) of a worldserver folder.
/// worldserver.conf comes first, then every *.conf in the drop-in folder in name order; the last file that sets a key wins.
/// </summary>
public sealed partial class LocalConfEditor : IConfEditor
{
    public const string DefaultLocalName = "zz-9-local.conf";
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly string _serverDir;
    private readonly string _confDir;

    public LocalConfEditor(string serverDir, string localName = DefaultLocalName)
    {
        if (!LocalName().IsMatch(localName))
            throw new ArgumentException("The local conf name must be a plain file name ending in .conf.", nameof(localName));
        _serverDir = serverDir;
        _confDir = Path.Combine(serverDir, "worldserver.conf.d");
        LocalConfPath = Path.Combine(_confDir, localName);
    }

    public string LocalConfPath { get; }

    public IReadOnlyList<string> ReadLocalLines() => File.Exists(LocalConfPath) ? File.ReadAllLines(LocalConfPath) : [];

    public ConfReadResult Read(IReadOnlyList<string> keys)
    {
        var values = new string?[keys.Count];
        string? later = null;
        var passedLocal = false;
        foreach (var file in ConfFiles())
        {
            try
            {
                foreach (var line in FirstSection(File.ReadAllLines(file)))
                {
                    if (Setting().Match(line) is not { Success: true } m)
                        continue;
                    var index = KeyIndex(keys, m.Groups[1].Value);
                    if (index < 0)
                        continue;
                    values[index] = m.Groups[2].Value.Trim('"', ' ');
                    if (passedLocal && later is null)
                        later = file;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            if (IsLocal(file))
                passedLocal = true;
        }
        return new ConfReadResult(values, later);
    }

    public ConfWriteResult SetInPlace(string mark, IReadOnlyList<string> keys, IReadOnlyList<string> values)
    {
        var existing = File.Exists(LocalConfPath) ? File.ReadAllText(LocalConfPath) : null;
        var lines = existing is null ? [] : SplitLines(existing);
        int header = -1, end = lines.Count;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!AnyHeader().IsMatch(lines[i]))
                continue;
            if (header >= 0)
            {
                end = i;
                break;
            }
            if (!WorldserverHeader().IsMatch(lines[i]))
                break;
            header = i;
        }
        if (header < 0)
            return Write(new ConfBlock(mark, "", keys, values));

        var lastAt = Enumerable.Repeat(-1, keys.Count).ToArray();
        for (var i = header + 1; i < end; i++)
            if (Setting().Match(lines[i]) is { Success: true } m && KeyIndex(keys, m.Groups[1].Value) is var k and >= 0)
                lastAt[k] = i;

        var tidied = 0;
        var touched = false;
        for (var i = header + 1; i < end; i++)
        {
            if (Setting().Match(lines[i]) is not { Success: true } m)
                continue;
            var k = KeyIndex(keys, m.Groups[1].Value);
            if (k < 0)
                continue;
            if (lastAt[k] != i)
            {
                lines[i] = $"# {lines[i].Trim()}   (set again further down; the later line is used)";
                tidied++;
            }
            else
            {
                lines[i] = $"{keys[k]} = {values[k]}";
            }
            touched = true;
        }
        if (touched)
        {
            Backup(LocalConfPath, overwrite: true);
            WriteLines(LocalConfPath, lines, NewlineOf(existing!));
        }
        var laterOff = TurnOffLater(keys).ToList();
        var missing = Enumerable.Range(0, keys.Count).Where(i => lastAt[i] < 0).ToList();
        if (missing.Count > 0)
        {
            var added = Write(new ConfBlock(mark, "", missing.Select(i => keys[i]).ToList(), missing.Select(i => values[i]).ToList()));
            tidied += added.Tidied;
            laterOff.AddRange(added.LaterOff.Where(f => !laterOff.Contains(f)));
        }
        return new ConfWriteResult(tidied, laterOff);
    }

    public string? RemoveBlock(string mark, IReadOnlyList<string> keys)
    {
        if (!File.Exists(LocalConfPath))
            return null;
        var text = File.ReadAllText(LocalConfPath);
        var lines = SplitLines(text);
        var start = lines.FindIndex(l => l.StartsWith(mark, StringComparison.Ordinal));
        if (start < 0)
            return null;
        var first = lines[start];
        var stop = start + 1;
        while (stop < lines.Count && Setting().Match(lines[stop]) is { Success: true } m && KeyIndex(keys, m.Groups[1].Value) >= 0)
            stop++;
        Backup(LocalConfPath, overwrite: true);
        lines.RemoveRange(start, stop - start);
        WriteLines(LocalConfPath, lines, NewlineOf(text));
        return first;
    }

    public IReadOnlyList<string> OwnLines(string mark, IReadOnlyList<string> keys)
    {
        var own = new List<string>();
        if (!File.Exists(LocalConfPath))
            return own;
        var inBlock = false;
        var headers = 0;
        foreach (var line in File.ReadAllLines(LocalConfPath))
        {
            if (AnyHeader().IsMatch(line))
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
            var m = Setting().Match(line);
            var isKey = m.Success && KeyIndex(keys, m.Groups[1].Value) >= 0;
            if (inBlock && isKey)
                continue;
            inBlock = false;
            if (isKey)
                own.Add($"{m.Groups[1].Value} = {m.Groups[2].Value}");
        }
        return own;
    }

    public ConfWriteResult Write(ConfBlock block)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LocalConfPath)!);
        var existing = File.Exists(LocalConfPath) ? File.ReadAllText(LocalConfPath) : null;
        var lines = existing is null ? [] : SplitLines(existing);
        if (existing is not null)
            Backup(LocalConfPath, overwrite: true);

        var tidied = 0;
        int insertAt = -1, dropAt = -1;
        for (var i = 0; i < lines.Count;)
        {
            var m = Setting().Match(lines[i]);
            var ours = (m.Success && KeyIndex(block.Keys, m.Groups[1].Value) >= 0) || lines[i].StartsWith(block.Mark, StringComparison.Ordinal);
            var obsolete = (m.Success && KeyIndex(block.Drop, m.Groups[1].Value) >= 0) || block.OldMarks.Any(o => lines[i].StartsWith(o, StringComparison.Ordinal));
            if (!ours && !obsolete)
            {
                i++;
                continue;
            }
            if (ours && insertAt < 0)
                insertAt = i;
            if (!ours && dropAt < 0)
                dropAt = i;
            lines.RemoveAt(i);
        }
        if (insertAt < 0)
            insertAt = dropAt;

        var header = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!WorldserverHeader().IsMatch(lines[i]))
                continue;
            if (header < 0)
            {
                header = i;
                continue;
            }
            lines[i] = $"# {lines[i].Trim()}   (a second one stops the server; turned off by the launcher)";
            tidied++;
        }
        if (header < 0)
        {
            lines.Insert(0, "[worldserver]");
            if (lines.Count == 1)
                lines.Add("# Your own settings. Anything here overrides the realm settings and survives updates.");
            header = 0;
            if (insertAt >= 0)
                insertAt++;
        }
        if (insertAt <= header)
            insertAt = -1;
        for (var i = header + 1; insertAt >= 0 && i < insertAt && i < lines.Count; i++)
            if (AnyHeader().IsMatch(lines[i]))
                insertAt = -1; // the old spot lies in another section: put the block right under [worldserver]

        var lastAt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = header + 1; i < lines.Count && !AnyHeader().IsMatch(lines[i]); i++)
            if (Setting().Match(lines[i]) is { Success: true } m)
                lastAt[m.Groups[1].Value] = i;
        for (var i = header + 1; i < lines.Count && !AnyHeader().IsMatch(lines[i]); i++)
            if (Setting().Match(lines[i]) is { Success: true } m && lastAt[m.Groups[1].Value] != i)
            {
                lines[i] = $"# {lines[i].Trim()}   (set again further down; the later line is used)";
                tidied++;
            }

        var written = new List<string> { block.Mark + block.Note };
        for (var i = 0; i < block.Keys.Count; i++)
            written.Add($"{block.Keys[i]} = {block.Values[i]}");
        lines.InsertRange(insertAt >= 0 && insertAt <= lines.Count ? insertAt : header + 1, written);
        WriteLines(LocalConfPath, lines, existing is null ? Environment.NewLine : NewlineOf(existing));
        return new ConfWriteResult(tidied, TurnOffLater([.. block.Keys, .. block.Drop]));
    }

    private List<string> ConfFiles()
    {
        var files = new List<string>();
        var main = Path.Combine(_serverDir, "worldserver.conf");
        if (File.Exists(main))
            files.Add(main);
        try
        {
            var dropIns = Directory.GetFiles(_confDir, "*.conf", SearchOption.AllDirectories).ToList();
            dropIns.Sort(StringComparer.OrdinalIgnoreCase);
            files.AddRange(dropIns);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return files;
    }

    private bool IsLocal(string path)
    {
        try
        {
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(LocalConfPath), PathComparison);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(path, LocalConfPath, PathComparison);
        }
    }

    private List<string> LaterFiles(IReadOnlyList<string> keys)
    {
        var later = new List<string>();
        var passedLocal = false;
        foreach (var file in ConfFiles())
        {
            if (IsLocal(file))
            {
                passedLocal = true;
                continue;
            }
            if (!passedLocal)
                continue;
            try
            {
                if (FirstSection(File.ReadAllLines(file)).Any(l => Setting().Match(l) is { Success: true } m && KeyIndex(keys, m.Groups[1].Value) >= 0))
                    later.Add(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return later;
    }

    private List<string> TurnOffLater(IReadOnlyList<string> keys)
    {
        var turnedOff = new List<string>();
        var localName = Path.GetFileName(LocalConfPath);
        foreach (var file in LaterFiles(keys))
        {
            var text = File.ReadAllText(file);
            var lines = SplitLines(text);
            var changed = false;
            for (var i = 0; i < lines.Count; i++)
            {
                if (Setting().Match(lines[i]) is { Success: true } m && KeyIndex(keys, m.Groups[1].Value) >= 0)
                {
                    lines[i] = $"# {lines[i].Trim()}   (turned off by the launcher: {localName} holds this setting; choose in the launcher)";
                    changed = true;
                }
            }
            if (!changed)
                continue;
            Backup(file, overwrite: false);
            WriteLines(file, lines, NewlineOf(text));
            turnedOff.Add(Path.GetFileName(file));
        }
        return turnedOff;
    }

    /// <summary>Only the first section counts: a second [header] starts something the server's settings do not read here.</summary>
    private static IEnumerable<string> FirstSection(IEnumerable<string> lines)
    {
        var headers = 0;
        foreach (var line in lines)
        {
            if (AnyHeader().IsMatch(line))
            {
                if (++headers > 1)
                    yield break;
                continue;
            }
            yield return line;
        }
    }

    private static int KeyIndex(IReadOnlyList<string> keys, string key)
    {
        for (var i = 0; i < keys.Count; i++)
            if (string.Equals(keys[i], key, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    private static List<string> SplitLines(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static string NewlineOf(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : text.Contains('\n') ? "\n" : Environment.NewLine;

    private static void WriteLines(string path, IEnumerable<string> lines, string newline)
        => File.WriteAllText(path, string.Join(newline, lines) + newline, Utf8);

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

    [GeneratedRegex(@"^\s*\[\s*worldserver\s*\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex WorldserverHeader();

    [GeneratedRegex(@"^\s*\[.*\]\s*$")]
    private static partial Regex AnyHeader();

    [GeneratedRegex(@"^\s*([A-Za-z0-9_.]+)\s*=\s*(.*?)\s*$")]
    private static partial Regex Setting();

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\.conf$")]
    private static partial Regex LocalName();
}
