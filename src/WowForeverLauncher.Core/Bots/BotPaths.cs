using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Bots;

/// <summary>Every folder and file the AI bots feature reads or writes.</summary>
public sealed class BotPaths
{
    /// <summary>Launcher-owned folder: python venv, downloaded Ollama, logs, the saved choice.</summary>
    public string HomeDir { get; }
    public string ServerDir { get; }
    /// <summary>Folder holding bot_bridge_ollama.py (and optionally models.txt, README.txt).</summary>
    public string ToolsDir { get; }

    public BotPaths(string homeDir, string serverDir, string toolsDir)
    {
        HomeDir = homeDir;
        ServerDir = serverDir;
        ToolsDir = toolsDir;
    }

    /// <summary>
    /// The repack package's <c>config</c> folder when the server folder is the package's (<c>server</c> beside <c>repack</c>), else null. The package's
    /// own scripts (BotChat.ps1, which starts the AI program when the server is started from the menu) read the choice from <c>config/ai-bots.txt</c>.
    /// </summary>
    public string? PackageConfigDir
    {
        get
        {
            var root = Path.GetDirectoryName(ServerDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return root is { Length: > 0 } && Directory.Exists(Path.Combine(root, "repack")) ? Path.Combine(root, "config") : null;
        }
    }

    public string BridgeScript => Path.Combine(ToolsDir, "bot_bridge_ollama.py");

    /// <summary>
    /// The package's own copy of the bridge program (<c>repack/bot-bridge/bot_bridge_ollama.py</c>), which the package's scripts start with the
    /// server; null when the server folder is not a package's. A bridge running from it belongs to this server, not to somebody else.
    /// </summary>
    public string? PackageBridgeScript => PackageConfigDir is { } config && Path.GetDirectoryName(config) is { Length: > 0 } root
        ? Path.Combine(root, "repack", "bot-bridge", "bot_bridge_ollama.py")
        : null;
    public string ModelsFile => Path.Combine(ToolsDir, "models.txt");
    public string Guide => Path.Combine(ToolsDir, "README.txt");
    /// <summary>The folder the worldserver and the bridge program exchange event files in.</summary>
    public string BridgeDir => Path.Combine(ServerDir, "BotBridge");
    public string LogFile => Path.Combine(HomeDir, "program.log");
    public string PythonDir => Path.Combine(HomeDir, "python");
    /// <summary>The player's own AI service for the bridge program (url, model, key), in the realm's BotBridge folder.</summary>
    public string ApiFile => Path.Combine(BridgeDir, "api.txt");
    public string OllamaDir => Path.Combine(HomeDir, "ollama");
    public string DownloadsDir => Path.Combine(HomeDir, "downloads");
    public string ChoiceFile => Path.Combine(HomeDir, "ai-bots.txt");
    /// <summary>Present when the launcher installed Ollama itself: it then runs only while the server runs.</summary>
    public string ManagedFile => Path.Combine(HomeDir, "bot-chat.txt");
    /// <summary>The process id of the <c>ollama serve</c> the launcher started, while it may still run (an Ollama the player installed too).</summary>
    public string ServeFile => Path.Combine(HomeDir, "ollama-serve.txt");

    /// <summary>The launcher has a server of its own to set up (a folder with worldserver.conf.d or the worldserver itself).</summary>
    public bool HasServer => Directory.Exists(ServerDir);

    /// <summary>Names a folder that replaces the launcher's data folder (the UI tests set it).</summary>
    public const string DataDirVariable = "FOREVER_LAUNCHER_DATA_DIR";

    public static string DataRoot()
    {
        if (Environment.GetEnvironmentVariable(DataDirVariable) is { Length: > 0 } own)
            return own;
        var root = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg
                ? xdg
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(root, "forever-launcher");
    }

    /// <summary>
    /// Paths from the environment: FOREVER_SERVER_DIR names the server folder (default: "server" in the launcher data folder),
    /// FOREVER_BOT_TOOLS the folder with bot_bridge_ollama.py (default: the first of bot-bridge or tools inside the server folder
    /// that holds the script).
    /// </summary>
    public static BotPaths Default(LauncherSettings settings)
    {
        _ = settings;
        var data = DataRoot();
        var server = Environment.GetEnvironmentVariable("FOREVER_SERVER_DIR") is { Length: > 0 } s ? s
            : Server.ServerSettings.Load().ServerDir is { Length: > 0 } configured ? configured
            : Path.Combine(data, "server");
        var tools = Environment.GetEnvironmentVariable("FOREVER_BOT_TOOLS") is { Length: > 0 } t ? t : FindTools(server);
        return new BotPaths(Path.Combine(data, "ai-bots"), server, tools);
    }

    internal static string FindTools(string serverDir)
    {
        // a package keeps the bridge program in repack/bot-bridge, beside the server folder
        var package = Path.GetDirectoryName(serverDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var candidates = new List<string> { Path.Combine(serverDir, "bot-bridge"), Path.Combine(serverDir, "tools") };
        if (package is { Length: > 0 })
            candidates.Add(Path.Combine(package, "repack", "bot-bridge"));
        foreach (var dir in candidates)
        {
            if (File.Exists(Path.Combine(dir, "bot_bridge_ollama.py")))
                return dir;
        }
        return Path.Combine(serverDir, "bot-bridge");
    }
}
