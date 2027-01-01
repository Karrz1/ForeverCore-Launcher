namespace WowForeverLauncher.Core.Memory;

public enum RegionKind
{
    /// <summary>Anonymous read/write memory owned by the process (heap, VirtualAlloc). The game's key table lives here.</summary>
    Private,
    /// <summary>Shared or file-section views (they can alias the executable's image). Never written: the game's watchdog notices changes to its image.</summary>
    Mapped,
    /// <summary>Anything else (images, libraries).</summary>
    Other,
}

/// <param name="FileBacked">A <see cref="RegionKind.Mapped"/> region that is a view of a file on disk (never written). Mapped regions with no file behind them (shared anonymous memory) are not file backed.</param>
public readonly record struct MemoryRegion(long Base, long Size, RegionKind Kind, bool Writable, bool FileBacked = false);

/// <summary>Access to another process' memory: kernel32 on Windows, /proc/&lt;pid&gt;/mem on Linux, the Mach task port on macOS.</summary>
public interface IProcessMemory : IDisposable
{
    IEnumerable<MemoryRegion> Regions();

    /// <summary>Reads up to buffer.Length bytes; returns the number of bytes read, 0 when the range is unreadable.</summary>
    int Read(long address, Span<byte> buffer);

    /// <summary>Writes all of data or fails.</summary>
    bool Write(long address, ReadOnlySpan<byte> data);
}
