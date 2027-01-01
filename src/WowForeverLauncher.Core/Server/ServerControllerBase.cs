using System.Collections.Concurrent;
using System.Diagnostics;

namespace WowForeverLauncher.Core.Server;

/// <summary>
/// Start/stop/restart/auto-restart logic shared by both platforms. A subclass supplies the operating-system part: finding the
/// processes of a binary, spawning one, and asking it (or forcing it) to stop.
/// </summary>
public abstract class ServerControllerBase : IServerController
{
    private static readonly ServerRole[] StartOrder = [ServerRole.World, ServerRole.Login];
    private static readonly ServerRole[] StopOrder = [ServerRole.World, ServerRole.Login];

    private const int MaxCrashes = 5;
    private static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(10);
    private const long MaxConsoleLogBytes = 5 * 1024 * 1024;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<ServerRole, Process> _children = [];
    private CancellationTokenSource? _operationCancel;
    private volatile ServerOperation _operation;

    private volatile bool _autoRestart;
    private CancellationTokenSource? _watchdogCancel;
    private Task _watchdog = Task.CompletedTask;
    // Shared between the watchdog and the operations; both run under _gate, StartWatchdog does not.
    private readonly ConcurrentDictionary<ServerRole, bool> _seenRunning = [];
    private readonly Dictionary<ServerRole, List<DateTimeOffset>> _crashes = [];
    private readonly ConcurrentDictionary<ServerRole, DateTimeOffset> _restartAt = [];
    private volatile bool _worldWasReady;

    protected ServerControllerBase(ServerSettings settings, IPortInspector ports)
    {
        Settings = settings;
        Ports = ports;
    }

    protected ServerSettings Settings { get; }
    protected IPortInspector Ports { get; }

    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(250);
    internal TimeSpan WatchInterval { get; set; } = TimeSpan.FromSeconds(5);

    public event Action<string>? Message;

    public bool AutoRestart => _autoRestart;

    /// <summary>Run before servers are started: the package's start preparation (<see cref="PackagePrepare"/>). Tests replace it.</summary>
    internal Func<CancellationToken, Task>? PrepareOverride { get; set; }

    private Task Prepare(CancellationToken cancel) =>
        PrepareOverride is { } custom ? custom(cancel) : PackagePrepare.RunAsync(Settings.ServerDir, Emit, cancel);

    // ---- platform part -------------------------------------------------------------------------------------------------------

    /// <summary>Pids of live processes running exactly this binary file, whoever started them.</summary>
    protected abstract IReadOnlyList<int> FindPids(string binaryPath);

    /// <summary>Starts the server detached from the launcher's console, working directory = server folder, output to <paramref name="consoleLog"/> where the platform allows.</summary>
    protected abstract Process Spawn(ServerRole role, string binaryPath, IReadOnlyList<string> arguments, string consoleLog);

    /// <summary>Asks for a clean shutdown that saves the characters.</summary>
    protected abstract void RequestStop(ServerRole role, int pid);

    protected abstract void ForceStop(int pid);

    protected abstract bool IsAlive(int pid);

    /// <summary>Delivers one line to the console input of the live process <paramref name="pid"/>. Throws <see cref="ServerException"/> when that is not possible.</summary>
    protected abstract Task SendConsoleLine(ServerRole role, int pid, string line, CancellationToken cancel);

    // ---- snapshot ------------------------------------------------------------------------------------------------------------

    public ServerSnapshot GetSnapshot()
    {
        var ports = Settings.ResolvePorts();
        return new ServerSnapshot(
            Info(ServerRole.Login, ports.Login),
            Info(ServerRole.World, ports.World),
            ports.Rest,
            Ports.IsListening(ports.Rest),
            _autoRestart,
            _operation);
    }

    private ServerProcessInfo Info(ServerRole role, int port)
    {
        var pid = RunningPids(role).Cast<int?>().FirstOrDefault();
        var adopted = pid is { } p && !(_children.TryGetValue(role, out var child) && child.Id == p);
        return new ServerProcessInfo(role, pid, adopted, port, Ports.IsListening(port));
    }

    private List<int> RunningPids(ServerRole role)
    {
        var pids = FindPids(Settings.BinaryPath(role)).Where(IsAlive).ToList();
        if (_children.TryGetValue(role, out var child) && !pids.Contains(child.Id) && IsAlive(child.Id))
            pids.Add(child.Id);
        return pids;
    }

    // ---- operations ----------------------------------------------------------------------------------------------------------

    public Task StartAsync(CancellationToken cancel = default) =>
        RunExclusive(ServerOperation.Starting, preemptStart: false, StartCore, cancel);

    public async Task StopAsync(CancellationToken cancel = default)
    {
        DisableAutoRestart();
        await RunExclusive(ServerOperation.Stopping, preemptStart: true, StopCore, cancel);
    }

    public Task RestartAsync(CancellationToken cancel = default) =>
        RunExclusive(ServerOperation.Stopping, preemptStart: true, async token =>
        {
            await StopCore(token);
            _operation = ServerOperation.Starting;
            await StartCore(token);
        }, cancel);

    /// <summary>Runs <paramref name="work"/> alone. A Stop or Restart cancels a start still waiting for the world, instead of failing.</summary>
    private async Task RunExclusive(ServerOperation operation, bool preemptStart, Func<CancellationToken, Task> work, CancellationToken cancel)
    {
        if (preemptStart)
        {
            if (_operation == ServerOperation.Starting)
            {
                try
                {
                    _operationCancel?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
            await _gate.WaitAsync(cancel);
        }
        else if (!_gate.Wait(0))
            throw new ServerException("Another server operation is still running.");
        try
        {
            await WithOperation(operation, work, cancel);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The gate must be held.</summary>
    private async Task WithOperation(ServerOperation operation, Func<CancellationToken, Task> work, CancellationToken cancel)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        _operationCancel = linked;
        _operation = operation;
        try
        {
            await work(linked.Token);
        }
        finally
        {
            _operation = ServerOperation.Idle;
            _operationCancel = null;
        }
    }

    public async Task SendConsoleCommandAsync(ServerRole role, string text, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(text) || text.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            throw new ArgumentException("A console command is one non-empty line.", nameof(text));
        if (RunningPids(role).Cast<int?>().FirstOrDefault() is not { } pid)
            throw new ServerException($"{Name(role)} is not running.");
        await SendConsoleLine(role, pid, text, cancel);
    }

    protected void Emit(string text) => Message?.Invoke(text);

    private static string Name(ServerRole role) => role == ServerRole.World ? "worldserver" : "bnetserver";

    // ---- start ---------------------------------------------------------------------------------------------------------------

    private async Task StartCore(CancellationToken cancel)
    {
        if (Settings.Validate() is { } invalid)
            throw new ServerException(invalid);
        // the repack's own start preparation (accepted game builds, settings, MySQL...), as when the old launcher started the servers through
        // Start-WoWForever.ps1; only when a server is going to start, not for one that already runs
        if (StartOrder.Any(role => RunningPids(role).Count == 0))
            await Prepare(cancel);
        var ports = Settings.ResolvePorts();
        Trace?.Invoke($"Start: begin, server folder {Settings.ServerDir}, ports login {ports.Login} rest {ports.Rest} world {ports.World}");

        // Check every port first: a taken login port found only after the world finished loading wastes minutes.
        foreach (var role in StartOrder)
        {
            if (RunningPids(role).Count > 0)
                continue;
            int[] needed = role == ServerRole.World ? [ports.World] : [ports.Login, ports.Rest];
            foreach (var port in needed)
                Ports.Inspect(port).ThrowIfBusy(port);
        }

        foreach (var role in StartOrder)
        {
            var port = role == ServerRole.World ? ports.World : ports.Login;
            if (RunningPids(role).FirstOrDefault() is var existing and > 0)
                Emit($"{Name(role)} is already running (pid {existing}).");
            else
                Launch(role);
            await WaitListening(role, port, cancel);
            Trace?.Invoke($"Start: {Name(role)} step done");
        }
        Trace?.Invoke("Start: both servers handled");
    }

    private void Launch(ServerRole role)
    {
        var console = Settings.ConsoleLogPath(role);
        Directory.CreateDirectory(Path.GetDirectoryName(console)!);
        TrimConsoleLog(console);

        if (_children.TryRemove(role, out var old))
            old.Dispose();
        var process = Spawn(role, Settings.BinaryPath(role), Settings.Arguments(role), console);
        _children[role] = process;
        if (role == ServerRole.World)
            _worldWasReady = false;
        _restartAt.TryRemove(role, out _);
        _seenRunning[role] = true;
        Emit($"{Name(role)} started (pid {process.Id}).");
    }

    private static void TrimConsoleLog(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > MaxConsoleLogBytes)
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Receives diagnostic lines about a start (the launcher writes them to launcher.log); null when nobody listens.</summary>
    public static Action<string>? Trace { get; set; }

    private async Task WaitListening(ServerRole role, int port, CancellationToken cancel)
    {
        var timeout = TimeSpan.FromSeconds(role == ServerRole.World ? Settings.WorldStartTimeoutSeconds : Settings.LoginStartTimeoutSeconds);
        if (role == ServerRole.World)
            Emit("worldserver is loading; the first start can take several minutes (progress: Server.log).");
        var clock = Stopwatch.StartNew();
        var lastTrace = TimeSpan.Zero;
        Trace?.Invoke($"Start: waiting for {Name(role)} to listen on port {port} (timeout {timeout.TotalSeconds:0} s)");
        while (!Ports.IsListening(port))
        {
            if (clock.Elapsed - lastTrace >= TimeSpan.FromSeconds(10))
            {
                lastTrace = clock.Elapsed;
                Trace?.Invoke($"Start: {Name(role)} not listening on port {port} after {clock.Elapsed.TotalSeconds:0} s; pids {string.Join(",", RunningPids(role))}; TCP listeners seen: {string.Join(",", System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port).Distinct().Order())}");
            }
            if (RunningPids(role).Count == 0)
                throw new ServerException(DescribeEarlyExit(role));
            if (clock.Elapsed > timeout)
            {
                Emit($"WARNING: {Name(role)} still does not listen on port {port} after {timeout.TotalMinutes:0.#} minutes; check {Path.GetFileName(Settings.LogFilePath(role))}.");
                return;
            }
            await Task.Delay(PollInterval, cancel);
        }
        Trace?.Invoke($"Start: {Name(role)} listens on port {port} after {clock.Elapsed.TotalSeconds:0.0} s");
        if (role == ServerRole.World)
            _worldWasReady = true;
        Emit($"{Name(role)} listens on port {port}.");
    }

    private string DescribeEarlyExit(ServerRole role)
    {
        var code = _children.TryGetValue(role, out var child) && child.HasExited ? $" with code {child.ExitCode}" : "";
        var output = LogTail.ReadLast(Settings.ConsoleLogPath(role), 5);
        return $"{Name(role)} exited{code} before it was ready."
            + (output.Count > 0 ? " Its last output:\n" + string.Join('\n', output) : $" See {Path.GetFileName(Settings.LogFilePath(role))}.");
    }

    // ---- stop ----------------------------------------------------------------------------------------------------------------

    private async Task StopCore(CancellationToken cancel)
    {
        // the package's own auto-restart would start the worldserver again right after this stops it
        if (PackageAutoRestart.RequestStop(Settings.ServerDir))
            Emit("The package's auto-restart was told to stop.");
        foreach (var role in StopOrder)
        {
            var pids = RunningPids(role);
            if (pids.Count == 0)
            {
                Emit($"{Name(role)} is not running.");
                continue;
            }
            Emit(role == ServerRole.World
                ? "Saving characters and stopping worldserver (can take a few minutes with many bots)..."
                : "Stopping bnetserver...");
            foreach (var pid in pids)
                RequestStop(role, pid);

            var timeout = TimeSpan.FromSeconds(role == ServerRole.World ? Settings.WorldStopTimeoutSeconds : Settings.LoginStopTimeoutSeconds);
            if (!await WaitGone(pids, timeout, cancel))
            {
                foreach (var pid in pids.Where(IsAlive))
                    ForceStop(pid);
                await WaitGone(pids, TimeSpan.FromSeconds(10), cancel);
                Emit($"{Name(role)} did not stop in time and was killed" + (role == ServerRole.World ? "; the last minutes of play may be lost." : "."));
            }
            else
                Emit($"{Name(role)} stopped.");

            if (_children.TryRemove(role, out var child))
                child.Dispose();
        }
    }

    private async Task<bool> WaitGone(List<int> pids, TimeSpan timeout, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        while (pids.Any(IsAlive))
        {
            if (clock.Elapsed > timeout)
                return false;
            await Task.Delay(PollInterval, cancel);
        }
        return true;
    }

    // ---- auto-restart --------------------------------------------------------------------------------------------------------

    public async Task SetAutoRestartAsync(bool enabled, CancellationToken cancel = default)
    {
        if (!enabled)
        {
            DisableAutoRestart();
            return;
        }
        if (_autoRestart)
            return;
        _autoRestart = true;
        StartWatchdog();
        try
        {
            if (RunningPids(ServerRole.World).Count == 0 || RunningPids(ServerRole.Login).Count == 0)
                await StartAsync(cancel);
        }
        catch
        {
            DisableAutoRestart();
            throw;
        }
        Emit("Auto-restart is on.");
    }

    private void DisableAutoRestart()
    {
        if (!_autoRestart)
            return;
        _autoRestart = false;
        _watchdogCancel?.Cancel();
        Emit("Auto-restart is off.");
    }

    private void StartWatchdog()
    {
        foreach (var role in StartOrder)
        {
            _seenRunning[role] = RunningPids(role).Count > 0;
            _restartAt.TryRemove(role, out _);
        }
        _watchdogCancel?.Dispose();
        _watchdogCancel = new CancellationTokenSource();
        var token = _watchdogCancel.Token;
        _watchdog = Task.Run(() => WatchAsync(token));
    }

    private async Task WatchAsync(CancellationToken cancel)
    {
        using var timer = new PeriodicTimer(WatchInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancel))
            {
                if (!_gate.Wait(0, CancellationToken.None))
                    continue;
                try
                {
                    await SuperviseOnce(cancel);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    Emit($"Auto-restart stopped: {e.Message}");
                    _autoRestart = false;
                }
                finally
                {
                    _gate.Release();
                }
                if (!_autoRestart)
                    return;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SuperviseOnce(CancellationToken cancel)
    {
        if (!_autoRestart)
            return;
        bool needStart = false;
        foreach (var role in StartOrder)
        {
            if (RunningPids(role).Count > 0)
            {
                _seenRunning[role] = true;
                _restartAt.TryRemove(role, out _);
                if (role == ServerRole.World && Ports.IsListening(Settings.ResolvePorts().World))
                    _worldWasReady = true;
                continue;
            }
            if (role == ServerRole.Login && RunningPids(ServerRole.World).Count == 0)
                continue;

            if (_seenRunning.TryGetValue(role, out var seen) && seen)
            {
                _seenRunning[role] = false;
                if (!OnDied(role))
                    return;
            }
            else if (!_restartAt.ContainsKey(role))
                _restartAt[role] = DateTimeOffset.UtcNow;

            if (_restartAt.TryGetValue(role, out var due) && due <= DateTimeOffset.UtcNow)
                needStart = true;
        }
        if (!needStart)
            return;

        try
        {
            await WithOperation(ServerOperation.Starting, StartCore, cancel);
        }
        catch (Exception e) when (e is PortBusyException or ServerException)
        {
            Emit($"Not restarting: {e.Message}");
            _autoRestart = false;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            // A Restart took over; the watchdog carries on afterwards.
        }
    }

    /// <summary>A watched server is gone. Schedules the restart; returns false when auto-restart ended instead.</summary>
    private bool OnDied(ServerRole role)
    {
        var name = Name(role);
        if (ExitedNormally(role))
        {
            Emit($"{name} shut down normally. Auto-restart ends.");
            _autoRestart = false;
            return false;
        }

        var tail = LogTail.ReadLast(Settings.LogFilePath(role), 40);
        if (role == ServerRole.World && tail.Any(l => l.Contains("failed to bind socket acceptor", StringComparison.OrdinalIgnoreCase)))
        {
            Emit($"{name} could not open its port: another program is using it. Restarting would fail the same way. Auto-restart ends.");
            _autoRestart = false;
            return false;
        }
        if (role == ServerRole.World && !_worldWasReady && tail.Any(IsConfigProblem))
        {
            Emit($"{name} stopped on a settings or database problem, not a crash. The server says:");
            foreach (var line in tail.Where(IsConfigProblem).TakeLast(5))
                Emit("   " + line.Trim());
            Emit("Fix that setting, then start the server again. Auto-restart ends.");
            _autoRestart = false;
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (!_crashes.TryGetValue(role, out var crashes))
            _crashes[role] = crashes = [];
        crashes.Add(now);
        crashes.RemoveAll(t => now - t > CrashWindow);
        if (crashes.Count >= MaxCrashes)
        {
            Emit($"{name} crashed {MaxCrashes} times within {CrashWindow.TotalMinutes:0} minutes: not restarting again. Check its log.");
            _autoRestart = false;
            return false;
        }

        var delay = TimeSpan.FromSeconds(Settings.AutoRestartDelaySeconds);
        _restartAt[role] = now + delay;
        Emit($"{name} stopped unexpectedly. Restarting in {delay.TotalSeconds:0} seconds...");
        return true;
    }

    private static readonly string[] ConfigMarkers =
        [".conf", "config file", "configuration file", "invalid value", "Cannot connect to", "Unknown database", "Access denied for user", "could not load", "could not open"];

    private static bool IsConfigProblem(string line) =>
        !line.Contains("Using configuration file", StringComparison.OrdinalIgnoreCase)
        && ConfigMarkers.Any(m => line.Contains(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Exit code 0 (or SIGINT/SIGTERM) is a shutdown on purpose. A process the launcher did not start has no readable exit code:
    /// a normal shutdown ends its log with "Halting process".
    /// </summary>
    private bool ExitedNormally(ServerRole role)
    {
        if (_children.TryGetValue(role, out var child) && child.HasExited)
            return child.ExitCode is 0 or 130 or 143;
        return LogTail.ReadLast(Settings.LogFilePath(role), 5).Any(l => l.Contains("Halting process", StringComparison.Ordinal));
    }

    // ---- disposal ------------------------------------------------------------------------------------------------------------

    /// <summary>Ends the watchdog. The servers keep running: they belong to the player, not to this window.</summary>
    public void Dispose()
    {
        _autoRestart = false;
        _watchdogCancel?.Cancel();
        foreach (var child in _children.Values)
            child.Dispose();
        _children.Clear();
    }
}
