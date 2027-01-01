using System.Diagnostics;
using System.Globalization;

namespace WowForeverLauncher.Core.Setup;

/// <summary>Free room on the disk a folder is on (the install needs about 50 GB while it builds the game data).</summary>
public static class DiskSpace
{
    /// <summary>The bytes free for this user on the disk holding <paramref name="path"/> (the folder need not exist yet); null when it cannot be told.</summary>
    public static long? FreeBytes(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows())
                return Path.GetPathRoot(full) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null;
            while (!Directory.Exists(full) && Path.GetDirectoryName(full) is { Length: > 0 } parent)
                full = parent;
            var start = new ProcessStartInfo("df") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("-Pk");
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(full);
            using var process = Process.Start(start);
            if (process is null)
                return null;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? ParseDf(output) : null;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The "Available" column (1024-byte blocks) of the last line of POSIX <c>df -Pk</c> output, in bytes; null when it is not there.</summary>
    public static long? ParseDf(string output)
    {
        var last = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        var columns = last?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return columns is { Length: >= 4 } && long.TryParse(columns[3], NumberStyles.None, CultureInfo.InvariantCulture, out var kilobytes) ? kilobytes * 1024 : null;
    }

    /// <summary>"212 GB", "1.3 TB": the size the way a player reads it (powers of 1024, like the file manager).</summary>
    public static string Format(long bytes)
    {
        const double gb = 1024d * 1024 * 1024;
        var value = bytes / gb;
        return value >= 1024 ? string.Create(CultureInfo.InvariantCulture, $"{value / 1024:0.#} TB") : string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, Math.Round(value)):0} GB");
    }
}
