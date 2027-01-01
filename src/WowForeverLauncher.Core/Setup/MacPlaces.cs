using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Setup;

/// <summary>
/// What macOS knows about where the launcher and its package sit, for <see cref="PackageCheck"/>. The two questions that need the system are
/// delegates so tests answer them: whether a mounted volume is read-only (a disk image), and whether a file carries the
/// <c>com.apple.quarantine</c> attribute that downloads from a browser get.
/// </summary>
public sealed partial record MacPlaces(Func<string, bool> IsReadOnlyVolume, Func<string, bool> HasQuarantine)
{
    public const string QuarantineAttribute = "com.apple.quarantine";

    /// <summary>The answers of this Mac: the <c>mount</c> table and <c>getxattr</c>.</summary>
    public static MacPlaces ThisMac { get; } = new(ReadOnlyVolumeInMountTable, HasQuarantineAttribute);

    /// <summary>
    /// Gatekeeper runs a downloaded app that was not moved by the user from a hidden, read-only copy of it ("App Translocation") under
    /// <c>/private/var/folders/.../T/AppTranslocation/&lt;id&gt;/d/</c>. From there the package next to the app cannot be seen.
    /// </summary>
    public static bool IsTranslocated(string path) => path.Contains("/AppTranslocation/", StringComparison.Ordinal);

    /// <summary>The mounted volume (<c>/Volumes/Name</c>) a path is on, or null for a path on the startup disk.</summary>
    public static string? VolumeOf(string path)
    {
        const string prefix = "/Volumes/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        var end = path.IndexOf('/', prefix.Length);
        var volume = end < 0 ? path : path[..end];
        return volume.Length > prefix.Length ? volume : null;
    }

    /// <summary>The <c>Name.app</c> folder a path is inside (the path up to and including it), or null.</summary>
    public static string? AppBundleOf(string path)
    {
        var at = path.IndexOf(".app/", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return path.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? path : null;
        return path[..(at + ".app".Length)];
    }

    /// <summary>
    /// The mount points the output of <c>mount</c> marks <c>read-only</c>, for example
    /// <c>/dev/disk4s1 on /Volumes/WoW Forever (hfs, local, nodev, nosuid, read-only, noowners, quarantine)</c>. The mount point can hold spaces.
    /// </summary>
    public static IReadOnlySet<string> ReadOnlyMountPoints(string mountOutput)
    {
        var points = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in mountOutput.Split('\n'))
        {
            var m = MountLine().Match(line.TrimEnd());
            if (m.Success && m.Groups[2].Value.Split(',').Any(flag => flag.Trim() == "read-only"))
                points.Add(m.Groups[1].Value);
        }
        return points;
    }

    [GeneratedRegex(@"^.+? on (.+) \(([^()]*)\)$")]
    private static partial Regex MountLine();

    /// <summary>True when <paramref name="volume"/> is one of the read-only mount points of <paramref name="mountOutput"/>.</summary>
    public static bool IsReadOnlyIn(string mountOutput, string volume) => ReadOnlyMountPoints(mountOutput).Contains(volume);

    private static bool ReadOnlyVolumeInMountTable(string volume)
    {
        try
        {
            using var mount = Process.Start(new ProcessStartInfo("/sbin/mount") { UseShellExecute = false, RedirectStandardOutput = true });
            if (mount is null)
                return false;
            var output = mount.StandardOutput.ReadToEnd();
            mount.WaitForExit();
            return IsReadOnlyIn(output, volume);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }

    [DllImport("libSystem", EntryPoint = "getxattr", SetLastError = true)]
    private static extern nint GetXattr(string path, string name, IntPtr value, nuint size, uint position, int options);

    private static bool HasQuarantineAttribute(string path)
    {
        try
        {
            return GetXattr(path, QuarantineAttribute, IntPtr.Zero, 0, 0, 0) >= 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
