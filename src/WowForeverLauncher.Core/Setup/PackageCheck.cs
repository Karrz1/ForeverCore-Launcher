using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Setup;

/// <summary>
/// <c>Translocated</c>, <c>DiskImage</c> and <c>Quarantined</c> are macOS only: the app runs from the hidden read-only copy
/// Gatekeeper makes of a downloaded app, from a mounted disk image, or the package carries the download's quarantine mark.
/// </summary>
public enum PackageProblemKind { Temp, Missing, Path, Translocated, DiskImage, Quarantined, Cloud }

/// <summary>What is wrong with the way the launcher or its package was put on this PC.</summary>
/// <param name="Folder">The temporary folder the launcher runs from, or the package folder (with a path the install refuses, with files missing, or quarantined); on macOS the app that was translocated or the disk image volume it runs from.</param>
/// <param name="Missing">The files of the package list that are missing or short (kind <see cref="PackageProblemKind.Missing"/>).</param>
public sealed record PackageProblem(PackageProblemKind Kind, string Folder, IReadOnlyList<string> Missing);

/// <summary>
/// The checks the launcher makes before anything is set up, each one a plain sentence for the player instead of an install that stops later or a
/// server that never starts: the launcher runs from a temporary folder (it was opened from inside the archive), the package was not unpacked
/// completely, and a package that still has to be installed sits in a folder whose path the install refuses.
/// <para>
/// The list check: <c>repack/package-files.txt</c> is written when the package is built and lists every file with its size
/// (<c>size&lt;TAB&gt;path</c> per line, paths relative to the package folder). An unpack that stopped half-way leaves files missing or short,
/// and an install from it ends with an empty world database. The launcher program itself is not checked: it is running, and a hotfix or its
/// own update can replace it without a new list.
/// </para>
/// </summary>
public static partial class PackageCheck
{
    public const string ListFile = "package-files.txt";

    /// <summary>The names of the launcher program in a package, skipped by the list check.</summary>
    public static readonly IReadOnlyList<string> LauncherPrograms = ["WoWForeverLauncher.exe", "WowForeverLauncher", "WoWForeverLauncher.exe.new"];

    /// <summary>
    /// The first problem, or null. <paramref name="launcherDir"/> is the folder of the launcher program; <paramref name="candidates"/> are the folders
    /// the package can be in (the program's folder, the folder above the server folder). The temporary folder is the system's unless given.
    /// <paramref name="mac"/> answers the macOS questions (default: the real ones on a Mac, none elsewhere). <paramref name="ownServer"/> is false when the
    /// selected server is not this PC's own one (a friend's server, joined with a code or added by hand): the package is then only the game's launcher,
    /// and the checks of a package that still has to be installed (<see cref="InstallProblem"/>) wait until the install is opened.
    /// </summary>
    public static PackageProblem? Find(string launcherDir, IEnumerable<string?> candidates, string? tempFolder = null, MacPlaces? mac = null, bool ownServer = true)
    {
        mac ??= OperatingSystem.IsMacOS() ? MacPlaces.ThisMac : null;
        try
        {
            var here = Path.GetFullPath(launcherDir).TrimEnd('\\', '/');
            // Before the temporary folder: the translocated copy is inside it, and "move the app" is the advice that helps, not "extract it".
            if (mac is not null && MacPlaces.IsTranslocated(here))
                return new PackageProblem(PackageProblemKind.Translocated, MacPlaces.AppBundleOf(here) ?? here, []);
            if (mac is not null && MacPlaces.VolumeOf(here) is { } volume && mac.IsReadOnlyVolume(volume))
                return new PackageProblem(PackageProblemKind.DiskImage, volume, []);

            var temp = Path.GetFullPath(tempFolder ?? Path.GetTempPath()).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (mac is not null)
            {
                temp = Canonical(temp);
                here = Canonical(here);
            }
            if ((here + Path.DirectorySeparatorChar).StartsWith(temp, PathComparison))
                return new PackageProblem(PackageProblemKind.Temp, here, []);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }

        if (FindRoot([.. candidates]) is not { } root || File.Exists(Path.Combine(root, "secrets", "first-login.txt")))
            return null;
        var missing = MissingFiles(root);
        if (missing.Count > 0)
            return new PackageProblem(PackageProblemKind.Missing, root, missing);
        return ownServer ? InstallProblem(root, mac) : null;
    }

    /// <summary>
    /// What stops the install of the package in <paramref name="root"/>, or null (also when it needs no install): the package carries the
    /// download's quarantine mark (macOS), or it sits in a folder whose path the install refuses or that OneDrive copies to the internet. Asked at the start while this PC's own server
    /// is selected, and again before the install window opens.
    /// </summary>
    public static PackageProblem? InstallProblem(string root, MacPlaces? mac = null, IEnumerable<string?>? cloudFolders = null)
    {
        mac ??= OperatingSystem.IsMacOS() ? MacPlaces.ThisMac : null;
        if (!NeedsInstall(root))
            return null;
        // A package unpacked by the Finder from a download keeps the quarantine mark on every file; the first start of its programs is then refused.
        if (mac is not null && new[] { root, Path.Combine(root, "mysql", "bin", "mysqld") }.Any(p => mac.HasQuarantine(p)))
            return new PackageProblem(PackageProblemKind.Quarantined, root, []);
        if (!PathUsable(root))
            return new PackageProblem(PackageProblemKind.Path, root, []);
        return InCloudFolder(root, cloudFolders ?? OneDriveFolders()) ? new PackageProblem(PackageProblemKind.Cloud, root, []) : null;
    }

    /// <summary>
    /// The folders OneDrive keeps in the cloud. Windows moves the Desktop and Documents into it by itself, so a package unpacked on the Desktop
    /// lands there without the player knowing; OneDrive then locks and copies the database files while MySQL writes them.
    /// </summary>
    private static IEnumerable<string?> OneDriveFolders() => OperatingSystem.IsWindows()
        ? new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Select(Environment.GetEnvironmentVariable)
        : [];

    internal static bool InCloudFolder(string root, IEnumerable<string?> cloudFolders)
    {
        var here = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return cloudFolders.Any(c => !string.IsNullOrWhiteSpace(c) && here.StartsWith(c.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, PathComparison));
    }

    /// <summary>
    /// The path in the form the system's temporary folder and a program's own folder can be compared in: macOS reports the temporary folder as
    /// <c>/var/folders/...</c> and the same place as <c>/private/var/folders/...</c> (<c>/var</c>, <c>/tmp</c> and <c>/etc</c> are links into <c>/private</c>).
    /// </summary>
    internal static string Canonical(string path) => path.StartsWith("/private/", StringComparison.Ordinal) ? path["/private".Length..] : path;

    /// <summary>Windows and macOS volumes are case-insensitive unless formatted otherwise (APFS default); a false match only gives an unneeded warning.</summary>
    private static StringComparison PathComparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// The package folder: the first of the given folders (or the folder above it, for the repack folder) that has the install script or the file
    /// list; null when none does (the launcher alone, a source checkout).
    /// </summary>
    public static string? FindRoot(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;
            var dir = candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(Path.GetFileName(dir), "repack", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(dir) is { Length: > 0 } parent)
                dir = parent;
            if (File.Exists(Path.Combine(dir, "repack", ListFile)) || File.Exists(Path.Combine(dir, "repack", "install.ps1")))
                return dir;
        }
        return null;
    }

    /// <summary>A package with no server of its own set up yet (see <see cref="HasOwnServer"/>): the install has not been run.</summary>
    public static bool NeedsInstall(string root) =>
        File.Exists(Path.Combine(root, "repack", "install.ps1"))
        && File.Exists(Path.Combine(root, "mysql", "bin", "mysqld" + (OperatingSystem.IsWindows() ? ".exe" : "")))
        && !HasOwnServer(root);

    /// <summary>
    /// The old launcher's rule (Setup.HasOwnServer): the install finished (it writes <c>secrets/first-login.txt</c> last), or it got past
    /// the parts a server needs (the program, its settings, the databases, the certificates) and stopped later, at the add-on, the
    /// shortcuts or the first account. Such a folder runs its server fine; 0.1.37.5 looked only at first-login.txt and offered the
    /// install again at every start (player report 18 Nov).
    /// </summary>
    public static bool HasOwnServer(string root) =>
        File.Exists(Path.Combine(root, "secrets", "first-login.txt"))
        || (File.Exists(Path.Combine(root, "server", "worldserver" + (OperatingSystem.IsWindows() ? ".exe" : "")))
            && File.Exists(Path.Combine(root, "server", "worldserver.conf"))
            && File.Exists(Path.Combine(root, "server", "bnetserver.conf"))
            && Directory.Exists(Path.Combine(root, "mysql-data", "auth"))
            && File.Exists(Path.Combine(root, "certs", "chain.pem")));

    /// <summary>
    /// Whether the install accepts this folder (step 1 of install.ps1). Windows: no white space in the path, the server scripts cannot run there.
    /// Linux and macOS: spaces are fine, but MySQL cannot open a folder whose path has other than plain English letters.
    /// </summary>
    public static bool PathUsable(string root) => OperatingSystem.IsWindows() ? !WhiteSpace().IsMatch(root) : !NotPlainAscii().IsMatch(root);

    [GeneratedRegex(@"\s")]
    private static partial Regex WhiteSpace();

    [GeneratedRegex(@"[^\x20-\x7E]")]
    private static partial Regex NotPlainAscii();

    /// <summary>
    /// Files of the list that are not there or have another size, in list order. Empty when the list is missing, when the install has been through
    /// (<c>secrets/first-login.txt</c>) and when a database exists (<c>mysql-data</c>: the install removes the dumps once they are imported).
    /// </summary>
    public static IReadOnlyList<string> MissingFiles(string root, IEnumerable<string>? skip = null)
    {
        var missing = new List<string>();
        try
        {
            var list = Path.Combine(root, "repack", ListFile);
            if (!File.Exists(list) || Directory.Exists(Path.Combine(root, "mysql-data")) || File.Exists(Path.Combine(root, "secrets", "first-login.txt")))
                return missing;
            var skipped = new HashSet<string>(skip ?? LauncherPrograms, StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadLines(list))
            {
                var parts = line.Split('\t', 2);
                if (parts.Length != 2 || !long.TryParse(parts[0], out var size) || parts[1].Trim().Length == 0)
                    continue;
                var relative = parts[1].Trim().Replace('\\', '/');
                if (skipped.Contains(Path.GetFileName(relative)))
                    continue;
                var info = new FileInfo(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!info.Exists || info.Length != size)
                    missing.Add(relative);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return missing;
    }
}
