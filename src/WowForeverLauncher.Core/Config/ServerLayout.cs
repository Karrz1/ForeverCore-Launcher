using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Config;

/// <summary>
/// Where the worldserver's configuration lives: <c>worldserver.conf</c> plus the drop-in folder <c>worldserver.conf.d</c>
/// (files are applied in name order, later files win) and the one drop-in the launcher owns.
/// </summary>
public sealed partial class ServerLayout
{
    public const string DefaultLocalName = "zz-9-local.conf";
    public const string WorldserverConfName = "worldserver.conf";
    public const string ConfDirName = "worldserver.conf.d";

    public string ServerDir { get; }

    /// <summary>The drop-in file the launcher writes its settings to.</summary>
    public string LocalConfPath { get; }

    public ServerLayout(string serverDir, string localName = DefaultLocalName)
    {
        if (!ValidLocalName(localName))
            throw new ArgumentException("The local conf name must be a plain file name ending in .conf.", nameof(localName));
        ServerDir = serverDir;
        LocalConfPath = Path.Combine(ConfDir, localName);
    }

    public string WorldserverConfPath => Path.Combine(ServerDir, WorldserverConfName);

    public string ConfDir => Path.Combine(ServerDir, ConfDirName);

    /// <summary>
    /// Layout of a repack folder: the server is in <c>root/server</c> unless <c>root/config/server-dir.txt</c> names another existing
    /// folder, and <c>root/config/local-conf-name.txt</c> may rename the launcher's drop-in.
    /// </summary>
    public static ServerLayout FromRoot(string root)
    {
        var serverDir = Path.Combine(root, "server");
        if (FirstLine(root, "server-dir.txt") is { } custom)
        {
            var full = Path.IsPathRooted(custom) ? custom : Path.Combine(root, custom);
            if (Directory.Exists(full))
                serverDir = full;
        }
        var name = FirstLine(root, "local-conf-name.txt");
        return new ServerLayout(serverDir, name is not null && ValidLocalName(name) ? name : DefaultLocalName);
    }

    /// <summary>Path of the script that restarts the server when <c>root/config/restart-script.txt</c> names an existing file, else null.</summary>
    public static string? RestartScript(string root)
        => FirstLine(root, "restart-script.txt") is { } path && File.Exists(path) ? path : null;

    /// <summary>worldserver.conf (when it exists) followed by every drop-in, in the order the server applies them.</summary>
    public List<string> ConfFiles()
    {
        var files = new List<string>();
        if (File.Exists(WorldserverConfPath))
            files.Add(WorldserverConfPath);
        try
        {
            var dropIns = Directory.GetFiles(ConfDir, "*.conf", SearchOption.AllDirectories).ToList();
            dropIns.Sort(StringComparer.OrdinalIgnoreCase);
            files.AddRange(dropIns);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return files;
    }

    public bool IsLocalConf(string path)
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

    /// <summary>Windows and macOS (APFS default) file systems ignore case, so another spelling of the local conf path is the same file.</summary>
    internal static StringComparison PathComparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool ValidLocalName(string name) => LocalNamePattern().IsMatch(name);

    private static string? FirstLine(string root, string fileName)
    {
        try
        {
            var path = Path.Combine(root, "config", fileName);
            if (!File.Exists(path))
                return null;
            foreach (var line in File.ReadLines(path))
            {
                var text = line.Trim();
                if (text.Length > 0 && !text.StartsWith('#'))
                    return text;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\.conf$")]
    private static partial Regex LocalNamePattern();
}
