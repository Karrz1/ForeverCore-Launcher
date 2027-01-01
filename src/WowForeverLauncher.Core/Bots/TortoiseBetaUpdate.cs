using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// Puts a newer TortoiseBots beta release over a beta that is already installed (<see cref="TortoiseBeta"/>), the way the normal package update
/// (repack/update.ps1) does for our own package, which the beta package does not carry:
/// <list type="number">
/// <item><see cref="PrepareAsync"/>: download, checksum and unpack beside the beta folder. Nothing in the beta changes, so a failed or
/// cancelled download leaves the working beta as it is.</item>
/// <item><see cref="BackupDatabasesAsync"/>: with the beta's realm stopped and its MySQL running, a dump of auth, characters (and playerbot when
/// the beta has one) into <c>backups/pre-&lt;tag&gt;-&lt;time&gt;</c>, the folder the Server window's restore lists. A failure stops the update.</item>
/// <item><see cref="Apply"/>: with the beta's MySQL stopped, the program files, SQL and scripts are swapped in. Kept, as update.ps1 keeps them:
/// MySQL and its data (the characters), my.ini, certificates, secrets, maps, logs and backups. The settings files the package ships
/// (server/aiplayerbot.conf, server/worldserver.conf.d/*.conf) are merged, not copied (<see cref="MergeConf"/>): the player's own values stay,
/// settings they never changed take the new release's value, and new settings are added. Every file it replaces is copied into the backup first and every file it adds is noted, so when anything fails the old files
/// go back and the new ones go away: the beta is as it was. version.json is written last.</item>
/// </list>
/// </summary>
public static class TortoiseBetaUpdate
{
    /// <summary>Folders never written (any depth), as update.ps1: MySQL and its data, the player's settings and keys, maps, logs, backups.</summary>
    internal static readonly string[] SkipDirs =
        ["data", "logs", "Crashes", "mysql", "mysql-data", "config", "secrets", "certs", "backups", "update-tmp", "update-download", "BotBridge"];

    /// <summary>
    /// Copies of the settings files as the package shipped them (the beta's install or its last update), under this folder of the beta:
    /// they tell a setting the player changed from one they never touched (<see cref="MergeConf"/>).
    /// </summary>
    public const string ShippedConfFolder = "repack/shipped-conf";

    internal enum FileAction { Skip, Copy, Merge }

    /// <summary>The package version at the end of a beta tag (tortoisebots-v0.4.1-0.1.44 gives 0.1.44); null when it has none.</summary>
    public static Version? PackageVersionOfTag(string tag)
    {
        var dash = tag.LastIndexOf('-');
        return dash >= 0 && Version.TryParse(tag[(dash + 1)..].TrimStart('v', 'V'), out var v) ? v : null;
    }

    /// <summary>The "version" of the package's version.json at <paramref name="root"/>; null when it cannot be read.</summary>
    public static Version? InstalledVersion(string root)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "version.json")));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("version", out var v)
                && v.ValueKind == JsonValueKind.String && Version.TryParse(v.GetString()!.TrimStart('v', 'V'), out var version)
                ? version
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// True when <paramref name="release"/> is newer than the beta installed at <paramref name="betaRoot"/>: its package version is higher, or it
    /// is the same package version with another tag than the one the beta came from (a new TortoiseBots version on the same package).
    /// A beta that says nothing of its tag (installed before 0.1.45) counts as the newest beta of its package version.
    /// </summary>
    public static bool IsNewer(TortoiseBetaRelease release, string betaRoot)
    {
        if (!TortoiseBeta.Installed(betaRoot) || PackageVersionOfTag(release.Tag) is not { } offered)
            return false;
        var installed = InstalledVersion(betaRoot);
        if (installed is null || offered > installed)
            return true;
        if (offered < installed)
            return false;
        return TortoiseBeta.InstalledTag(betaRoot) is { } tag && !string.Equals(tag, release.Tag, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Step 1: downloads, checks and unpacks <paramref name="release"/> into <see cref="TortoiseBeta.WorkFolder"/> and returns the unpacked
    /// package. Nothing in <paramref name="betaRoot"/> is touched.
    /// </summary>
    /// <exception cref="InvalidOperationException">The checksum does not match, the zip is not a beta package, or it is older than the beta.</exception>
    public static async Task<string> PrepareAsync(HttpClient http, TortoiseBetaRelease release, string betaRoot, Action<DownloadProgress> report,
        CancellationToken cancel)
    {
        var root = await TortoiseBeta.DownloadAsync(http, release, TortoiseBeta.WorkFolder(betaRoot), report, cancel);
        Check(root, betaRoot);
        return root;
    }

    /// <summary>The unpacked package at <paramref name="newRoot"/> is a whole beta package and not older than the one at <paramref name="betaRoot"/>.</summary>
    internal static void Check(string newRoot, string betaRoot)
    {
        var exe = OperatingSystem.IsWindows() ? ".exe" : "";
        if (!TortoiseBeta.IsBeta(newRoot))
            throw new InvalidOperationException("The download is not a TortoiseBots beta package.");
        if (InstalledVersion(newRoot) is not { } version)
            throw new InvalidOperationException("The download has no version.json.");
        if (!File.Exists(Path.Combine(newRoot, "server", "worldserver" + exe)))
            throw new InvalidOperationException("The download has no server/worldserver" + exe + ".");
        if (InstalledVersion(betaRoot) is { } installed && version < installed)
            throw new InvalidOperationException($"The download is version {version}, older than the installed {installed}.");
    }

    /// <summary>The backup folder of an update to <paramref name="tag"/>: <c>backups/pre-&lt;tag&gt;-&lt;time&gt;</c> (made by <see cref="BackupDatabasesAsync"/>).</summary>
    public static string NewBackupFolder(string betaRoot, string tag, DateTime now) =>
        Path.Combine(betaRoot, "backups", $"pre-{tag}-{now:yyyyMMdd-HHmmss}");

    /// <summary>
    /// Step 2: dumps auth and characters, and playerbot when the beta has that database, into <paramref name="backup"/> as
    /// <c>&lt;db&gt;.sql.gz</c> (restore-backup.ps1 reads them). The beta's MySQL must be running and its realm stopped.
    /// <paramref name="dump"/> runs one dump into a file (tests); by default mysqldump of the beta's MySQL.
    /// </summary>
    /// <exception cref="InvalidOperationException">A dump failed: the update must not go on.</exception>
    public static async Task BackupDatabasesAsync(MySqlLayout layout, string backup, CancellationToken cancel,
        Func<string, string, CancellationToken, Task<string?>>? dump = null)
    {
        dump ??= (db, file, token) => MysqlDumpAsync(layout, db, file, token);
        Directory.CreateDirectory(backup);
        foreach (var db in new[] { "auth", "characters", "playerbot" })
        {
            if (db == "playerbot" && !Directory.Exists(Path.Combine(layout.DataDir, db)))
                continue;
            var sql = Path.Combine(backup, db + ".sql");
            var error = await dump(db, sql, cancel);
            if (error is not null || !File.Exists(sql) || new FileInfo(sql).Length < 100)
            {
                TryDelete(sql);
                throw new InvalidOperationException($"The backup of the database {db} failed{(error is { Length: > 0 } ? ": " + error : ".")}");
            }
            await Task.Run(() =>
            {
                using (var input = File.OpenRead(sql))
                using (var output = File.Create(sql + ".gz"))
                using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
                    input.CopyTo(gzip);
                File.Delete(sql);
            }, cancel);
        }
    }

    private static async Task<string?> MysqlDumpAsync(MySqlLayout layout, string db, string file, CancellationToken cancel)
    {
        var bin = Path.GetDirectoryName(layout.Mysqld)!;
        var start = new ProcessStartInfo(Path.Combine(bin, "mysqldump" + (OperatingSystem.IsWindows() ? ".exe" : "")))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var a in new[] { "--defaults-file=" + layout.DefaultsFile, "-u", "root", "--single-transaction", "--routines", "--result-file=" + file, db })
            start.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("mysqldump did not start.");
            var stderr = process.StandardError.ReadToEndAsync(cancel);
            _ = process.StandardOutput.ReadToEndAsync(cancel);
            await process.WaitForExitAsync(cancel);
            return process.ExitCode == 0 ? null : (await stderr).Trim();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return e.Message;
        }
    }

    /// <summary>What an update does with the package's file at <paramref name="relative"/> (a path with /).</summary>
    internal static FileAction ActionFor(string relative)
    {
        var parts = relative.Split('/');
        for (var i = 0; i < parts.Length - 1; i++)
            if (SkipDirs.Contains(parts[i], StringComparer.OrdinalIgnoreCase))
                return FileAction.Skip;
        if (relative.StartsWith(ShippedConfFolder + "/", StringComparison.OrdinalIgnoreCase))
            return FileAction.Skip;
        var name = parts[^1];
        if (name.Equals("my.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("version.json", StringComparison.OrdinalIgnoreCase))
            return FileAction.Skip;
        // the setting templates are ours (update.ps1 replaces them too); every other settings file may hold the player's own changes
        if (name.EndsWith(".conf", StringComparison.OrdinalIgnoreCase))
            return relative.StartsWith("repack/templates/", StringComparison.OrdinalIgnoreCase) ? FileAction.Copy : FileAction.Merge;
        return FileAction.Copy;
    }

    private static readonly System.Text.RegularExpressions.Regex Setting =
        new(@"^\s*([A-Za-z0-9_.\-]+)\s*=", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static Dictionary<string, string> Settings(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
            if (Setting.Match(line) is { Success: true } m)
                map[m.Groups[1].Value] = line.Trim();   // the last one counts, as for the server
        return map;
    }

    /// <summary>
    /// The settings file of a new release (<paramref name="offered"/>) merged with the player's (<paramref name="current"/>): the new file's
    /// lines and order, but a setting the player changed keeps the player's line, and a setting only the player's file has is kept at the end.
    /// "Changed" means: different from <paramref name="shipped"/>, the file as the installed release shipped it. Without that (a beta installed
    /// before 0.1.45) every setting in the player's file counts as theirs, so nothing they set is lost; the new file only adds settings.
    /// </summary>
    public static List<string> MergeConf(IReadOnlyList<string> offered, IReadOnlyList<string> current, IReadOnlyList<string>? shipped)
    {
        var mine = Settings(current);
        var before = shipped is null ? null : Settings(shipped);
        bool Kept(string key) => mine.TryGetValue(key, out var line)
            && (before is null || !before.TryGetValue(key, out var was) || !string.Equals(Normal(was), Normal(line), StringComparison.Ordinal));
        var result = new List<string>(offered.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in offered)
        {
            if (Setting.Match(line) is { Success: true } m)
            {
                var key = m.Groups[1].Value;
                seen.Add(key);
                result.Add(Kept(key) ? mine[key] : line);
            }
            else
            {
                result.Add(line);
            }
        }
        var extra = mine.Where(p => !seen.Contains(p.Key)).ToList();
        if (extra.Count > 0)
        {
            result.Add("");
            result.Add("# Your own settings, kept by the update:");
            result.AddRange(extra.Select(p => p.Value));
        }
        return result;
    }

    private static string Normal(string line) => System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"\s*=\s*", " = ");

    private static string[]? ReadLines(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllLines(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps a copy of each settings file <paramref name="packageRoot"/> ships under <see cref="ShippedConfFolder"/> of <paramref name="betaRoot"/>.</summary>
    public static void SaveShippedConf(string packageRoot, string betaRoot)
    {
        packageRoot = Path.GetFullPath(packageRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var shippedRoot = Path.Combine(betaRoot, ShippedConfFolder);
        try
        {
            foreach (var file in Directory.GetFiles(packageRoot, "*.conf", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(packageRoot, file).Replace('\\', '/');
                if (ActionFor(relative) != FileAction.Merge)
                    continue;
                var copy = Path.Combine(shippedRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy, overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Step 3: swaps the files of <paramref name="newRoot"/> into <paramref name="betaRoot"/> (see <see cref="ActionFor"/>), with each file it
    /// replaces copied into <paramref name="backup"/> first. Writes version.json and the release tag last. When anything fails, every file
    /// is put back as it was and the error is thrown again. The beta's realm and MySQL must be stopped. Returns the number of files written.
    /// </summary>
    public static int Apply(string newRoot, string betaRoot, string backup, string tag)
    {
        newRoot = Path.GetFullPath(newRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var files = Directory.EnumerateFiles(newRoot, "*", SearchOption.AllDirectories)
            .Select(f => (Full: f, Relative: Path.GetRelativePath(newRoot, f).Replace('\\', '/')))
            .Select(f => (f.Full, f.Relative, Action: ActionFor(f.Relative)))
            .Where(f => f.Action != FileAction.Skip)
            .OrderBy(f => f.Relative, StringComparer.Ordinal)
            .ToList();
        var saved = new List<string>();   // relative paths copied into the backup (restored on failure)
        var added = new List<string>();   // files that did not exist before (deleted on failure)
        var asides = new List<string>();  // targets in use that were renamed out of the way (cleared on success)
        try
        {
            foreach (var (full, relative, action) in files)
            {
                var target = Path.Combine(betaRoot, relative);
                if (File.Exists(target))
                {
                    var copy = Path.Combine(backup, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(target, copy, overwrite: true);
                    saved.Add(relative);
                }
                else
                {
                    added.Add(target);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (action == FileAction.Merge && ReadLines(target) is { } current)
                {
                    var merged = MergeConf(File.ReadAllLines(full), current, ReadLines(Path.Combine(betaRoot, ShippedConfFolder, relative)));
                    File.WriteAllLines(target, merged);
                }
                else
                {
                    CopyOver(full, target, asides);
                }
            }
            File.Copy(Path.Combine(newRoot, "version.json"), Path.Combine(betaRoot, "version.json"), overwrite: true);
            TortoiseBeta.WriteReleaseTag(betaRoot, tag);
        }
        catch
        {
            Rollback(betaRoot, backup, saved, added);
            throw;
        }
        foreach (var aside in asides)
            TryDelete(aside);
        SaveShippedConf(newRoot, betaRoot);
        return files.Count;
    }

    /// <summary>Copies <paramref name="source"/> over <paramref name="target"/>; a target that is open (a program that is running) is renamed out of the way first.</summary>
    private static void CopyOver(string source, string target, List<string> asides)
    {
        try
        {
            File.Copy(source, target, overwrite: true);
        }
        catch (IOException) when (File.Exists(target))
        {
            var aside = target + ".old";
            if (File.Exists(aside))
                aside = $"{target}.old-{DateTime.Now:yyyyMMddHHmmss}";
            File.Move(target, aside);
            asides.Add(aside);
            File.Copy(source, target, overwrite: true);
        }
    }

    /// <summary>Puts the saved files back and deletes the added ones.</summary>
    private static void Rollback(string betaRoot, string backup, List<string> saved, List<string> added)
    {
        foreach (var relative in saved)
        {
            try
            {
                File.Copy(Path.Combine(backup, relative), Path.Combine(betaRoot, relative), overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        foreach (var file in added)
            TryDelete(file);
    }

    /// <summary>Keeps the <paramref name="keep"/> newest update backups (backups/pre-tortoisebots-*) of the beta; older ones are deleted.</summary>
    public static void PruneBackups(string betaRoot, int keep = 2)
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(betaRoot, "backups"));
            if (!dir.Exists)
                return;
            foreach (var old in dir.GetDirectories("pre-" + TortoiseBeta.TagPrefix + "*").OrderByDescending(d => d.CreationTimeUtc).Skip(keep))
                old.Delete(recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file))
                File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
