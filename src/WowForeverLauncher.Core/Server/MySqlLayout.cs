using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Server;

/// <summary>
/// The MySQL a Bots repack carries: <c>&lt;root&gt;/mysql/bin/mysqld</c>, its settings in <c>&lt;root&gt;/config/my.ini</c> and its data in
/// <c>&lt;root&gt;/mysql-data</c>, next to the <c>server</c> folder. A server folder without them has no MySQL of its own to manage
/// (<see cref="FromServerDir"/> returns null): its database is something the player runs.
/// </summary>
public sealed record MySqlLayout(string Root, string Mysqld, string Admin, string DefaultsFile, string DataDir, string ErrorLog, string StderrLog, int Port)
{
    /// <summary>The port of the repack's MySQL when my.ini does not name one.</summary>
    public const int DefaultPort = 3307;

    /// <summary>The layout beside <paramref name="serverDir"/> (the folder with bnetserver and worldserver); null when there is none.</summary>
    public static MySqlLayout? FromServerDir(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir))
            return null;
        var parent = Path.GetDirectoryName(serverDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return parent is { Length: > 0 } ? FromRoot(parent) : null;
    }

    /// <summary>The layout of the repack folder <paramref name="root"/>; null when mysqld or config/my.ini is missing.</summary>
    public static MySqlLayout? FromRoot(string root)
    {
        var exe = OperatingSystem.IsWindows() ? ".exe" : "";
        var mysqld = Path.Combine(root, "mysql", "bin", "mysqld" + exe);
        var ini = Path.Combine(root, "config", "my.ini");
        if (!File.Exists(mysqld) || !File.Exists(ini))
            return null;

        string text;
        try
        {
            text = File.ReadAllText(ini);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        // The install script reads the first "port =" line; the data folder is the repack's own, wherever an old my.ini says it was.
        var port = Regex.Match(text, @"^\s*port\s*=\s*(\d+)", RegexOptions.Multiline) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var p)
            ? p
            : DefaultPort;
        var data = Path.Combine(root, "mysql-data");
        var log = Regex.Match(text, @"^\s*log_error\s*=\s*(.+?)\s*$", RegexOptions.Multiline) is { Success: true } l && l.Groups[1].Value.Length > 0
            ? l.Groups[1].Value
            : Path.Combine(data, "mysql-error.log");
        return new MySqlLayout(root, mysqld, Path.Combine(root, "mysql", "bin", "mysqladmin" + exe), ini, data, log, Path.Combine(data, "mysqld-stderr.log"), port);
    }
}
