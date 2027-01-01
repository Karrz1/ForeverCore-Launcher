using System.Runtime.Versioning;
using Microsoft.Win32;

namespace WowForeverLauncher.Core.Client;

/// <summary>A folder to search for a client, and how many folder levels below it to look.</summary>
public readonly record struct SearchRoot(string Path, int MaxDepth);

/// <summary>Where this platform keeps the traces of an installed WoW client.</summary>
public interface IClientLocator
{
    /// <summary>Install paths Battle.net recorded in its product database (any folder of the game, not checked to exist).</summary>
    IReadOnlyList<string> BattleNetProductPaths();

    /// <summary>Install folders the system or a launcher says hold the game, plus the ones the player listed.</summary>
    IReadOnlyList<string> InstalledPaths();

    /// <summary>Where to look for a client folder when nothing recorded it.</summary>
    IReadOnlyList<SearchRoot> SearchRoots();

    /// <summary>Folder names the search never enters.</summary>
    IReadOnlySet<string> SkippedFolders { get; }

    /// <summary>
    /// The locator of this platform. <paramref name="extraRoots"/> are more folders to search (the App fills them from the runner in use);
    /// <paramref name="productDbFiles"/> are Battle.net product.db files the caller knows of; <paramref name="mapWindowsPath"/> maps their paths (Unix only).
    /// </summary>
    public static IClientLocator Create(IReadOnlyList<string>? userDirs = null, IEnumerable<string>? extraRoots = null,
        IEnumerable<string>? productDbFiles = null, Func<string, string?>? mapWindowsPath = null) =>
        OperatingSystem.IsWindows()
            ? new WindowsClientLocator([.. userDirs ?? [], .. extraRoots ?? []])
            : new UnixClientLocator(userDirs ?? [], extraRoots, productDbFiles, mapWindowsPath, macOS: OperatingSystem.IsMacOS());
}

/// <summary>
/// Linux, macOS and other Unix, independent of how the game is run: the folders the player listed, extra roots a
/// runner preset supplies (<paramref name="extraRoots"/>), and generic places for a game folder (home, /opt, /mnt, /data, /games, /srv, mounted disks).
/// each folder in <paramref name="applicationsRoot"/> (<c>/Applications</c>) and in ~/Applications that holds a <c>.build.info</c> or a game
/// folder, ~/Games, the Wine prefixes of Homebrew/Game Porting Toolkit (<c>~/.wine</c>), CrossOver and Whisky bottles (<c>drive_c</c> of each) and
/// every volume in /Volumes except the startup disk. Battle.net's product.db files (<paramref name="productDbFiles"/>, found by the caller) name install paths in the Windows form
/// (<c>C:\...</c>, <c>Z:/...</c>); <paramref name="mapWindowsPath"/> turns such a path into a local one (default: only <c>Z:</c>, the
/// drive that maps the filesystem root, is understood).
/// </summary>
public sealed class UnixClientLocator : IClientLocator
{
    private static readonly string[] SystemFolders =
    [
        "proc", "sys", "dev", "run", "boot", "usr", "bin", "sbin", "lib", "lib32", "lib64", "etc", "var", "tmp", "snap", "lost+found", "root", "node_modules",
    ];

    // "windows" is the C:\Windows of a Wine prefix, thousands of files that never hold a game.
    private static readonly string[] MacSystemFolders =
    [
        "System", "Library", "private", "usr", "bin", "sbin", "dev", "cores", "var", "etc", "tmp", "windows", "lost+found", "node_modules",
        ".Trash", ".Spotlight-V100", ".fseventsd", ".DocumentRevisions-V100", ".TemporaryItems",
    ];

    private static readonly string[] MacSystemPaths =
        ["/System", "/Library", "/private", "/usr", "/var", "/bin", "/sbin", "/dev", "/opt/homebrew", "/cores", "/Volumes/Macintosh HD"];

    private static readonly string[] BuiltInRoots = ["/opt", "/mnt", "/data", "/games", "/srv"];

    private readonly string home;
    private readonly bool macOS;
    private readonly string applicationsRoot;
    private readonly IReadOnlyList<string> userDirs;
    private readonly IReadOnlyList<string> extraRoots;
    private readonly IReadOnlyList<string> productDbFiles;
    private readonly Func<string, string?> mapWindowsPath;
    private readonly Func<IEnumerable<string>> mountPoints;

    public UnixClientLocator(IReadOnlyList<string> userDirs, IEnumerable<string>? extraRoots = null, IEnumerable<string>? productDbFiles = null,
        Func<string, string?>? mapWindowsPath = null, string? home = null, Func<IEnumerable<string>>? mountPoints = null, bool macOS = false, string applicationsRoot = "/Applications")
    {
        this.home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        this.macOS = macOS;
        this.applicationsRoot = applicationsRoot;
        this.userDirs = userDirs.Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
        this.extraRoots = (extraRoots ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
        this.productDbFiles = (productDbFiles ?? []).ToList();
        this.mapWindowsPath = mapWindowsPath ?? RootDriveOnly;
        this.mountPoints = mountPoints ?? (macOS ? MacVolumes : FixedMounts);
        SkippedFolders = new HashSet<string>(macOS ? MacSystemFolders : SystemFolders, StringComparer.Ordinal);
    }

    public IReadOnlySet<string> SkippedFolders { get; }

    /// <summary>"Z:/data/wow" is "/data/wow"; any other drive is unknown without the runner that owns it.</summary>
    private static string? RootDriveOnly(string windowsPath) =>
        windowsPath.Length >= 3 && char.ToUpperInvariant(windowsPath[0]) == 'Z' && windowsPath[1] == ':' ? "/" + windowsPath[2..].Replace('\\', '/').TrimStart('/') : null;

    public IReadOnlyList<string> BattleNetProductPaths()
    {
        var result = new List<string>();
        foreach (var db in productDbFiles)
        {
            foreach (var p in BattleNetProductDb.ReadPaths(db))
            {
                // a macOS install path is already local; a Windows-form one (Wine) goes through the mapper
                if ((p.StartsWith('/') ? p : mapWindowsPath(p)) is { } local && !result.Contains(local))
                    result.Add(local);
            }
        }
        return result;
    }

    public IReadOnlyList<string> InstalledPaths() => userDirs.Concat(extraRoots).Where(Directory.Exists).ToList();

    public IReadOnlyList<SearchRoot> SearchRoots()
    {
        var roots = new List<SearchRoot>();
        foreach (var d in userDirs.Concat(extraRoots))
            roots.Add(new SearchRoot(d, 3));
        roots.Add(new SearchRoot(home, 1));
        foreach (var name in new[] { "Desktop", "Downloads", "Documents", "Games" })
            roots.Add(new SearchRoot(Path.Combine(home, name), 3));
        if (macOS)
            AddMacRoots(roots);
        else
            AddLinuxRoots(roots);
        foreach (var mount in mountPoints())
            roots.Add(new SearchRoot(mount, 3));
        if (!macOS)
            roots.Add(new SearchRoot("/", 2));
        return roots.Where(r => Directory.Exists(r.Path)).DistinctBy(r => r.Path).ToList();
    }

    private void AddLinuxRoots(List<SearchRoot> roots)
    {
        foreach (var d in BuiltInRoots)
            roots.Add(new SearchRoot(d, 3));
        var user = Path.GetFileName(home.TrimEnd('/'));
        foreach (var d in new[] { Path.Combine("/media", user), Path.Combine("/run/media", user) })
            roots.Add(new SearchRoot(d, 3));
    }

    /// <summary>
    /// The places of a macOS client: the native client Battle.net installs in <c>/Applications/World of Warcraft</c>, any folder of the Applications
    /// folders that holds a client (<c>.build.info</c> or a game folder; the apps themselves are not searched), and the Wine prefixes of the front ends.
    /// A prefix's C: drive is searched from <c>drive_c</c>, which reaches <c>Program Files</c> and <c>Program Files (x86)</c> and the game folder inside them.
    /// </summary>
    private void AddMacRoots(List<SearchRoot> roots)
    {
        var userApplications = Path.Combine(home, "Applications");
        roots.Add(new SearchRoot(Path.Combine(applicationsRoot, "World of Warcraft"), 1));
        roots.Add(new SearchRoot(applicationsRoot, 1));
        roots.Add(new SearchRoot(userApplications, 1));
        foreach (var applications in new[] { applicationsRoot, userApplications })
        {
            try
            {
                if (!Directory.Exists(applications))
                    continue;
                foreach (var folder in Directory.EnumerateDirectories(applications).Order(StringComparer.Ordinal))
                {
                    if (!folder.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && new DirectoryInfo(folder).LinkTarget is null && HoldsClient(folder))
                        roots.Add(new SearchRoot(folder, 1));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        roots.Add(new SearchRoot(Path.Combine(home, ".wine", "drive_c"), 3));
        foreach (var bottles in new[]
                 {
                     Path.Combine(home, "Library", "Application Support", "CrossOver", "Bottles"),
                     Path.Combine(home, "Library", "Containers", "com.isaacmarovitz.Whisky", "Bottles"),
                 })
        {
            try
            {
                if (Directory.Exists(bottles))
                    roots.AddRange(Directory.EnumerateDirectories(bottles).Order(StringComparer.Ordinal).Select(b => new SearchRoot(Path.Combine(b, "drive_c"), 3)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool HoldsClient(string folder) =>
        File.Exists(Path.Combine(folder, BuildInfoFile.FileName)) || ClientLayout.All.Any(l => Directory.Exists(Path.Combine(folder, l.Folder)));

    /// <summary>
    /// macOS: every volume in /Volumes. The startup disk is there too, as a link to / ("Macintosh HD" or whatever the player named it), and
    /// searching it would walk the whole system, so links and the system folders of <see cref="MacSystemPaths"/> are left out.
    /// </summary>
    private static IEnumerable<string> MacVolumes()
    {
        var result = new List<string>();
        try
        {
            foreach (var volume in Directory.EnumerateDirectories("/Volumes").Order(StringComparer.Ordinal))
            {
                var system = MacSystemPaths.Any(s => volume.Equals(s, StringComparison.OrdinalIgnoreCase) || volume.StartsWith(s + "/", StringComparison.OrdinalIgnoreCase));
                if (!system && new DirectoryInfo(volume).LinkTarget is null)
                    result.Add(volume);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return result;
    }

    /// <summary>Mounted disks a player keeps games on: not the system's own mounts.</summary>
    private static IEnumerable<string> FixedMounts()
    {
        var system = new[] { "/proc", "/sys", "/dev", "/run", "/boot", "/usr", "/var", "/etc", "/snap", "/tmp", "/home", "/nix" };
        var result = new List<string>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                var name = drive.Name.TrimEnd('/');
                if (name.Length == 0 || drive.DriveType != DriveType.Fixed)
                    continue;
                bool removable = name.StartsWith("/run/media/", StringComparison.Ordinal);
                if (removable || !system.Any(s => name == s || name.StartsWith(s + "/", StringComparison.Ordinal)))
                    result.Add(drive.Name);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return result;
    }
}

/// <summary>Windows: the World of Warcraft uninstall entries of the registry, Battle.net's product.db in ProgramData, and the usual folders and fixed drives.</summary>
public sealed class WindowsClientLocator(IReadOnlyList<string> userDirs, Func<IEnumerable<(string DisplayName, string InstallLocation)>>? uninstallEntries = null) : IClientLocator
{
    private static readonly string[] Skipped = ["Windows", "$Recycle.Bin", "System Volume Information", "ProgramData", "node_modules", ".git"];

    public IReadOnlySet<string> SkippedFolders { get; } = new HashSet<string>(Skipped, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> BattleNetProductPaths() =>
        BattleNetProductDb.ReadPaths(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Battle.net", "Agent", "product.db"));

    public IReadOnlyList<string> InstalledPaths()
    {
        var result = new List<string>(userDirs.Where(d => !string.IsNullOrWhiteSpace(d)));
        foreach (var (name, location) in (uninstallEntries ?? RegistryUninstallEntries)())
        {
            if (!string.IsNullOrEmpty(location) && name.Contains("World of Warcraft", StringComparison.OrdinalIgnoreCase))
                result.Add(location);
        }
        return result;
    }

    public IReadOnlyList<SearchRoot> SearchRoots()
    {
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var list = new List<string>(userDirs)
        {
            Folder(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Downloads"),
            Folder(Environment.SpecialFolder.Personal),
            Path.Combine(Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public", "Games"),
            Folder(Environment.SpecialFolder.ProgramFiles),
            Folder(Environment.SpecialFolder.ProgramFilesX86),
        };
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                    list.Add(drive.RootDirectory.FullName);
            }
            catch (IOException)
            {
            }
        }
        return list.Where(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)).Select(p => new SearchRoot(p, 3)).ToList();
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<(string DisplayName, string InstallLocation)> ReadRegistry()
    {
        var subKeys = new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var subKey in subKeys)
            {
                using var uninstall = hive.OpenSubKey(subKey);
                if (uninstall is null)
                    continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var entry = uninstall.OpenSubKey(name);
                    if (entry is null)
                        continue;
                    yield return (Convert.ToString(entry.GetValue("DisplayName")) ?? "", Convert.ToString(entry.GetValue("InstallLocation")) ?? "");
                }
            }
        }
    }

    private static IEnumerable<(string DisplayName, string InstallLocation)> RegistryUninstallEntries()
    {
        if (!OperatingSystem.IsWindows())
            return [];
        try
        {
            return ReadRegistry().ToList();
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }
}
