using System.Text.Json;
using System.Text.Json.Serialization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Server;

public readonly record struct ServerPorts(int Login, int Rest, int World);

/// <summary>Where the native servers live and how they are started. Stored next to settings.json as server-settings.json.</summary>
public sealed class ServerSettings
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    /// <summary>Folder with the server binaries; it is also the working directory because certificate paths in the conf files are relative.</summary>
    public string ServerDir { get; set; } = "";
    public string LoginBinary { get; set; } = "bnetserver" + Exe;
    public string WorldBinary { get; set; } = "worldserver" + Exe;
    public string LoginConf { get; set; } = "bnetserver.conf";
    public string WorldConf { get; set; } = "worldserver.conf";
    /// <summary>Overrides the LogsDir of the conf files. Empty: LogsDir from worldserver.conf, else "logs" in the server folder.</summary>
    public string LogsDir { get; set; } = "";

    /// <summary>The first start applies database updates and can take many minutes.</summary>
    public int WorldStartTimeoutSeconds { get; set; } = 1800;
    public int LoginStartTimeoutSeconds { get; set; } = 60;
    /// <summary>Saving every character can take minutes with many bots; only after this long is the world server killed.</summary>
    public int WorldStopTimeoutSeconds { get; set; } = 600;
    public int LoginStopTimeoutSeconds { get; set; } = 60;
    public int AutoRestartDelaySeconds { get; set; } = 15;

    // worked out from the fields above, never stored
    [JsonIgnore]
    public string LoginBinaryPath => Resolve(LoginBinary);
    [JsonIgnore]
    public string WorldBinaryPath => Resolve(WorldBinary);
    [JsonIgnore]
    public string LoginConfPath => Resolve(LoginConf);
    [JsonIgnore]
    public string WorldConfPath => Resolve(WorldConf);

    public string ResolveLogsDir()
    {
        if (LogsDir.Length > 0)
            return Resolve(LogsDir);
        var fromConf = ServerConfFile.Load(WorldConfPath).Get("LogsDir");
        return Resolve(fromConf is { Length: > 0 } ? fromConf : "logs");
    }

    public string BinaryPath(ServerRole role) => role == ServerRole.World ? WorldBinaryPath : LoginBinaryPath;
    public string ConfPath(ServerRole role) => role == ServerRole.World ? WorldConfPath : LoginConfPath;

    /// <summary>
    /// Command line of a server: its conf file and, when it exists, the conf.d folder next to it. The servers only look for that folder
    /// at the path they were built with (/usr/local/etc/...), so without --config-dir settings in it would be ignored.
    /// </summary>
    public IReadOnlyList<string> Arguments(ServerRole role)
    {
        var conf = ConfPath(role);
        var args = new List<string> { "-c", conf };
        if (Directory.Exists(conf + ".d"))
        {
            args.Add("--config-dir");
            args.Add(conf + ".d");
        }
        return args;
    }

    /// <summary>The log the server itself writes (Server.log / Bnet.log).</summary>
    public string LogFilePath(ServerRole role) => Path.Combine(ResolveLogsDir(), role == ServerRole.World ? "Server.log" : "Bnet.log");

    /// <summary>What the process prints to its console; the only place where errors from before logging starts show up.</summary>
    public string ConsoleLogPath(ServerRole role) =>
        Path.Combine(ResolveLogsDir(), (role == ServerRole.World ? "worldserver" : "bnetserver") + ".console.log");

    /// <summary>Ports as the conf files set them (the servers' own defaults when a conf does not).</summary>
    public ServerPorts ResolvePorts()
    {
        var login = ServerConfFile.Load(LoginConfPath);
        var world = ServerConfFile.Load(WorldConfPath);
        return new ServerPorts(
            login.GetInt("BattlenetPort", ServerConfFile.DefaultLoginPort),
            login.GetInt("LoginREST.Port", ServerConfFile.DefaultRestPort),
            world.GetInt("WorldServerPort", ServerConfFile.DefaultWorldPort));
    }

    // a ServerDir that is not fully qualified (a "/srv/wow" read on Windows, a relative folder) is made full first: GetFullPath with a
    // base path throws on one
    private string Resolve(string path) => Path.GetFullPath(path, ServerDir.Length > 0 ? Path.GetFullPath(ServerDir) : Directory.GetCurrentDirectory());

    /// <summary>Null when the folder holds both servers and their conf files, else a message for the player.</summary>
    public string? Validate()
    {
        if (ServerDir.Length == 0)
            return "Choose the server folder.";
        if (!Directory.Exists(ServerDir))
            return $"The server folder \"{ServerDir}\" does not exist.";
        foreach (var file in new[] { LoginBinaryPath, WorldBinaryPath })
            if (!File.Exists(file))
                return $"{Path.GetFileName(file)} was not found in \"{ServerDir}\".";
        foreach (var file in new[] { LoginConfPath, WorldConfPath })
            if (!File.Exists(file))
                return $"{Path.GetFileName(file)} was not found in \"{ServerDir}\". The package's Install (Install.command on a Mac) makes it: run it once.";
        return null;
    }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(LauncherSettings.DefaultPath)!, "server-settings.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    /// Settings from <paramref name="path"/> (the default file when null). With the default file and no server folder saved, the
    /// "server" folder next to the launcher program is used when it holds both servers: the package keeps the launcher in its main folder
    /// and the servers in server/, so a package that was just installed shows its own servers without any setup.
    /// </summary>
    public static ServerSettings Load(string? path = null)
    {
        var useDefault = path is null;
        path ??= DefaultPath;
        var settings = new ServerSettings();
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(path), Options) is { } s)
                settings = s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        if (useDefault && (settings.ServerDir.Length == 0 || !Directory.Exists(settings.ServerDir)) && SiblingServerDir(Environment.ProcessPath) is { } beside)
            settings.ServerDir = beside;
        return settings;
    }

    /// <summary>
    /// The server folder for a folder the player picked: the folder itself when it holds both server programs, else its "server" folder, or the
    /// "server" folder of its only subfolder (a zip unpacked into a folder of its own name). Players picked the folder they unpacked the
    /// package into, which holds the servers one level down, and were told bnetserver.exe was missing (players, 0.1.37.4).
    /// Returns <paramref name="picked"/> unchanged when none of these holds the servers.
    /// </summary>
    public static string ServerFolderFrom(string picked)
    {
        if (string.IsNullOrWhiteSpace(picked))
            return picked;
        var defaults = new ServerSettings();
        bool HasServers(string dir) => File.Exists(Path.Combine(dir, defaults.LoginBinary)) && File.Exists(Path.Combine(dir, defaults.WorldBinary));
        try
        {
            var dir = picked.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (dir.Length == 0 || !Directory.Exists(dir) || HasServers(dir))
                return picked;
            if (HasServers(Path.Combine(dir, "server")))
                return Path.Combine(dir, "server");
            var subs = Directory.GetDirectories(dir);
            if (subs.Length == 1 && HasServers(Path.Combine(subs[0], "server")))
                return Path.Combine(subs[0], "server");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return picked;
    }

    /// <summary>
    /// The "server" folder beside <paramref name="programPath"/>, or null when it does not hold the login and world server programs.
    /// Inside a macOS app bundle (<c>X.app/Contents/MacOS/program</c>) the folder beside the bundle is used.
    /// </summary>
    public static string? SiblingServerDir(string? programPath)
    {
        if (string.IsNullOrEmpty(programPath) || Path.GetDirectoryName(programPath) is not { Length: > 0 } home)
            return null;
        var defaults = new ServerSettings();
        string? Holding(string folder)
        {
            var dir = Path.Combine(folder, "server");
            return File.Exists(Path.Combine(dir, defaults.LoginBinary)) && File.Exists(Path.Combine(dir, defaults.WorldBinary)) ? dir : null;
        }
        if (Holding(home) is { } found)
            return found;
        // .../X.app/Contents/MacOS -> the folder that holds X.app
        var macOs = new DirectoryInfo(home);
        if (macOs.Name == "MacOS" && macOs.Parent is { Name: "Contents" } contents && contents.Parent is { Extension: ".app" } bundle && bundle.Parent is { } outside)
            return Holding(outside.FullName);
        return null;
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }

    [JsonIgnore]
    public bool IsConfigured => ServerDir.Length > 0;
}
