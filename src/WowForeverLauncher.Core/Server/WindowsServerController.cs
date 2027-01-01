using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Server;

/// <summary>bnetserver.exe / worldserver.exe on Windows.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsServerController : ServerControllerBase
{
    public WindowsServerController(ServerSettings settings, IPortInspector? ports = null)
        : base(settings, ports ?? new WindowsPortInspector())
    {
    }

    /// <summary>
    /// Starts the server in its own minimized console window, like the repack scripts. A console program only reads commands
    /// through its window, so its output cannot be redirected to <paramref name="consoleLog"/>; the servers' own logs are written as usual.
    /// </summary>
    protected override Process Spawn(ServerRole role, string binaryPath, IReadOnlyList<string> arguments, string consoleLog)
    {
        var start = new ProcessStartInfo(binaryPath)
        {
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Minimized,
            WorkingDirectory = Settings.ServerDir,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            return Process.Start(start) ?? throw new ServerException($"Could not start {Path.GetFileName(binaryPath)}.");
        }
        catch (Win32Exception e)
        {
            throw new ServerException($"Could not start {Path.GetFileName(binaryPath)}: {e.Message}");
        }
    }

    protected override IReadOnlyList<int> FindPids(string binaryPath)
    {
        var target = Path.GetFullPath(binaryPath);
        var found = new List<int>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(binaryPath)))
        {
            using (process)
            {
                if (HasExited(process))
                    continue;
                // Only this folder's program counts: one whose path cannot be read is not ours (see SystemMySqlProcesses.FindPids,
                // issue #39). The image path is read the way Task Manager reads it, which works for elevated processes too.
                if (WindowsProcessLister.ExecutablePath(process.Id) is { Length: > 0 } path && PackageHeal.SameProgram(Path.GetFullPath(path), target))
                    found.Add(process.Id);
            }
        }
        return found;
    }

    private static bool HasExited(Process process)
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

    protected override bool IsAlive(int pid)
    {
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

    protected override Task SendConsoleLine(ServerRole role, int pid, string line, CancellationToken cancel) => Task.Run(() =>
    {
        if (!WindowsConsole.TrySendLine((uint)pid, line, out var error))
            throw new ServerException($"The console of {(role == ServerRole.World ? "worldserver" : "bnetserver")} cannot be reached ({error}). Type the command in its window yourself.");
    }, cancel);

    /// <summary>
    /// The world server leaves its update loop and saves everyone only for the console command "server exit"; closing its
    /// window ends it at once without saving. The window is closed only when the console cannot be reached.
    /// </summary>
    protected override void RequestStop(ServerRole role, int pid)
    {
        if (role == ServerRole.World)
        {
            if (WindowsConsole.TrySendLine((uint)pid, "server exit", out var error))
                return;
            // e.g. a worldserver started as administrator by the package while the launcher is not: written down, so a report shows it
            Emit($"The worldserver console could not be reached ({error}), so its window is closed instead: characters may not be saved. "
                + "Next time type server exit in the worldserver window, or start the server from the launcher.");
        }
        try
        {
            using var process = Process.GetProcessById(pid);
            process.CloseMainWindow();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
        }
    }

    protected override void ForceStop(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
        }
    }
}

/// <summary>Types a line into the console window of another process, as if the user had.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsConsole
{
    private const uint GenericReadWrite = 0xC0000000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const ushort KeyEvent = 1;
    private const ushort VkReturn = 0x0D;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FreeConsole();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "WriteConsoleInputW")]
    private static extern bool WriteConsoleInput(IntPtr handle, InputRecord[] buffer, uint length, out uint written);

    [StructLayout(LayoutKind.Explicit, Size = 20)]
    private struct InputRecord
    {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public int KeyDown;
        [FieldOffset(8)] public ushort RepeatCount;
        [FieldOffset(10)] public ushort VirtualKeyCode;
        [FieldOffset(12)] public ushort VirtualScanCode;
        [FieldOffset(14)] public ushort UnicodeChar;
        [FieldOffset(16)] public uint ControlKeyState;
    }

    private static InputRecord Key(char c, ushort vk, bool down) =>
        new() { EventType = KeyEvent, KeyDown = down ? 1 : 0, RepeatCount = 1, VirtualKeyCode = vk, UnicodeChar = c };

    // AttachConsole is process-wide.
    private static readonly object Lock = new();

    public static bool TrySendLine(uint pid, string text, out string? error)
    {
        var records = new List<InputRecord>();
        foreach (var c in text)
        {
            records.Add(Key(c, 0, true));
            records.Add(Key(c, 0, false));
        }
        records.Add(Key('\r', VkReturn, true));
        records.Add(Key('\r', VkReturn, false));

        lock (Lock)
        {
            error = null;
            FreeConsole();
            try
            {
                if (!AttachConsole(pid))
                {
                    error = $"AttachConsole failed ({Marshal.GetLastWin32Error()})";
                    return false;
                }
                var input = CreateFile("CONIN$", GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (input == new IntPtr(-1))
                {
                    error = $"CONIN$ failed ({Marshal.GetLastWin32Error()})";
                    return false;
                }
                try
                {
                    if (!WriteConsoleInput(input, records.ToArray(), (uint)records.Count, out var written) || written != records.Count)
                    {
                        error = $"WriteConsoleInput failed ({Marshal.GetLastWin32Error()})";
                        return false;
                    }
                    return true;
                }
                finally
                {
                    CloseHandle(input);
                }
            }
            finally
            {
                FreeConsole();
            }
        }
    }
}
