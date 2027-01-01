using System.Globalization;
using Microsoft.Win32.SafeHandles;

namespace WowForeverLauncher.Core.Memory;

/// <summary>
/// Reads and writes /proc/&lt;pid&gt;/mem. Needs ptrace access: with kernel.yama.ptrace_scope = 1 that means the caller must be an ancestor
/// of the target, so the launcher starts the game itself ("proton run" keeps the Wine processes in the launcher's process tree).
/// </summary>
public sealed class LinuxProcessMemory : IProcessMemory
{
    private readonly int _pid;
    private readonly SafeFileHandle _mem;

    public LinuxProcessMemory(int pid)
    {
        _pid = pid;
        _mem = File.OpenHandle($"/proc/{pid}/mem", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
    }

    public static bool CanOpen(int pid)
    {
        try
        {
            using var h = File.OpenHandle($"/proc/{pid}/mem", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public IEnumerable<MemoryRegion> Regions()
    {
        foreach (var line in File.ReadLines($"/proc/{_pid}/maps"))
        {
            if (!TryParseMapsLine(line, out var region))
                continue;
            yield return region;
        }
    }

    /// <summary>"lo-hi perms offset dev inode [path]". Only readable regions are returned.</summary>
    internal static bool TryParseMapsLine(string line, out MemoryRegion region)
    {
        region = default;
        var parts = line.Split(' ', 6, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5)
            return false;
        var range = parts[0].Split('-');
        if (range.Length != 2
            || !long.TryParse(range[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var lo)
            || !long.TryParse(range[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hi))
            return false;
        var perms = parts[1];
        if (perms.Length < 4 || perms[0] != 'r')
            return false;
        var path = parts.Length > 5 ? parts[5].Trim() : "";
        bool writable = perms[1] == 'w';
        bool shared = perms[3] == 's';
        RegionKind kind;
        if (path.Length == 0 || path.StartsWith("[heap]", StringComparison.Ordinal) || path.StartsWith("[anon:", StringComparison.Ordinal))
            kind = shared ? RegionKind.Mapped : RegionKind.Private;
        else if (path.StartsWith("/memfd", StringComparison.Ordinal))
            kind = RegionKind.Mapped;
        else
            kind = RegionKind.Other;
        region = new MemoryRegion(lo, hi - lo, kind, writable);
        return true;
    }

    public int Read(long address, Span<byte> buffer)
    {
        try
        {
            return RandomAccess.Read(_mem, buffer, address);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    public bool Write(long address, ReadOnlySpan<byte> data)
    {
        try
        {
            RandomAccess.Write(_mem, data, address);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public void Dispose() => _mem.Dispose();
}
