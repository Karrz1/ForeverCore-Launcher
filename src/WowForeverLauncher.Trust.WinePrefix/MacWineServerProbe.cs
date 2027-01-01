using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WowForeverLauncher.Trust.WinePrefix;

/// <summary>The arguments and environment of a process as <c>sysctl kern.procargs2</c> reports them (what <c>ps eww</c> prints).</summary>
public sealed record ProcessArguments(string ExecutablePath, IReadOnlyList<string> Arguments, IReadOnlyList<string> Environment)
{
    /// <summary>
    /// Reads a KERN_PROCARGS2 buffer: an int argc, the executable path, NUL padding, argc argument strings, then the environment strings up to the
    /// first empty one. Null when the buffer is too short or argc does not fit.
    /// </summary>
    public static ProcessArguments? Parse(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < sizeof(int))
            return null;
        var argc = BitConverter.ToInt32(buffer[..sizeof(int)]);
        var position = sizeof(int);
        if (argc < 0 || NextString(buffer, ref position) is not { } executable)
            return null;
        while (position < buffer.Length && buffer[position] == 0)
            position++;
        var arguments = new List<string>();
        for (var i = 0; i < argc; i++)
        {
            if (NextString(buffer, ref position) is not { } argument)
                return null;
            arguments.Add(argument);
        }
        var environment = new List<string>();
        while (NextString(buffer, ref position) is { Length: > 0 } variable)
            environment.Add(variable);
        return new ProcessArguments(executable, arguments, environment);
    }

    /// <summary>The value of an environment variable, or null.</summary>
    public string? Variable(string name) =>
        Environment.FirstOrDefault(v => v.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];

    private static string? NextString(ReadOnlySpan<byte> buffer, ref int position)
    {
        if (position >= buffer.Length)
            return null;
        var end = buffer[position..].IndexOf((byte)0);
        var text = Encoding.UTF8.GetString(end < 0 ? buffer[position..] : buffer.Slice(position, end));
        position = end < 0 ? buffer.Length : position + end + 1;
        return text;
    }
}

/// <summary>
/// macOS: finds wineserver processes by name and reads each one's environment through <c>sysctl kern.procargs2</c> (allowed for the user's own
/// processes), which holds its WINEPREFIX. Without WINEPREFIX Wine uses <c>$HOME/.wine</c>. This covers Homebrew and Apple Game Porting Toolkit
/// Wine, CrossOver and Whisky: their wineservers are all called wineserver.
/// </summary>
public sealed class MacWineServerProbe : IWineServerProbe
{
    private const int CtlKern = 1, KernProcArgs2 = 49;

    [DllImport("libSystem", SetLastError = true)]
    private static extern int sysctl(int[] name, uint nameLength, byte[]? oldValue, ref nuint oldLength, IntPtr newValue, nuint newLength);

    public bool IsRunning(string prefixDirectory)
    {
        var wanted = WinePaths.Normalize(prefixDirectory);
        foreach (var process in Process.GetProcessesByName("wineserver"))
        {
            using (process)
            {
                if (ReadArguments(process.Id) is { } arguments && WinePrefixOf(arguments) is { } prefix && WinePaths.Normalize(prefix) == wanted)
                    return true;
            }
        }
        return false;
    }

    /// <summary>The prefix a wineserver with this environment serves.</summary>
    internal static string? WinePrefixOf(ProcessArguments wineserver) =>
        wineserver.Variable("WINEPREFIX") is { Length: > 0 } prefix
            ? prefix
            : wineserver.Variable("HOME") is { Length: > 0 } home ? Path.Combine(home, ".wine") : null;

    /// <summary>The arguments and environment of a process of this user; null when the system does not tell (another user's or a protected process, or one that ended).</summary>
    internal static ProcessArguments? ReadArguments(int pid)
    {
        int[] mib = [CtlKern, KernProcArgs2, pid];
        nuint length = 0;
        if (sysctl(mib, (uint)mib.Length, null, ref length, IntPtr.Zero, 0) != 0 || length == 0)
            return null;
        var buffer = new byte[length];
        if (sysctl(mib, (uint)mib.Length, buffer, ref length, IntPtr.Zero, 0) != 0)
            return null;
        return ProcessArguments.Parse(buffer.AsSpan(0, (int)length));
    }
}

internal static class WinePaths
{
    /// <summary>The full path without a trailing slash, symbolic links resolved; macOS volumes are case-insensitive unless formatted otherwise, so it is compared in lower case there.</summary>
    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('/');
        try
        {
            full = new DirectoryInfo(full).ResolveLinkTarget(true)?.FullName.TrimEnd('/') ?? full;
        }
        catch (IOException)
        {
        }
        return OperatingSystem.IsMacOS() ? full.ToLowerInvariant() : full;
    }
}
