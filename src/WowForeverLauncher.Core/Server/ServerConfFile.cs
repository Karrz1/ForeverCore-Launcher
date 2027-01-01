namespace WowForeverLauncher.Core.Server;

/// <summary>
/// Key/value view of a TrinityCore conf file plus its "&lt;file&gt;.d" folder. Later files override earlier ones, as the server does:
/// the main file first, then the *.conf files of the folder in name order.
/// </summary>
public sealed class ServerConfFile
{
    public const int DefaultLoginPort = 1119;
    public const int DefaultRestPort = 8081;
    public const int DefaultWorldPort = 8085;

    private readonly Dictionary<string, string> _values;

    private ServerConfFile(Dictionary<string, string> values) => _values = values;

    // The status polls read worldserver.conf (about 4,000 lines) and bnetserver.conf every 2-3 s, from the main window, the Server tab and the
    // server window. A file set that has not changed since the last read (same files, sizes and times) gives the same values again.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Stamp, ServerConfFile File)> Cache =
        new(StringComparer.Ordinal);

    public static ServerConfFile Load(string confPath)
    {
        var stamp = Stamp(confPath);
        if (stamp is not null && Cache.TryGetValue(confPath, out var cached) && cached.Stamp == stamp)
            return cached.File;
        var loaded = LoadFiles(confPath);
        if (stamp is not null)
            Cache[confPath] = (stamp, loaded);
        return loaded;
    }

    /// <summary>The conf file and its .d folder's files with their sizes and write times; null when they cannot be read or one was written in
    /// the last 2 s (no caching then: a file system keeps write times to a few ms at best, so two quick same-size writes could share one).</summary>
    private static string? Stamp(string confPath)
    {
        try
        {
            var parts = new System.Text.StringBuilder();
            var settled = DateTime.UtcNow.AddSeconds(-2);
            var fresh = false;
            void Add(string file)
            {
                var info = new FileInfo(file);
                fresh |= info.Exists && info.LastWriteTimeUtc > settled;
                parts.Append(file).Append('|').Append(info.Exists ? info.Length : -1).Append('|')
                    .Append(info.Exists ? info.LastWriteTimeUtc.Ticks : 0).Append('\n');
            }
            Add(confPath);
            var dir = confPath + ".d";
            if (Directory.Exists(dir))
                foreach (var file in Directory.EnumerateFiles(dir, "*.conf").Order(StringComparer.Ordinal))
                    Add(file);
            return fresh ? null : parts.ToString();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static ServerConfFile LoadFiles(string confPath)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Read(confPath, values);
        var dir = confPath + ".d";
        if (Directory.Exists(dir))
            foreach (var file in Directory.EnumerateFiles(dir, "*.conf").Order(StringComparer.Ordinal))
                Read(file, values);
        return new ServerConfFile(values);
    }

    public static ServerConfFile Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        ParseInto(text.Split('\n'), values);
        return new ServerConfFile(values);
    }

    private static void Read(string path, Dictionary<string, string> values)
    {
        try
        {
            ParseInto(File.ReadAllLines(path), values);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void ParseInto(IEnumerable<string> lines, Dictionary<string, string> values)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or '[')
                continue;
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                value = value[1..^1];
            values[line[..eq].Trim()] = value;
        }
    }

    public string? Get(string key) => _values.GetValueOrDefault(key);

    public int GetInt(string key, int fallback) => int.TryParse(Get(key), out var v) ? v : fallback;

    /// <summary>Host and port of LoginDatabaseInfo ("host;port;user;password;database"); null when absent or malformed.</summary>
    public (string Host, int Port)? DatabaseEndpoint()
    {
        var parts = Get("LoginDatabaseInfo")?.Split(';');
        return parts is { Length: >= 2 } && int.TryParse(parts[1], out var port) ? (parts[0], port) : null;
    }
}
