using System.Runtime.InteropServices;

namespace WowForeverLauncher.Core.Bots;

/// <summary>Reads /proc. <paramref name="procRoot"/> is injectable so tests can point it at a fake tree.</summary>
public sealed class LinuxProcessLister(string procRoot = "/proc") : IProcessLister
{
    public Task<IReadOnlyList<ProcessEntry>> ListAsync(IReadOnlyCollection<string> namePrefixes, CancellationToken cancel)
    {
        var found = new List<ProcessEntry>();
        IEnumerable<string> dirs;
        try
        {
            dirs = Directory.EnumerateDirectories(procRoot).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult<IReadOnlyList<ProcessEntry>>(found);
        }
        foreach (var dir in dirs)
        {
            cancel.ThrowIfCancellationRequested();
            if (!int.TryParse(Path.GetFileName(dir), out var pid))
                continue;
            try
            {
                var name = File.ReadAllText(Path.Combine(dir, "comm")).Trim();
                if (!namePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var argv = File.ReadAllText(Path.Combine(dir, "cmdline")).Split('\0', StringSplitOptions.RemoveEmptyEntries);
                var executable = argv.Length > 0 ? argv[0] : ExeLink(dir);
                found.Add(new ProcessEntry(pid, name, executable, string.Join(' ', argv)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The process ended while it was read, or belongs to someone else.
            }
        }
        return Task.FromResult<IReadOnlyList<ProcessEntry>>(found);
    }

    private static string ExeLink(string dir)
    {
        try
        {
            return new FileInfo(Path.Combine(dir, "exe")).LinkTarget ?? "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}

/// <summary>
/// macOS has no /proc: <c>ps</c> lists every process with the path it was started by, and a second <c>ps</c> per match reads its arguments.
/// The path (not the bare name) is reported as <see cref="ProcessEntry.Executable"/>, as argv[0] is on Linux, so "is it the launcher's own" checks compare alike.
/// </summary>
public sealed class MacProcessLister(IProcessRunner runner) : IProcessLister
{
    public async Task<IReadOnlyList<ProcessEntry>> ListAsync(IReadOnlyCollection<string> namePrefixes, CancellationToken cancel)
    {
        var found = new List<ProcessEntry>();
        foreach (var (pid, path) in ParseList(await RunPsAsync(["-axww", "-o", "pid=,comm="], cancel)))
        {
            var name = Path.GetFileName(path);
            if (!namePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                continue;
            var args = (await RunPsAsync(["-ww", "-o", "command=", "-p", pid.ToString(System.Globalization.CultureInfo.InvariantCulture)], cancel)).Trim();
            if (args.Length == 0)
                continue; // it ended since the first listing
            found.Add(new ProcessEntry(pid, name, path, args));
        }
        return found;
    }

    private async Task<string> RunPsAsync(string[] arguments, CancellationToken cancel)
    {
        try
        {
            return (await runner.RunAsync(new ProcessSpec("/bin/ps", arguments), cancel)).Output;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    /// <summary>Lines of <c>ps -o pid=,comm=</c>: a pid, then the executable path to the end of the line (it may hold spaces).</summary>
    public static IReadOnlyList<(int Pid, string Path)> ParseList(string output)
    {
        var rows = new List<(int, string)>();
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var space = line.IndexOf(' ');
            if (space > 0 && int.TryParse(line.AsSpan(0, space), out var pid) && line[(space + 1)..].Trim() is { Length: > 0 } path)
                rows.Add((pid, path));
        }
        return rows;
    }
}

/// <summary>
/// Windows: the process list and, for the processes whose name matches, the executable path and command line, read through the system
/// calls Task Manager uses (no process started). 0.1.40 asked PowerShell's CIM cmdlet instead, once per look: with the bot chat's python
/// or Ollama running that was a PowerShell every few seconds, the "Transient processes" at 20% of the CPU in Task Manager (a player, 29 and
/// 30 Nov 2026). A process of another user or an elevated one gives its name only, as CIM did without rights.
/// <paramref name="running"/> and <paramref name="details"/> are injectable for the tests.
/// </summary>
public sealed partial class WindowsProcessLister(
    Func<IReadOnlyList<(int Pid, string Name)>>? running = null,
    Func<int, (string Executable, string CommandLine)>? details = null) : IProcessLister
{
    public Task<IReadOnlyList<ProcessEntry>> ListAsync(IReadOnlyCollection<string> namePrefixes, CancellationToken cancel)
    {
        var found = new List<ProcessEntry>();
        foreach (var (pid, name) in (running ?? Running)())
        {
            cancel.ThrowIfCancellationRequested();
            if (!namePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                continue;
            var (executable, commandLine) = (details ?? Details)(pid);
            found.Add(new ProcessEntry(pid, name, executable, commandLine));
        }
        return Task.FromResult<IReadOnlyList<ProcessEntry>>(found);
    }

    /// <summary>The running processes and their names (Process.ProcessName: no .exe).</summary>
    private static IReadOnlyList<(int Pid, string Name)> Running()
    {
        var list = new List<(int, string)>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    list.Add((p.Id, p.ProcessName));
                }
                catch (InvalidOperationException)
                {
                    // it ended while the list was read
                }
            }
        }
        return list;
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60;   // Windows 8.1 and later

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(nint process, uint flags, char* name, ref int size);

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQueryInformationProcess(nint process, int infoClass, void* info, int length, out int returnLength);

    /// <summary>The executable path and command line of <paramref name="pid"/>; empty where the process cannot be opened or has ended.</summary>
    internal static (string Executable, string CommandLine) Details(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == 0)
            return ("", "");
        try
        {
            return (Executable(handle), CommandLine(handle));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>Only the executable path of <paramref name="pid"/> (the status polls compare paths, the command line is not needed); empty where it
    /// cannot be opened or has ended.</summary>
    internal static string ExecutablePath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == 0)
            return "";
        try
        {
            return Executable(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static unsafe string Executable(nint handle)
    {
        var buffer = new char[32768];
        int size = buffer.Length;
        fixed (char* name = buffer)
            return QueryFullProcessImageNameW(handle, 0, name, ref size) ? new string(name, 0, size) : "";
    }

    private static unsafe string CommandLine(nint handle)
    {
        // a UNICODE_STRING (length in bytes, maximum, pointer) followed by the text it points to, all in the one buffer
        NtQueryInformationProcess(handle, ProcessCommandLineInformation, null, 0, out var size);
        if (size < 2 * IntPtr.Size || size > 1 << 20)
            return "";
        var buffer = new byte[size];
        fixed (byte* start = buffer)
        {
            if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, start, size, out _) != 0)
                return "";
            int bytes = *(ushort*)start;
            var text = *(byte**)(start + IntPtr.Size);
            if (bytes == 0 || text < start || text + bytes > start + size)
                return "";
            return new string((char*)text, 0, bytes / 2);
        }
    }
}
