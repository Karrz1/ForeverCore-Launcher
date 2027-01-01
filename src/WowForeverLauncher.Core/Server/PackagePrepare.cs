using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Server;

/// <summary>
/// What the repack's own start (repack\Start-WoWForever.ps1) does before it starts the servers, done before every start from the launcher too.
/// The old launcher started the servers through that script; this one starts the programs itself and skipped it, so the settings the
/// script keeps right were never written. The one players saw: <c>Realm.AlsoAcceptBuilds</c> stayed on the old list, and a client
/// Battle.net had patched to a new build (70959, 17 Nov) found no realm.
/// <para>
/// With a script that knows <c>-PrepareOnly</c>: the script itself runs, on every system, so everything stays the way the repack has it
/// (MySQL, the game data check, the passwords, the settings files and their updates, the accepted builds and their database rows, the port
/// check). Otherwise (an older script): only the accepted builds are written, the part a start cannot do without.
/// </para>
/// </summary>
public static partial class PackagePrepare
{
    public const string StartScript = "Start-WoWForever.ps1";

    /// <summary>The package folder of <paramref name="serverDir"/> (its parent, with a repack folder), or null for a server that is not from a package.</summary>
    public static string? RootOf(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir))
            return null;
        try
        {
            var dir = Path.GetFullPath(serverDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (Path.GetDirectoryName(dir) is not { Length: > 0 } root)
                return null;
            // the server folder itself (its settings are what gets written), in a package (repack scripts, shipped auth updates)
            var isServer = File.Exists(Path.Combine(dir, "bnetserver.conf")) || File.Exists(Path.Combine(dir, "worldserver.conf"));
            return isServer && Directory.Exists(Path.Combine(root, "repack")) && Directory.Exists(Path.Combine(root, "sql", "custom", "auth")) ? root : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>The package's start script when it can prepare without starting (it has the <c>-PrepareOnly</c> switch), else null.</summary>
    public static string? PrepareScript(string root)
    {
        var script = Path.Combine(root, "repack", StartScript);
        try
        {
            return File.Exists(script) && File.ReadAllText(script).Contains("PrepareOnly", StringComparison.Ordinal) ? script : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the package next to <paramref name="serverDir"/> ready for a start; does nothing for a server that is not from a package.
    /// Throws <see cref="ServerException"/> with the script's own reason when the script refuses (a moved folder, a port Windows keeps...),
    /// as the old launcher's start did.
    /// </summary>
    public static async Task RunAsync(string? serverDir, Action<string> log, CancellationToken cancel, string? launcherConfigDir = null)
    {
        if (RootOf(serverDir) is not { } root)
            return;
        try
        {
            if (ShareUntestedBuilds(root, launcherConfigDir ?? Path.GetDirectoryName(LauncherSettings.DefaultPath)!) is { Count: > 0 } added)
                log($"Untested game build(s) {string.Join(", ", added)} handed to the server (config\\untested-builds.txt).");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log($"Could not hand the untested game builds to the server: {e.Message}");
        }
        if (PrepareScript(root) is { } script)
        {
            await RunScriptAsync(script, root, log, cancel);
            return;
        }
        try
        {
            if (SyncAcceptedBuilds(root))
                log("Accepted game builds written to bnetserver.conf and worldserver.conf.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log($"Could not write the accepted game builds: {e.Message}");
        }
        await WriteUntestedRowsAsync(root, log, cancel);
    }

    private static async Task RunScriptAsync(string script, string root, Action<string> log, CancellationToken cancel)
    {
        log("Preparing the server (" + Path.Combine("repack", StartScript) + " -PrepareOnly)...");
        var errors = new List<string>();
        int code;
        try
        {
            code = await RunPowerShellAsync(script, ["-PrepareOnly"], root, log, errors, cancel);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // no PowerShell to run it: the part a start cannot do without, as for an older package
            log($"Could not run {StartScript}: {e.Message}");
            if (SyncAcceptedBuilds(root))
                log("Accepted game builds written to bnetserver.conf and worldserver.conf.");
            await WriteUntestedRowsAsync(root, log, cancel);
            return;
        }
        if (code != 0)
        {
            var reason = ScriptReason(errors);
            throw new ServerException(reason.Length > 0 ? reason : $"{StartScript} -PrepareOnly stopped (exit code {code}); see the log above.");
        }
    }

    /// <summary>
    /// How a repack script is started: Windows PowerShell on Windows, else the package's repack/run-ps.sh (PowerShell 7 from tools/pwsh or the
    /// PATH), which finds the script by its file name in its own folder.
    /// </summary>
    internal static ProcessStartInfo ScriptStart(string script, IEnumerable<string> arguments, string workingDirectory, bool windows)
    {
        var start = new ProcessStartInfo(windows ? "powershell.exe" : "bash")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory,
        };
        IEnumerable<string> head = windows
            ? ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script]
            : [Path.Combine(Path.GetDirectoryName(script) ?? "", "run-ps.sh"), Path.GetFileName(script)];
        foreach (var a in head.Concat(arguments))
            start.ArgumentList.Add(a);
        return start;
    }

    /// <summary>
    /// Runs a repack script hidden (Windows PowerShell, else PowerShell 7 through run-ps.sh), every output line to <paramref name="log"/>
    /// (error lines also to <paramref name="errors"/>), as the old launcher ran its scripts (ServerOps.Run). Returns the exit code. Throws
    /// <see cref="System.ComponentModel.Win32Exception"/> when PowerShell cannot be started.
    /// </summary>
    public static Task<int> RunPowerShellAsync(string script, IEnumerable<string> arguments, string workingDirectory, Action<string> log,
        List<string>? errors, CancellationToken cancel) =>
        RunHiddenAsync(ScriptStart(script, arguments, workingDirectory, OperatingSystem.IsWindows()), log, errors, cancel);

    /// <summary>Runs <paramref name="start"/> without a window and with no input, its lines to <paramref name="log"/>; see <see cref="RunPowerShellAsync"/>.</summary>
    internal static async Task<int> RunHiddenAsync(ProcessStartInfo start, Action<string> log, List<string>? errors, CancellationToken cancel)
    {
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                log(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data))
                return;
            if (errors is not null)
                lock (errors)
                    errors.Add(e.Data);
            log(e.Data);
        };
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            // the exit itself, not the end of its output: a program the script started (mysqld, the servers) could keep the output open
            while (!process.HasExited)
                await Task.Delay(200, cancel);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
            throw;
        }
        process.WaitForExit(5000);   // the last output lines
        return process.ExitCode;
    }

    /// <summary>The player's part of a PowerShell error: the message lines, without the "At line" and "+ CategoryInfo" lines after them.</summary>
    internal static string ScriptReason(IReadOnlyList<string> errors)
    {
        var text = new StringBuilder();
        foreach (var line in errors)
        {
            var t = line.Trim();
            if (t.StartsWith("At ", StringComparison.Ordinal) || t.StartsWith('+'))
                break;
            if (text.Length > 0)
                text.Append(' ');
            text.Append(t);
        }
        return text.ToString();
    }

    /// <summary>
    /// Adds the untested builds the player allowed in the launcher (untested-builds.txt in the launcher's settings folder) to the package's
    /// config\untested-builds.txt, the list the start script gives build_info rows and Realm.AlsoAcceptBuilds from. The launcher kept its own
    /// list only, so a build allowed there was shown under "Let in now" while the server never let it in, restart or not (71037, WOW51900309
    /// "All game realms are currently unavailable": players, 20 Nov 2026). Lines the package already has stay; returns the
    /// builds added.
    /// </summary>
    public static IReadOnlyList<int> ShareUntestedBuilds(string root, string launcherConfigDir)
    {
        var package = new UntestedBuildStore(Path.Combine(root, "config"));
        if (string.Equals(Path.GetFullPath(package.Path), Path.GetFullPath(new UntestedBuildStore(launcherConfigDir).Path), StringComparison.OrdinalIgnoreCase))
            return [];
        var all = package.ReadAll().ToList();
        var added = new List<int>();
        foreach (var build in new UntestedBuildStore(launcherConfigDir).ReadAll())
        {
            if (all.Any(h => h.Build == build.Build))
                continue;
            all.Add(build);
            added.Add(build.Build);
        }
        // the whole file again: a line appended to a file that does not end in a line break would join its last line
        if (added.Count > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(package.Path)!);
            package.Replace(all);
        }
        return added;
    }

    // ---- the untested builds' build_info rows (ClientBuild.ps1: Sync-UntestedBuildRows) -----------------------------------------

    /// <summary>
    /// The statements Sync-UntestedBuildRows runs: a build_info row (the realm's version) for every untested build of the package's list, or
    /// null when there is none. bnetserver and worldserver read build_info at their start, and the world server turns a client away whose build
    /// has no row however Realm.AlsoAcceptBuilds reads.
    /// </summary>
    internal static string? UntestedRowsSql(string root)
    {
        var version = ServerBuildSource.RealmVersion(root, ServerBuildSource.RealmBuild(root))?.Split('.');
        if (version is not { Length: 3 } || !version.All(p => p.Length > 0 && p.All(char.IsAsciiDigit)))
            return null;
        var builds = UntestedBuilds(root, KnownBuilds(root)).Distinct().ToList();
        if (builds.Count == 0)
            return null;
        var sql = new StringBuilder();
        foreach (var b in builds)
            sql.Append($"DELETE FROM build_info WHERE build={b}; INSERT INTO build_info (build,majorVersion,minorVersion,bugfixVersion,hotfixVersion) VALUES ({b},{int.Parse(version[0])},{int.Parse(version[1])},{int.Parse(version[2])},NULL); ");
        return sql.ToString().TrimEnd();
    }

    /// <summary>
    /// Writes the untested builds' build_info rows where the start script does not run (Linux, macOS, no PowerShell), with the mysql client
    /// and the login of bnetserver.conf's LoginDatabaseInfo, as the realm address is written. Before, only the conf lines were written there,
    /// so the world server still turned an untested client away. Every failure is logged, never thrown: the start goes on as before.
    /// </summary>
    private static async Task WriteUntestedRowsAsync(string root, Action<string> log, CancellationToken cancel)
    {
        string? sql;
        MysqlCli.Login? login = null;
        try
        {
            sql = UntestedRowsSql(root);
            if (sql is null)
                return;
            var conf = Path.Combine(root, "server", "bnetserver.conf");
            foreach (var line in File.ReadAllLines(conf))
                if (LoginDatabaseLine().Match(line) is { Success: true } m)
                    login = MysqlCli.ParseLogin(m.Groups[1].Value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log($"Could not allow the untested client build(s): {e.Message}");
            return;
        }
        if (login is null)
        {
            log("Could not allow the untested client build(s): bnetserver.conf has no LoginDatabaseInfo \"host;port;user;password;database\".");
            return;
        }
        var program = Hosting.MysqlCliRealmListEditor.ProgramFor(Path.Combine(root, "server"));
        try
        {
            var result = await MysqlCli.RunAsync(program, login, [], sql, cancel);
            if (result.ExitCode != 0)
                log(UntestedRowsFailure(login.Database, result.Errors.Trim()));
            else
                log("Untested client build(s) allowed (played at your own risk).");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            log($"Could not allow the untested client build(s): {e.Message}");
        }
    }

    /// <summary>
    /// The log line for a failed write of the untested builds' rows. ERROR 1146, no build_info table (a player, 21 Nov 2026, an older install),
    /// is said plainly: the table is not made here, since an empty login database gets all its tables from the server's own setup, which a
    /// table made here would stop.
    /// </summary>
    internal static string UntestedRowsFailure(string database, string error)
        => error.Contains("ERROR 1146", StringComparison.Ordinal)
            ? $"Untested client build(s) not allowed yet: the login database ({database}) has no build_info table, so it is not set up yet or comes from an older install. They are let in at the first start after it has one."
            : $"Could not allow the untested client build(s): {error}";

    [GeneratedRegex(@"^\s*LoginDatabaseInfo\s*=\s*""?([^""]*)""?\s*$")]
    private static partial Regex LoginDatabaseLine();

    // ---- the accepted builds (ClientBuild.ps1: Sync-AlsoAcceptBuilds) ------------------------------------------------------------

    /// <summary>
    /// Writes <c>Realm.AlsoAcceptBuilds</c> into server\bnetserver.conf and server\worldserver.conf, as Sync-AlsoAcceptBuilds does: every
    /// build of repack\client-builds.txt and config\untested-builds.txt except the realm's own. True when a file changed (the servers read it
    /// at their start only).
    /// </summary>
    public static bool SyncAcceptedBuilds(string root)
    {
        if (ServerBuildSource.RealmBuild(root) is not { } realmText || !int.TryParse(realmText, out var realm))
            return false;
        var also = AcceptedBuilds(root).Where(b => b != realm);
        var want = "Realm.AlsoAcceptBuilds = \"" + string.Join(",", also) + "\"";
        var changed = false;
        foreach (var name in new[] { "bnetserver.conf", "worldserver.conf" })
        {
            var conf = Path.Combine(root, "server", name);
            if (!File.Exists(conf))
                continue;
            var text = File.ReadAllText(conf);
            var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            if (lines.Count > 0 && lines[^1].Length == 0)
                lines.RemoveAt(lines.Count - 1);
            var output = new List<string>();
            var hit = false;
            foreach (var line in lines)
            {
                if (AlsoAcceptLine().IsMatch(line))
                {
                    hit = true;
                    output.Add(want);
                }
                else
                    output.Add(line);
            }
            if (!hit)
                output.Add(want);
            // bnetserver warns when an older conf has no such line (it falls back to 10)
            if (name == "bnetserver.conf" && !output.Any(l => RequestsLine().IsMatch(l)))
                output.Add("Network.RequestsPerSecond = 10");
            if (output.SequenceEqual(lines))
                continue;
            File.WriteAllText(conf, string.Join(newline, output) + newline, Encoding.ASCII);
            changed = true;
        }
        return changed;
    }

    /// <summary>Get-AcceptedBuilds: the known builds (repack\client-builds.txt, else the realm's), then the untested ones the player allowed.</summary>
    public static IReadOnlyList<int> AcceptedBuilds(string root)
    {
        var list = KnownBuilds(root).ToList();
        foreach (var b in UntestedBuilds(root, list))
            if (!list.Contains(b))
                list.Add(b);
        return list;
    }

    private static IReadOnlyList<int> KnownBuilds(string root)
    {
        var list = new List<int>();
        var file = Path.Combine(root, "repack", "client-builds.txt");
        if (File.Exists(file))
            foreach (var line in File.ReadAllLines(file))
                if (line.Trim() is { Length: > 0 } t && t.All(char.IsAsciiDigit) && int.TryParse(t, out var b))
                    list.Add(b);
        if (list.Count == 0 && int.TryParse(ServerBuildSource.RealmBuild(root), out var realm))
            list.Add(realm);
        return list;
    }

    /// <summary>Get-UntestedBuilds, read only: newer than every known build and of the realm's version (1.60.1.N).</summary>
    private static IEnumerable<int> UntestedBuilds(string root, IReadOnlyList<int> known)
    {
        var file = Path.Combine(root, "config", "untested-builds.txt");
        if (!File.Exists(file))
            yield break;
        var max = known.Count > 0 ? known.Max() : 0;
        var version = ServerBuildSource.RealmVersion(root, ServerBuildSource.RealmBuild(root));
        foreach (var line in File.ReadAllLines(file))
        {
            var m = UntestedLine().Match(line.Trim());
            if (!m.Success || !int.TryParse(m.Groups[2].Value, out var b))
                continue;
            if (b <= max || (version is not null && m.Groups[1].Value != version))
                continue;
            yield return b;
        }
    }

    [GeneratedRegex(@"^\s*Realm\.AlsoAcceptBuilds\s*=")]
    private static partial Regex AlsoAcceptLine();

    [GeneratedRegex(@"^\s*Network\.RequestsPerSecond\s*=")]
    private static partial Regex RequestsLine();

    [GeneratedRegex(@"^(\d+\.\d+\.\d+)\.(\d+)$")]
    private static partial Regex UntestedLine();
}
