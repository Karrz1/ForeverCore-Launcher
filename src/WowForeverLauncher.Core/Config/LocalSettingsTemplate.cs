using System.Text;

namespace WowForeverLauncher.Core.Config;

/// <summary>
/// The player's own settings file (<c>worldserver.conf.d/zz-9-local.conf</c>) filled with the settings players change: bots, raids,
/// rates, travel, guilds, hired bots... Every line comes from the package's template (<c>templates/zz-9-local.template</c> or
/// <c>.conf</c>, else the copy built into the launcher), commented out and showing the value the realm uses now. So nothing changes
/// until the player removes a <c>#</c>. A missing file, or the old stub that held only <c>[worldserver]</c> and comments, gets it;
/// a file with any setting of the player's is never touched.
/// </summary>
public static class LocalSettingsTemplate
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public const string ResourceName = "LocalSettingsTemplate.conf";

    /// <summary>The one setting left on (no launcher window writes it), so the file is never a settings file without settings.</summary>
    public const string KeptOn = "SkipCinematics";

    /// <summary>The template text: the package's (beside or above the server folder), else the built-in one; null when neither is there.</summary>
    public static string? Read(string serverDir)
    {
        var full = Path.GetFullPath(serverDir);
        foreach (var root in new[] { Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), full })
        {
            if (string.IsNullOrEmpty(root))
                continue;
            foreach (var name in new[] { "zz-9-local.template", "zz-9-local.conf" })
            {
                var path = Path.Combine(root, "templates", name);
                try
                {
                    if (File.Exists(path))
                        return File.ReadAllText(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        using var stream = typeof(LocalSettingsTemplate).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
            return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>True when the file holds no setting at all (only headers, comments and empty lines): the stub older launchers wrote.</summary>
    public static bool IsStub(IEnumerable<string> lines)
        => !lines.Any(line => ConfSyntax.TryParseSetting(line, out _, out _));

    /// <summary>
    /// The file text: <paramref name="template"/> with every setting commented out and set to the value the realm uses now
    /// (<paramref name="current"/>, by key), else the template's own value.
    /// </summary>
    public static string Build(string template, Func<string, string?> current)
    {
        var output = new List<string>();
        bool headerDone = false, keptOn = false;
        foreach (var raw in template.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line == "#BOTS#")
            {
                output.Add("# The bot numbers (Bots.Reserve, Bots.ActiveCap, Bots.PerZone, Bots.InCity) are set with the launcher's Bots button.");
                continue;
            }
            if (ConfSyntax.IsWorldserverHeader(line) && !headerDone)
            {
                output.Add(line);
                output.Add("# Lines that start with # are off: the realm's own value is used, shown here as it is now.");
                output.Add("# To change one, remove the # in front of it, set the value, save, and restart the server.");
                headerDone = true;
                continue;
            }
            if (ConfSyntax.TryParseSetting(line, out var key, out var value))
            {
                var quoted = value.StartsWith('"');
                var now = current(key);
                var shown = now is null ? value : quoted ? $"\"{now}\"" : now;
                if (string.Equals(key, KeptOn, StringComparison.OrdinalIgnoreCase))
                {
                    // the server stops on a drop-in without any setting, so this one stays on, at the value the realm uses anyway
                    output.Add("# (stays on, at the realm's value: the server will not start with a settings file that sets nothing)");
                    output.Add($"{key} = {shown}");
                    keptOn = true;
                }
                else
                {
                    output.Add($"#{key} = {shown}");
                }
                continue;
            }
            output.Add(line);
        }
        if (!headerDone)
            output.Insert(0, "[worldserver]");
        if (!keptOn)
            output.Add($"{KeptOn} = {current(KeptOn) ?? "0"}");
        while (output.Count > 0 && output[^1].Length == 0)
            output.RemoveAt(output.Count - 1);
        return string.Join("\n", output) + "\n";
    }

    /// <summary>The line that starts the block of settings added to a file the player already had (it is added only once).</summary>
    public const string MissingMark = "# ==== More settings you can change (added by the launcher) ====";

    /// <summary>
    /// The block for a file that already has settings: every template setting <paramref name="isSet"/> says the file does not set,
    /// commented out at the realm's value, under its heading and with its explanation. Empty when nothing is missing.
    /// </summary>
    public static List<string> MissingBlock(string template, Func<string, bool> isSet, Func<string, string?> current)
    {
        var block = new List<string>();
        string? heading = null;
        var notes = new List<string>();
        var headingShown = false;
        var started = false;   // the intro above the first heading is left out
        foreach (var raw in template.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ----", StringComparison.Ordinal))
            {
                heading = line;
                headingShown = false;
                notes.Clear();
                started = true;
                continue;
            }
            if (line == "#BOTS#")
            {
                notes.Clear();   // the notes above it are about the bot numbers, which the Bots button sets
                continue;
            }
            if (!started || ConfSyntax.IsHeader(line))
                continue;
            if (!TryParseAny(line, out var key, out var value, out var wasOff))
            {
                if (line.Length == 0)
                    notes.Clear();
                else if (line.StartsWith('#'))
                    notes.Add(line);
                continue;
            }
            if (isSet(key))
            {
                notes.Clear();
                continue;
            }
            if (!headingShown && heading is not null)
            {
                block.Add("");
                block.Add(heading);
                headingShown = true;
            }
            block.AddRange(notes);
            notes.Clear();
            var now = current(key);
            var shown = now is null || wasOff ? value : value.StartsWith('"') ? $"\"{now}\"" : now;
            block.Add($"#{key} = {shown}");
        }
        if (block.Count == 0)
            return block;
        block.Insert(0, "");
        block.Insert(1, MissingMark);
        block.Insert(2, "# Lines that start with # are off: the realm's own value is used, shown here as it is now.");
        block.Insert(3, "# To change one, remove the # in front of it, set the value, save, and restart the server.");
        return block;
    }

    /// <summary>A setting, on (<c>Key = value</c>) or commented out (<c>#Key = value</c>, no space after the #, so notes are not read as settings).</summary>
    private static bool TryParseAny(string line, out string key, out string value, out bool off)
    {
        off = false;
        if (ConfSyntax.TryParseSetting(line, out key, out value))
            return true;
        var text = line.TrimStart();
        if (text.Length > 1 && text[0] == '#' && text[1] != '#' && !char.IsWhiteSpace(text[1])
            && ConfSyntax.TryParseSetting(text[1..], out key, out value) && key.Any(char.IsLetter))
        {
            off = true;
            return true;
        }
        return false;
    }

    private static bool AppendMissing(ServerLayout layout, string path, string[] mine, string template)
    {
        if (mine.Any(line => line.Trim() == MissingMark))
            return false;
        // only when the file is one [worldserver] section: lines after another section would not be the worldserver's
        if (mine.Count(ConfSyntax.IsHeader) != 1 || !mine.Any(ConfSyntax.IsWorldserverHeader))
            return false;
        // a setting the file has, on or commented out (a file the launcher wrote lists them all commented out), is not added again
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in mine)
            if (TryParseAny(line, out var key, out _, out _))
                set.Add(key);
        var keys = new List<string>();
        foreach (var line in template.Replace("\r\n", "\n").Split('\n'))
            if (TryParseAny(line.TrimEnd(), out var key, out _, out _))
                keys.Add(key);
        var values = new ConfFile(layout).Read(keys).Values;
        string? Current(string key) => ConfSyntax.IndexOfKey(keys, key) is var i and >= 0 ? values[i] : null;
        var block = MissingBlock(template, set.Contains, Current);
        if (block.Count == 0)
            return false;
        var old = File.ReadAllText(path);
        var newline = old.Contains("\r\n") ? "\r\n" : "\n";
        var text2 = old + (old.Length > 0 && !old.EndsWith('\n') ? newline : "") + string.Join(newline, block) + newline;
        File.Copy(path, path + ".bak", overwrite: true);
        File.WriteAllText(path, text2, Utf8);
        return true;
    }

    /// <summary>
    /// Fills the player's file when it is missing or only the old stub (a stub is kept as <c>.bak</c>). A file that already has settings
    /// keeps every line as it is and gets, once, a marked block at the end with the settings it does not have yet (kept as <c>.bak</c> first).
    /// Returns true when it wrote the file.
    /// </summary>
    public static bool EnsureFile(ServerLayout layout)
    {
        var path = layout.LocalConfPath;
        try
        {
            if (Read(layout.ServerDir) is not { } template)
                return false;
            if (File.Exists(path) && File.ReadAllLines(path) is var mine && !IsStub(mine))
                return AppendMissing(layout, path, mine, template);
            var keys = new List<string>();
            foreach (var line in template.Replace("\r\n", "\n").Split('\n'))
                if (ConfSyntax.TryParseSetting(line, out var key, out _))
                    keys.Add(key);
            var values = new ConfFile(layout).Read(keys).Values;
            string? Current(string key) => ConfSyntax.IndexOfKey(keys, key) is var i and >= 0 ? values[i] : null;
            var text = Build(template, Current);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
                File.Copy(path, path + ".bak", overwrite: true);
            File.WriteAllText(path, text, Utf8);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
