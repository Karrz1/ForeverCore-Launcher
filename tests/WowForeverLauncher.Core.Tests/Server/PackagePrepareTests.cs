using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Tests.Bots;

namespace WowForeverLauncher.Core.Tests.Server;

/// <summary>
/// The start preparation the launcher skipped (18 Nov: a 70959 client found no realm, because bnetserver.conf still had
/// Realm.AlsoAcceptBuilds without 70959) and the heal of what an older updater left behind.
/// </summary>
public class PackagePrepareTests
{
    private const string AuthSql = "UPDATE realmlist SET gamebuild=70959 WHERE id=70;\nINSERT INTO build_info VALUES (70959, 1, 60, 1, NULL);\n";

    private static TempDir Package(string bnet = "[bnetserver]\r\nRealm.AlsoAcceptBuilds = \"70938,70888\"\r\nNetwork.RequestsPerSecond = 10\r\n")
    {
        var dir = new TempDir();
        dir.Write("sql/custom/auth/2026_11_17_70_auth_classic_70959.sql", AuthSql);
        dir.Write("repack/client-builds.txt", "70959\n70938\n70888\n");
        dir.Write("server/bnetserver.conf", bnet);
        dir.Write("server/worldserver.conf", "[worldserver]\nDataDir = \"data\"\n");
        return dir;
    }

    [Fact]
    public void A_script_starts_through_run_ps_sh_off_Windows_and_through_Windows_PowerShell_on_it()
    {
        var script = Path.Combine("pkg", "repack", "update.ps1");

        var unix = PackagePrepare.ScriptStart(script, ["-NoStart"], "pkg", windows: false);
        Assert.Equal("bash", unix.FileName);
        Assert.Equal([Path.Combine("pkg", "repack", "run-ps.sh"), "update.ps1", "-NoStart"], unix.ArgumentList);

        var win = PackagePrepare.ScriptStart(script, ["-NoStart"], "pkg", windows: true);
        Assert.Equal("powershell.exe", win.FileName);
        Assert.Equal(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-NoStart"], win.ArgumentList);
    }

    [Fact]
    public void The_accepted_builds_are_written_as_the_repack_start_writes_them()
    {
        using var dir = Package();

        Assert.True(PackagePrepare.SyncAcceptedBuilds(dir.Path));

        Assert.Equal("[bnetserver]\r\nRealm.AlsoAcceptBuilds = \"70938,70888\"\r\nNetwork.RequestsPerSecond = 10\r\n",
            File.ReadAllText(dir.Combine("server", "bnetserver.conf")));
        Assert.Equal("[worldserver]\nDataDir = \"data\"\nRealm.AlsoAcceptBuilds = \"70938,70888\"\n", File.ReadAllText(dir.Combine("server", "worldserver.conf")));
        // a second start changes nothing, so a running server is not restarted for nothing
        Assert.False(PackagePrepare.SyncAcceptedBuilds(dir.Path));
    }

    [Fact]
    public void An_old_list_without_the_new_client_build_is_replaced()
    {
        // a player's bnetserver.conf after 0.1.37.6, started from the launcher: 70959 missing
        using var dir = Package("[bnetserver]\r\nRealm.AlsoAcceptBuilds = \"70938,70888,70862,70840,70790,70755,70685,70658,70634,70630,70532\"\r\n");
        dir.Write("repack/client-builds.txt", "70959\n70938\n");
        dir.Write("config/untested-builds.txt", "1.60.1.70990\n1.60.1.70900\n1.59.0.71000\n");

        Assert.True(PackagePrepare.SyncAcceptedBuilds(dir.Path));

        Assert.Equal(["[bnetserver]", "Realm.AlsoAcceptBuilds = \"70938,70990\"", "Network.RequestsPerSecond = 10"],
            File.ReadAllLines(dir.Combine("server", "bnetserver.conf")));
        Assert.Equal([70959, 70938, 70990], PackagePrepare.AcceptedBuilds(dir.Path));
    }

    [Fact]
    public void Without_client_builds_txt_the_realm_build_alone_is_accepted()
    {
        using var dir = Package();
        File.Delete(dir.Combine("repack", "client-builds.txt"));
        PackagePrepare.SyncAcceptedBuilds(dir.Path);
        Assert.Contains("Realm.AlsoAcceptBuilds = \"\"", File.ReadAllLines(dir.Combine("server", "bnetserver.conf")));
    }

    [Fact]
    public void Only_a_package_server_folder_is_prepared()
    {
        using var dir = Package();
        Assert.Equal(Path.GetFullPath(dir.Path).TrimEnd(Path.DirectorySeparatorChar), PackagePrepare.RootOf(dir.Combine("server")));
        Assert.Null(PackagePrepare.RootOf(dir.Combine("sql")));
        Assert.Null(PackagePrepare.RootOf(""));
        Assert.Null(PackagePrepare.PrepareScript(dir.Path));
        dir.Write("repack/Start-WoWForever.ps1", "# old script\n$root = Split-Path $PSScriptRoot -Parent\n");
        Assert.Null(PackagePrepare.PrepareScript(dir.Path));
        dir.Write("repack/Start-WoWForever.ps1", "param([switch]$PrepareOnly)\n");
        Assert.NotNull(PackagePrepare.PrepareScript(dir.Path));
    }

    [Fact]
    public async Task Without_the_new_script_the_builds_are_still_written_before_a_start()
    {
        using var dir = Package("[bnetserver]\nRealm.AlsoAcceptBuilds = \"70938\"\n");
        var log = new List<string>();
        // its own launcher folder: the real one holds the builds this PC's player let in (71091, 25 Nov 2026)
        await PackagePrepare.RunAsync(dir.Combine("server"), log.Add, CancellationToken.None, launcherConfigDir: dir.Combine("launcher-config"));
        Assert.Contains("Realm.AlsoAcceptBuilds = \"70938,70888\"", File.ReadAllLines(dir.Combine("server", "bnetserver.conf")));
    }

    [Fact]
    public void The_reason_of_a_script_that_refused_is_its_own_message()
    {
        string[] err =
        [
            "Port 8085 is already used by another program: foo.exe (C:\\foo.exe). The server needs that port.",
            "At C:\\wf\\repack\\mysql-helpers.ps1:254 char:13",
            "+             throw \"Port $p is already used by another program: $name ($owner) ...",
        ];
        Assert.Equal(err[0], PackagePrepare.ScriptReason(err));
    }

    [Fact]
    public void First_login_is_written_only_for_a_folder_with_its_own_server()
    {
        using var dir = Package();
        Assert.False(PackageHeal.WriteMissingFirstLogin(dir.Path));   // no database, no certificates: a join-only launcher
        dir.Write(OperatingSystem.IsWindows() ? "server/worldserver.exe" : "server/worldserver", "x");
        dir.Write("mysql-data/auth/realmlist.ibd", "x");
        dir.Write("certs/chain.pem", "x");

        Assert.True(PackageHeal.WriteMissingFirstLogin(dir.Path));
        Assert.True(File.Exists(dir.Combine("secrets", "first-login.txt")));
        Assert.False(PackageHeal.WriteMissingFirstLogin(dir.Path));
    }

    [Fact]
    public void A_program_moved_aside_by_the_update_is_the_same_server_and_the_old_one()
    {
        var target = Path.Combine(Path.GetTempPath(), "wf", "server", "worldserver.exe");
        Assert.True(PackageHeal.SameProgram(target, target));
        Assert.True(PackageHeal.SameProgram(target + ".old", target));
        Assert.True(PackageHeal.SameProgram(target + ".old-20261119101010", target));
        Assert.False(PackageHeal.SameProgram(Path.Combine(Path.GetTempPath(), "other", "server", "worldserver.exe.old"), target));
        Assert.False(PackageHeal.SameProgram(Path.Combine(Path.GetTempPath(), "wf", "server", "bnetserver.exe"), target));

        Assert.True(PackageHeal.RunsOldProgram(target + ".old", target, DateTime.UtcNow));
        Assert.False(PackageHeal.RunsOldProgram(target, target, DateTime.UtcNow));
    }

    [Fact]
    public void Old_program_copies_no_longer_in_use_are_removed()
    {
        using var dir = Package();
        var exe = dir.Write("server/worldserver.exe", "new");
        dir.Write("server/worldserver.exe.old", "old");
        dir.Write("server/worldserver.exe.old-20261119101010", "older");
        dir.Write("server/worldserver.conf.old", "keep");

        Assert.False(PackageHeal.OldProgramInUse(exe));

        Assert.False(File.Exists(exe + ".old"));
        Assert.False(File.Exists(exe + ".old-20261119101010"));
        Assert.True(File.Exists(dir.Combine("server", "worldserver.conf.old")));
    }

    [Fact]
    public void Untested_builds_allowed_in_the_launcher_reach_the_package_list()
    {
        // a player, 20 Nov: 71037 under "Let in now" in the launcher, the server never let it in, because only the launcher's own file had it
        using var dir = Package();
        using var launcher = new TempDir();
        launcher.Write("untested-builds.txt", "1.60.1.71037\n");
        dir.Write("config/untested-builds.txt", "1.60.1.70990");   // written by the repack's host script, no line break at the end

        Assert.Equal([71037], PackagePrepare.ShareUntestedBuilds(dir.Path, launcher.Path));

        Assert.Equal(["1.60.1.70990", "1.60.1.71037"], File.ReadAllLines(dir.Combine("config", "untested-builds.txt")));
        Assert.Equal([70959, 70938, 70888, 70990, 71037], PackagePrepare.AcceptedBuilds(dir.Path));
        // the next start adds nothing again
        Assert.Empty(PackagePrepare.ShareUntestedBuilds(dir.Path, launcher.Path));
    }

    [Fact]
    public void No_launcher_list_leaves_the_package_alone()
    {
        using var dir = Package();
        using var launcher = new TempDir();
        Assert.Empty(PackagePrepare.ShareUntestedBuilds(dir.Path, launcher.Path));
        Assert.False(File.Exists(dir.Combine("config", "untested-builds.txt")));
    }

    [Fact]
    public void Untested_builds_get_the_rows_the_start_script_writes()
    {
        // Linux and macOS have no start script: the build_info rows come from here, the same statements as Sync-UntestedBuildRows
        using var dir = Package();
        Assert.Null(PackagePrepare.UntestedRowsSql(dir.Path));
        dir.Write("config/untested-builds.txt", "1.60.1.71037\n1.60.1.70900\n1.59.0.71100\n");

        Assert.Equal("DELETE FROM build_info WHERE build=71037; INSERT INTO build_info (build,majorVersion,minorVersion,bugfixVersion,hotfixVersion) VALUES (71037,1,60,1,NULL);",
            PackagePrepare.UntestedRowsSql(dir.Path));
    }

    // a player, 21 Nov 2026: an older install's login database had no build_info table, and the start showed mysql's raw error
    [Fact]
    public void A_login_database_without_build_info_is_said_plainly()
    {
        var plain = PackagePrepare.UntestedRowsFailure("auth", "ERROR 1146 (42S02) at line 1: Table 'auth.build_info' doesn't exist");
        Assert.StartsWith("Untested client build(s) not allowed yet: the login database (auth) has no build_info table", plain);
        Assert.Equal("Could not allow the untested client build(s): ERROR 1045 (28000): Access denied",
            PackagePrepare.UntestedRowsFailure("auth", "ERROR 1045 (28000): Access denied"));
    }
}
