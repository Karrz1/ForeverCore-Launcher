using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Server;

public enum MySqlOperation { Idle, Starting, Stopping }

/// <param name="Pid">The mysqld of this repack folder; null when it does not run.</param>
/// <param name="Port">The TCP port from config/my.ini.</param>
/// <param name="Listening">Something listens on <paramref name="Port"/> (not always our mysqld: see <see cref="Pid"/>).</param>
public sealed record MySqlSnapshot(int? Pid, int Port, bool Listening, MySqlOperation Operation)
{
    public bool Running => Pid is not null;

    /// <summary>mysqld is up and answers.</summary>
    public bool Ready => Running && Listening;

    /// <summary>Another program holds the port: our own mysqld cannot start until it is gone.</summary>
    public bool PortTaken => !Running && Listening;
}

/// <summary>The operating-system part of <see cref="MySqlController"/>; tests replace it.</summary>
public interface IMySqlProcesses
{
    /// <summary>Pids of live mysqld processes running exactly this program file, whoever started them.</summary>
    IReadOnlyList<int> FindPids(string mysqldPath);

    bool IsAlive(int pid);

    /// <summary>Starts mysqld detached with the layout's my.ini, its console output in <see cref="MySqlLayout.StderrLog"/>; returns its pid.</summary>
    int Start(MySqlLayout layout);

    /// <summary><c>mysqladmin -u root shutdown</c>; throws <see cref="ServerException"/> when it cannot be run or MySQL refuses.</summary>
    Task ShutdownAsync(MySqlLayout layout, CancellationToken cancel);

    /// <summary>Asks a mysqld that mysqladmin could not reach to shut down cleanly (SIGTERM). Does nothing where the platform has no such signal.</summary>
    void Terminate(int pid);

    /// <summary>True where <see cref="Terminate"/> really ends a mysqld (not on Windows).</summary>
    bool CanTerminate => !OperatingSystem.IsWindows();
}

/// <summary>
/// Start, stop and restart of the MySQL a repack carries (the repack's Start-OurMySql and Stop-WoWForever, natively): only the mysqld of this
/// folder counts, a MySQL of something else on the port is reported and never touched, and a clean stop goes through mysqladmin so
/// InnoDB shuts down properly.
/// </summary>
public sealed class MySqlController
{
    private readonly IPortInspector _ports;
    private readonly IMySqlProcesses _processes;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile MySqlOperation _operation;

    public MySqlController(MySqlLayout layout, IPortInspector? ports = null, IMySqlProcesses? processes = null)
    {
        Layout = layout;
        _ports = ports ?? PortInspectors.Create();
        _processes = processes ?? new SystemMySqlProcesses();
    }

    public MySqlLayout Layout { get; }

    /// <summary>Progress text ("Starting MySQL...", "MySQL started (pid 1234)"). Raised on whatever thread is working.</summary>
    public event Action<string>? Message;

    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>A start keeps waiting while mysqld is alive: after the PC was switched off it first repairs its files, which can take minutes.</summary>
    internal TimeSpan StartTimeout { get; set; } = TimeSpan.FromMinutes(15);

    internal TimeSpan StillStartingAfter { get; set; } = TimeSpan.FromSeconds(90);

    internal TimeSpan StopTimeout { get; set; } = TimeSpan.FromSeconds(120);

    public MySqlSnapshot GetSnapshot() => new(Pids().Cast<int?>().FirstOrDefault(), Layout.Port, _ports.IsListening(Layout.Port), _operation);

    public Task StartAsync(CancellationToken cancel = default) => Exclusive(MySqlOperation.Starting, StartCore, cancel);

    public Task StopAsync(CancellationToken cancel = default) => Exclusive(MySqlOperation.Stopping, StopCore, cancel);

    public Task RestartAsync(CancellationToken cancel = default) => Exclusive(MySqlOperation.Stopping, async token =>
    {
        await StopCore(token);
        _operation = MySqlOperation.Starting;
        await StartCore(token);
    }, cancel);

    private List<int> Pids() => _processes.FindPids(Layout.Mysqld).Where(_processes.IsAlive).ToList();

    private void Say(string text) => Message?.Invoke(text);

    private async Task Exclusive(MySqlOperation operation, Func<CancellationToken, Task> work, CancellationToken cancel)
    {
        if (!_gate.Wait(0))
            throw new ServerException("Another MySQL operation is still running.");
        try
        {
            _operation = operation;
            await work(cancel);
        }
        finally
        {
            _operation = MySqlOperation.Idle;
            _gate.Release();
        }
    }

    // ---- start ---------------------------------------------------------------------------------------------------------------

    private async Task StartCore(CancellationToken cancel)
    {
        var pids = Pids();
        var listening = _ports.IsListening(Layout.Port);
        int pid;
        if (pids.Count > 0)
        {
            pid = pids[0];
            if (listening)
            {
                Say($"MySQL is already running (pid {pid}, port {Layout.Port}).");
                return;
            }
            Say("MySQL is already starting, waiting for it...");
        }
        else
        {
            if (listening)
            {
                // Only our own mysqld has this install's databases and password; another one makes the worldserver close at once.
                var owner = _ports.Inspect(Layout.Port);
                throw new ServerException(new PortBusyException(Layout.Port, owner.OwnerName, owner.OwnerPid, false).Message
                    + " This is usually another MySQL on this PC, for example the one of an older WoW Forever Bots folder that is still running. Stop that one, then start MySQL again.");
            }
            Directory.CreateDirectory(Layout.DataDir);
            Say("Starting MySQL...");
            pid = _processes.Start(Layout);
        }

        var clock = Stopwatch.StartNew();
        var said = TimeSpan.Zero;
        while (clock.Elapsed < StartTimeout)
        {
            cancel.ThrowIfCancellationRequested();
            if (_ports.IsListening(Layout.Port))
            {
                Say($"MySQL started (pid {pid}, port {Layout.Port}).");
                return;
            }
            if (!_processes.IsAlive(pid))
                throw new ServerException(Failure());
            if (clock.Elapsed > StillStartingAfter && clock.Elapsed - said >= TimeSpan.FromSeconds(30))
            {
                said = clock.Elapsed;
                Say("MySQL is still starting (after the PC was switched off it first repairs its files, this can take some minutes)...");
            }
            await Task.Delay(PollInterval, cancel);
        }
        throw new ServerException($"MySQL did not answer on port {Layout.Port} after {(int)StartTimeout.TotalMinutes} minutes. See {Layout.ErrorLog}.");
    }

    /// <summary>The player's text for a mysqld that ended before it listened: MySQL's own last error line.</summary>
    private string Failure()
    {
        var text = $"MySQL did not start on port {Layout.Port}.";
        var line = LastErrorLine(Layout.ErrorLog) ?? LastErrorLine(Layout.StderrLog);
        if (line is not null)
            text += $" MySQL said: {line}";
        return text + $" (full text in {Layout.ErrorLog})";
    }

    private static string? LastErrorLine(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? last = null;
            while (reader.ReadLine() is { } line)
            {
                if (line.Contains("[ERROR]", StringComparison.Ordinal))
                    last = line.Trim();
            }
            return last;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---- stop ----------------------------------------------------------------------------------------------------------------

    private async Task StopCore(CancellationToken cancel)
    {
        var pids = Pids();
        if (pids.Count == 0)
        {
            Say("MySQL is not running.");
            return;
        }
        Say("Stopping MySQL...");
        if (NotOursOnThePort(pids) is { } refusal)
        {
            // only our own process may be ended now: by its pid where the system can ask it to shut down cleanly, else not at all
            if (!_processes.CanTerminate)
                throw new ServerException("MySQL was not stopped. " + refusal);
            Say(refusal);
            foreach (var pid in pids)
                _processes.Terminate(pid);
        }
        else
        {
            try
            {
                await _processes.ShutdownAsync(Layout, cancel);
            }
            catch (ServerException e)
            {
                // mysqladmin could not reach it (still starting, or no client program): a clean shutdown signal does the same job
                Say(e.Message);
                foreach (var pid in pids)
                    _processes.Terminate(pid);
            }
        }

        var clock = Stopwatch.StartNew();
        while (Pids().Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            if (clock.Elapsed > StopTimeout)
                throw new ServerException("MySQL is still running. Press Stop again, or restart the PC.");
            await Task.Delay(PollInterval, cancel);
        }
        Say("MySQL stopped.");
    }

    /// <summary>
    /// mysqladmin reaches whatever answers on the port, which can be another folder's MySQL. Null when only our own mysqld listens there
    /// (or nothing does), else the reason not to send the shutdown; a listener nobody can name counts as not ours.
    /// </summary>
    private string? NotOursOnThePort(List<int> pids)
    {
        if (_ports.ListenerPids(Layout.Port) is not { } listeners)
            return $"The launcher could not tell which program uses port {Layout.Port}, so it did not send it a shutdown.";
        var ours = pids.Concat(Pids()).ToHashSet();
        return listeners.All(ours.Contains) ? null : $"Port {Layout.Port} belongs to another program, which is left alone.";
    }
}

/// <summary>The real thing: processes of this PC.</summary>
internal sealed partial class SystemMySqlProcesses : IMySqlProcesses
{
    private const int SigTerm = 15;

    public IReadOnlyList<int> FindPids(string mysqldPath)
    {
        var found = new List<int>();
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            found.AddRange(ProcessScan.FindPids(mysqldPath));
        else if (OperatingSystem.IsWindows())
        {
            var target = Path.GetFullPath(mysqldPath);
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(mysqldPath)))
            {
                using (process)
                {
                    // Only this folder's program counts. 0.1.40 also counted a mysqld whose path it could not read (MainModule needs more
                    // rights than a service gives), so another MySQL on the PC, phpStudy's running as a service on 3306, read as ours:
                    // "MySQL: starting..." forever and ours never started (issue #39). The image path is now read the way Task Manager
                    // reads it, which works for services and elevated processes; one that still cannot be read is not ours.
                    if (Exited(process))
                        continue;
                    if (WindowsProcessLister.ExecutablePath(process.Id) is { Length: > 0 } path
                        && string.Equals(Path.GetFullPath(path), target, StringComparison.OrdinalIgnoreCase))
                        found.Add(process.Id);
                }
            }
        }
        return found;
    }

    public bool IsAlive(int pid)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            return UnixProcesses.IsAlive(pid);
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    private const int InvalidHandle = 6;   // ERROR_INVALID_HANDLE

    /// <summary>
    /// MySQL 8 keeps a binary log of every change (only needed to copy the database to another server) and deletes it after 30 days, so
    /// with the bots writing all the time mysql-data grew by gigabytes (11 -> 16 GB, 18 Nov). skip-log-bin goes into the [mysqld] part of
    /// my.ini, and the old binlog files are removed: this runs just before mysqld starts, so they are not open.
    /// </summary>
    internal static void NoBinaryLog(MySqlLayout layout)
    {
        try
        {
            if (!File.Exists(layout.DefaultsFile))
                return;
            var lines = File.ReadAllLines(layout.DefaultsFile).ToList();
            static bool Off(string line) => System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*(skip|disable)[-_]log[-_]bin\b");
            if (!lines.Any(Off))
            {
                var section = lines.FindIndex(l => l.Trim().Equals("[mysqld]", StringComparison.OrdinalIgnoreCase));
                if (section < 0)
                    return;
                lines.Insert(section + 1, "skip-log-bin");
                File.WriteAllLines(layout.DefaultsFile, lines);
            }
            if (!Directory.Exists(layout.DataDir))
                return;
            foreach (var file in Directory.GetFiles(layout.DataDir, "binlog.*"))
                if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"^binlog\.(\d{6}|index)$"))
                    File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public int Start(MySqlLayout layout)
    {
        NoBinaryLog(layout);
        ProcessStartInfo start;
        if (OperatingSystem.IsWindows())
        {
            start = new ProcessStartInfo(layout.Mysqld) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = layout.Root };
            start.ArgumentList.Add("--defaults-file=" + layout.DefaultsFile);
        }
        else
        {
            if ((OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) && (File.GetUnixFileMode(layout.Mysqld) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0)
                throw new ServerException($"mysqld is not executable. Run: chmod +x \"{layout.Mysqld}\"");
            // The redirections belong to the program the shell turns into: its console output goes to a file and it has no input.
            start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = layout.Root };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("log=$1; shift; exec \"$@\" >>\"$log\" 2>&1 </dev/null");
            start.ArgumentList.Add("forever-mysqld");
            start.ArgumentList.Add(layout.StderrLog);
            start.ArgumentList.Add(layout.Mysqld);
            start.ArgumentList.Add("--defaults-file=" + layout.DefaultsFile);
        }

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new ServerException("Could not start mysqld.");
        }
        catch (Win32Exception e) when (OperatingSystem.IsWindows() && e.NativeErrorCode == InvalidHandle)
        {
            // "The handle is invalid": a launcher opened again by the update script's hidden PowerShell has no usable console handles
            // to pass on, so Windows refused the start and the server never came up (18 Nov). Through the shell nothing is passed.
            var shell = new ProcessStartInfo(layout.Mysqld) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = layout.Root };
            shell.ArgumentList.Add("--defaults-file=" + layout.DefaultsFile);
            try
            {
                process = Process.Start(shell) ?? throw new ServerException("Could not start mysqld.");
            }
            catch (Win32Exception again)
            {
                throw new ServerException($"Could not start mysqld: {again.Message}");
            }
        }
        catch (Win32Exception e)
        {
            throw new ServerException($"Could not start mysqld: {e.Message}");
        }
        var pid = process.Id;
        if (OperatingSystem.IsLinux())
        {
            // Same pid across the shell's exec; the launcher's zombie sweep must not steal the exit status .NET is waiting for.
            ChildSubreaper.Keep[pid] = 0;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => ChildSubreaper.Keep.TryRemove(pid, out _);
        }
        return pid;
    }

    public async Task ShutdownAsync(MySqlLayout layout, CancellationToken cancel)
    {
        if (!File.Exists(layout.Admin))
            throw new ServerException("mysqladmin is missing from the repack's mysql folder.");
        var start = new ProcessStartInfo(layout.Admin)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = layout.Root,
        };
        start.ArgumentList.Add("--defaults-file=" + layout.DefaultsFile);
        start.ArgumentList.Add("-u");
        start.ArgumentList.Add("root");
        start.ArgumentList.Add("shutdown");
        // A plain child with its own redirected input and output: started from a program with no console, a bare call fails on Windows.
        using var process = Process.Start(start) ?? throw new ServerException("Could not run mysqladmin.");
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancel);
        var error = process.StandardError.ReadToEndAsync(cancel);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            try
            {
                process.Kill();
            }
            catch (InvalidOperationException)
            {
            }
            throw new ServerException("mysqladmin did not finish within 2 minutes.");
        }
        await output;
        var said = (await error).Trim();
        if (process.ExitCode != 0)
            throw new ServerException("mysqladmin: " + (said.Length > 0 ? said : $"exit code {process.ExitCode}"));
    }

    public void Terminate(int pid)
    {
        if ((OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) && Kill(pid, SigTerm) != 0 && Marshal.GetLastPInvokeError() == 1)
            throw new ServerException($"No permission to stop process {pid}; it belongs to another user.");
    }

    private static bool Exited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static partial int Kill(int pid, int signal);
}
