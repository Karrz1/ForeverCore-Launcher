using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Server;

/// <summary>Native bnetserver/worldserver processes on Linux and macOS.</summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macos")]
public sealed partial class UnixServerController : ServerControllerBase
{
    private const int SigTerm = 15;
    private const int SigKill = 9;
    private const int OWriteOnly = 1;
    private const int ONonBlock = 0x0004;   // macOS value; the macOS console path is the only user

    // Runs in the child between fork and the server: gives it a private stdin (a FIFO opened read+write by the server itself, so it
    // never sees end-of-file and does not depend on the launcher staying alive) and sends its console output to a file.
    // The FIFO's name is dropped at once: on Linux /proc/pid/fd/0 reaches it again (see SendConsoleLine).
    private const string LinuxWrapper = """
        fifo=$1; log=$2; shift 2
        mkfifo -m 600 "$fifo" || exit 127
        exec 0<>"$fifo" || exit 127
        rm -f "$fifo"
        exec >>"$log" 2>&1
        exec "$@"
        """;

    // macOS has no /proc/pid/fd to reach a nameless FIFO again, so the FIFO keeps its name (one per server binary, reused by every start)
    // and SendConsoleLine opens it by name. It is left in the temp folder when the server ends; the next start takes it over.
    private const string MacWrapper = """
        fifo=$1; log=$2; shift 2
        [ -p "$fifo" ] || mkfifo -m 600 "$fifo" || exit 127
        exec 0<>"$fifo" || exit 127
        exec >>"$log" 2>&1
        exec "$@"
        """;

    public UnixServerController(ServerSettings settings, IPortInspector? ports = null)
        : base(settings, ports ?? PortInspectors.Create())
    {
    }

    protected override Process Spawn(ServerRole role, string binaryPath, IReadOnlyList<string> arguments, string consoleLog)
    {
        if ((File.GetUnixFileMode(binaryPath) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0)
            throw new ServerException($"{Path.GetFileName(binaryPath)} is not executable. Run: chmod +x \"{binaryPath}\"");

        var macOS = OperatingSystem.IsMacOS();
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = Settings.ServerDir };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(macOS ? MacWrapper : LinuxWrapper);
        start.ArgumentList.Add("forever-server");
        start.ArgumentList.Add(macOS ? StdinFifo(binaryPath) : Path.Combine(Path.GetTempPath(), $"forever-stdin-{Guid.NewGuid():N}"));
        start.ArgumentList.Add(consoleLog);
        start.ArgumentList.Add(binaryPath);
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        var process = Process.Start(start) ?? throw new ServerException($"Could not start {Path.GetFileName(binaryPath)}.");
        if (OperatingSystem.IsLinux())
        {
            // Same pid across the wrapper's exec. The subreaper's zombie sweep must not steal the exit status .NET is waiting for.
            var pid = process.Id;
            ChildSubreaper.Keep[pid] = 0;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => ChildSubreaper.Keep.TryRemove(pid, out _);
        }
        return process;
    }

    /// <summary>The named FIFO that is the stdin of the server <paramref name="binaryPath"/> on macOS.</summary>
    internal static string StdinFifo(string binaryPath) =>
        Path.Combine(Path.GetTempPath(), "forever-stdin-" + Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(binaryPath))))[..16]);

    protected override IReadOnlyList<int> FindPids(string binaryPath) => ProcessScan.FindPids(binaryPath);

    protected override bool IsAlive(int pid) => UnixProcesses.IsAlive(pid);

    /// <summary>
    /// The console of a server the launcher started is a FIFO that the server holds open. On Linux it has no name any more and opening
    /// /proc/pid/fd/0 reaches it again, also for a server an earlier launcher session started. On macOS (no /proc) the FIFO keeps its name
    /// and is opened without blocking: that fails when nobody holds it. Two names exist there: <see cref="StdinFifo"/> (a server this
    /// launcher started) and <see cref="PidFifo"/> (a server the package's own scripts started, e.g. the install's last step). A server
    /// started in a terminal has a terminal for its console, which cannot be typed into from outside.
    /// </summary>
    protected override Task SendConsoleLine(ServerRole role, int pid, string line, CancellationToken cancel) => Task.Run(() =>
    {
        var name = role == ServerRole.World ? "worldserver" : "bnetserver";
        var typeIt = $"Type the command in the {name} window yourself.";
        if (OperatingSystem.IsMacOS())
        {
            SendToFifo([PidFifo(pid), StdinFifo(Settings.BinaryPath(role))], name, pid, line, typeIt);
            return;
        }
        var input = $"/proc/{pid}/fd/0";
        try
        {
            if (new FileInfo(input).LinkTarget is not { } target || target.StartsWith("/dev/", StringComparison.Ordinal))
                throw new ServerException($"The console of {name} (pid {pid}) is a terminal window the launcher cannot type into. {typeIt}");
            using var stream = new FileStream(input, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1, FileOptions.None);
            if (stream.CanSeek)
                throw new ServerException($"{name} (pid {pid}) reads its console from a file, which cannot take commands. {typeIt}");
            stream.Write(Encoding.UTF8.GetBytes(line + "\n"));
            stream.Flush();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            throw new ServerException($"The console of {name} (pid {pid}) cannot be reached ({e.Message}). {typeIt}");
        }
    }, cancel);

    /// <summary>The FIFO that the package's PowerShell scripts (<c>Start-ServerProgram</c> in platform.ps1) give the server with process id <paramref name="pid"/> on macOS.</summary>
    internal static string PidFifo(int pid) => Path.Combine(Path.GetTempPath(), $"forever-stdin-{pid}");

    private static unsafe void SendToFifo(string[] fifos, string name, int pid, string line, string typeIt)
    {
        int fd = -1;
        foreach (var fifo in fifos)
            if ((fd = Open(fifo, OWriteOnly | ONonBlock)) >= 0)
                break;
        if (fd < 0)
            throw new ServerException($"The console of {name} (pid {pid}) cannot be reached: it has no input the launcher can type into. {typeIt}");
        try
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            fixed (byte* data = bytes)
                if (Write(fd, data, (nuint)bytes.Length) != bytes.Length)
                    throw new ServerException($"The console of {name} (pid {pid}) did not take the command. {typeIt}");
        }
        finally
        {
            _ = Close(fd);
        }
    }

    protected override void RequestStop(ServerRole role, int pid) => Signal(pid, SigTerm);

    protected override void ForceStop(int pid) => Signal(pid, SigKill);

    private static void Signal(int pid, int signal)
    {
        if (Kill(pid, signal) != 0 && Marshal.GetLastPInvokeError() == 1)
            throw new ServerException($"No permission to stop process {pid}; it belongs to another user.");
    }

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static partial int Kill(int pid, int signal);

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "write")]
    private static unsafe partial nint Write(int fd, byte* data, nuint count);

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int Close(int fd);
}
