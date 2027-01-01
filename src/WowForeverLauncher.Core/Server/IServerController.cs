namespace WowForeverLauncher.Core.Server;

public enum ServerRole { Login, World }

public enum ServerOperation { Idle, Starting, Stopping }

/// <summary>One server process as seen by the launcher.</summary>
/// <param name="Pid">Null when not running.</param>
/// <param name="Adopted">Running, but not started by this controller (started by hand or by an earlier launcher session).</param>
/// <param name="Port">The game-facing TCP port from the conf file.</param>
/// <param name="Listening">Something listens on <paramref name="Port"/>; for the world server this means loading is finished.</param>
public sealed record ServerProcessInfo(ServerRole Role, int? Pid, bool Adopted, int Port, bool Listening)
{
    public bool Running => Pid is not null;
}

public sealed record ServerSnapshot(
    ServerProcessInfo Login,
    ServerProcessInfo World,
    int RestPort,
    bool RestListening,
    bool AutoRestart,
    ServerOperation Operation)
{
    public bool AnyRunning => Login.Running || World.Running;
    public bool Online => Login.Listening && World.Listening;
}

/// <summary>A server could not be started or stopped; the message is meant for the player.</summary>
public sealed class ServerException(string message) : Exception(message);

public interface IServerController : IDisposable
{
    /// <summary>Progress text ("worldserver started (pid 1234)", ...). Raised on whatever thread is working.</summary>
    event Action<string>? Message;

    /// <summary>Current state; scans the process table, so call it from a poll, not a render loop.</summary>
    ServerSnapshot GetSnapshot();

    /// <summary>
    /// Starts the world server, waits until its port listens, then starts the login server. Servers that already run
    /// (including ones started by hand) are left alone. Throws <see cref="PortBusyException"/> or <see cref="ServerException"/>.
    /// </summary>
    Task StartAsync(CancellationToken cancel = default);

    /// <summary>Stops the world server (it saves every character on SIGTERM / "server exit"), then the login server. Also ends auto-restart.</summary>
    Task StopAsync(CancellationToken cancel = default);

    Task RestartAsync(CancellationToken cancel = default);

    /// <summary>
    /// Types <paramref name="text"/> into the console of a running server, as if the player had entered it in the server's window
    /// (the world server's console takes commands such as <c>bnetaccount create</c>). The answer is not returned: it appears in the
    /// server's console output. Throws <see cref="ServerException"/> when the server does not run or its console cannot be reached
    /// (a server started in a terminal window can only be typed into there), and <see cref="ArgumentException"/> for a text with line breaks.
    /// </summary>
    Task SendConsoleCommandAsync(ServerRole role, string text, CancellationToken cancel = default);

    bool AutoRestart { get; }

    /// <summary>
    /// While on, a server that dies is started again after a delay, unless it shut down normally, it crashed 5 times within
    /// 10 minutes, or it cannot start for a reason that repeats (port taken, bad conf). Turning it on starts a stopped server.
    /// Lives only as long as this controller.
    /// </summary>
    Task SetAutoRestartAsync(bool enabled, CancellationToken cancel = default);
}
