using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Client;

/// <summary>What a server package on this machine says about client builds: the realm's build, its version, and the extra builds bnetserver lets in.</summary>
public static partial class ServerBuildSource
{
    private static IEnumerable<string> AuthUpdates(string root)
    {
        var dir = Path.Combine(root, "sql", "custom", "auth");
        if (!Directory.Exists(dir))
            return [];
        var files = Directory.GetFiles(dir, "*.sql");
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }

    /// <summary>The newest <c>SET gamebuild=N</c> in the shipped auth updates: the build the realm was set to.</summary>
    public static string? RealmBuild(string root)
    {
        string? result = null;
        foreach (var file in AuthUpdates(root))
        {
            var matches = GameBuild().Matches(File.ReadAllText(file));
            if (matches.Count > 0)
                result = matches[^1].Groups[1].Value;
        }
        return result;
    }

    /// <summary>The version (major.minor.bugfix) of <paramref name="realm"/>, from the newest build_info row of the auth updates.</summary>
    public static string? RealmVersion(string root, string? realm)
    {
        if (realm is null)
            return null;
        string? result = null;
        var row = new Regex(@"\(\s*" + Regex.Escape(realm) + @"\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,");
        foreach (var file in AuthUpdates(root))
        {
            var matches = row.Matches(File.ReadAllText(file));
            if (matches.Count > 0)
            {
                var g = matches[^1].Groups;
                result = $"{g[1].Value}.{g[2].Value}.{g[3].Value}";
            }
        }
        return result;
    }

    /// <summary>The realm build, then every <c>Realm.AlsoAcceptBuilds</c> of server/bnetserver.conf.</summary>
    public static IReadOnlyList<string> ServerBuilds(string root)
    {
        var list = new List<string>();
        try
        {
            if (RealmBuild(root) is { } realm)
                list.Add(realm);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        try
        {
            foreach (var line in File.ReadAllLines(Path.Combine(root, "server", "bnetserver.conf")))
            {
                var m = AlsoAccept().Match(line);
                if (!m.Success)
                    continue;
                foreach (var part in m.Groups[1].Value.Split(','))
                {
                    var t = part.Trim();
                    if (t.Length > 0 && t.All(char.IsAsciiDigit) && !list.Contains(t))
                        list.Add(t);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return list;
    }

    [GeneratedRegex(@"(?i)SET\s+`?gamebuild`?\s*=\s*(\d+)")]
    private static partial Regex GameBuild();

    [GeneratedRegex(@"^\s*Realm\.AlsoAcceptBuilds\s*=\s*""?([\d,\s]*)""?")]
    private static partial Regex AlsoAccept();
}
