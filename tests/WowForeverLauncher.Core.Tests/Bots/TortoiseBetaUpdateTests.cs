using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Bots;

public class TortoiseBetaUpdateTests
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";
    private const string Zip = "https://github.com/x/y/releases/download/tortoisebots-v0.4.1-0.1.45/WoW-Forever-Bots-0.1.45-tortoisebots-beta-win64.zip";

    private static TortoiseBetaRelease Release(string tag = "tortoisebots-v0.4.1-0.1.45") => new(tag, new Uri(Zip), new Uri(Zip + ".sha256"), -1);

    /// <summary>An installed beta of <paramref name="version"/>: its program, settings, characters (mysql-data) and secrets.</summary>
    private static string InstalledBeta(TempDir dir, string version = "0.1.44", string? tag = null)
    {
        var root = dir.Combine("WoWForever-TortoiseBots-beta");
        void W(string relative, string text)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        W(TortoiseBeta.MarkerFile, "beta");
        W("version.json", $"{{\"version\": \"{version}\"}}");
        W("secrets/first-login.txt", "admin");
        W("server/worldserver" + Exe, "old world");
        W("server/bnetserver" + Exe, "old bnet");
        W("server/worldserver.conf", "SourceDirectory = \"C:/Games/WoWForever-TortoiseBots-beta\"\n");
        W("server/aiplayerbot.conf", "[worldserver]\nAiPlayerbot.AhBot.Enabled = 0\nAiPlayerbot.MinRandomBots = 50\n");
        W("server/worldserver.conf.d/zz-tortoisebots-beta.conf", "[worldserver]\nTortoiseBots.Pool.MaxCharacters = 150\nTortoiseBots.Pool.TargetOnline = 60\n");
        W("server/worldserver.conf.d/zz-9-local.conf", "[worldserver]\nRate.XP.Kill = 3\n");
        W("server/data/maps/0000.map", "maps");
        W("mysql-data/characters/characters.ibd", "my characters");
        W("config/my.ini", "[mysqld]\nport = 3307\n");
        W("sql/custom/world/old.sql", "-- old");
        if (tag is not null)
            W(TortoiseBeta.ReleaseFile, tag);
        return root;
    }

    /// <summary>The unpacked new release: new programs, new SQL, its own copies of the settings files.</summary>
    private static string NewPackage(TempDir dir, string version = "0.1.45")
    {
        var root = dir.Combine("new");
        void W(string relative, string text)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        W(TortoiseBeta.MarkerFile, "beta");
        W("version.json", $"{{\"version\": \"{version}\"}}");
        W("server/worldserver" + Exe, "new world");
        W("server/bnetserver" + Exe, "new bnet");
        W("server/worldserver.conf.dist", "# reference");
        W("server/aiplayerbot.conf", "[worldserver]\nAiPlayerbot.AhBot.Enabled = 0\nAiPlayerbot.MinRandomBots = 50\nAiPlayerbot.NewSetting = 1\n");
        W("server/worldserver.conf.d/zz-tortoisebots-beta.conf", "[worldserver]\nTortoiseBots.Pool.MaxCharacters = 200\nTortoiseBots.Pool.TargetOnline = 80\n");
        W("server/worldserver.conf.d/zz-1-wow-forever-realm.conf", "[worldserver]\nRate.Dungeon.Kill = 0.6\n");
        W("repack/templates/zz-9-local.conf", "# template v2");
        W("sql/custom/world/new.sql", "-- new");
        W("mysql-data/characters/characters.ibd", "SHIPPED EMPTY DATA");   // never ships, but must never be written either
        W("config/my.ini", "[mysqld]\nport = 9999\n");
        return root;
    }

    private static string Read(string root, string relative) => File.ReadAllText(Path.Combine(root, relative));

    [Theory]
    [InlineData("tortoisebots-v0.4.1-0.1.44", "0.1.44")]
    [InlineData("tortoisebots-v0.5.0-0.1.45.1", "0.1.45.1")]
    [InlineData("tortoisebots-beta", null)]
    public void Reads_the_package_version_of_a_tag(string tag, string? expected) =>
        Assert.Equal(expected, TortoiseBetaUpdate.PackageVersionOfTag(tag)?.ToString());

    [Fact]
    public void A_newer_package_or_a_new_tag_on_the_same_package_is_newer()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir, "0.1.44");
        Assert.True(TortoiseBetaUpdate.IsNewer(Release("tortoisebots-v0.4.1-0.1.45"), beta));
        Assert.False(TortoiseBetaUpdate.IsNewer(Release("tortoisebots-v0.4.1-0.1.43"), beta));
        // no tag file (installed before 0.1.45): the same package version is taken as the one installed
        Assert.False(TortoiseBetaUpdate.IsNewer(Release("tortoisebots-v0.4.1-0.1.44"), beta));
        File.WriteAllText(Path.Combine(beta, TortoiseBeta.ReleaseFile), "tortoisebots-v0.4.1-0.1.44\n");
        Assert.False(TortoiseBetaUpdate.IsNewer(Release("tortoisebots-v0.4.1-0.1.44"), beta));
        Assert.True(TortoiseBetaUpdate.IsNewer(Release("tortoisebots-v0.4.2-0.1.44"), beta));
    }

    [Fact]
    public void A_beta_that_is_not_installed_is_never_updated()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);
        File.Delete(Path.Combine(beta, "secrets", "first-login.txt"));
        Assert.False(TortoiseBetaUpdate.IsNewer(Release(), beta));
        Assert.False(TortoiseBetaUpdate.IsNewer(Release(), dir.Combine("nothing-here")));
    }

    [Fact]
    public void Swaps_the_programs_and_keeps_characters_keys_maps_and_the_players_settings()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);
        var backup = TortoiseBetaUpdate.NewBackupFolder(beta, "tortoisebots-v0.4.1-0.1.45", DateTime.Now);

        TortoiseBetaUpdate.Apply(NewPackage(dir), beta, backup, "tortoisebots-v0.4.1-0.1.45");

        Assert.Equal("new world", Read(beta, "server/worldserver" + Exe));
        Assert.Equal("-- new", Read(beta, "sql/custom/world/new.sql"));
        Assert.Equal("# template v2", Read(beta, "repack/templates/zz-9-local.conf"));
        Assert.Equal("{\"version\": \"0.1.45\"}", Read(beta, "version.json"));
        Assert.Equal("tortoisebots-v0.4.1-0.1.45", TortoiseBeta.InstalledTag(beta));
        // the player's data and keys are never written
        Assert.Equal("my characters", Read(beta, "mysql-data/characters/characters.ibd"));
        Assert.Contains("3307", Read(beta, "config/my.ini"));
        Assert.Equal("admin", Read(beta, "secrets/first-login.txt"));
        Assert.Equal("maps", Read(beta, "server/data/maps/0000.map"));
        Assert.Contains("C:/Games", Read(beta, "server/worldserver.conf"));
        Assert.Equal("[worldserver]\nRate.XP.Kill = 3\n", Read(beta, "server/worldserver.conf.d/zz-9-local.conf"));
        // a settings file the package newly ships is added
        Assert.Contains("Rate.Dungeon.Kill = 0.6", Read(beta, "server/worldserver.conf.d/zz-1-wow-forever-realm.conf"));
        // the replaced program is in the backup
        Assert.Equal("old world", Read(backup, "server/worldserver" + Exe));
    }

    [Fact]
    public void A_beta_installed_before_045_keeps_every_setting_in_its_files_and_gets_the_new_ones()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);   // no shipped-conf copies: every value in the player's files counts as theirs

        TortoiseBetaUpdate.Apply(NewPackage(dir), beta, TortoiseBetaUpdate.NewBackupFolder(beta, "t", DateTime.Now), "tortoisebots-v0.4.1-0.1.45");

        var bots = Read(beta, "server/worldserver.conf.d/zz-tortoisebots-beta.conf");
        Assert.Contains("TortoiseBots.Pool.MaxCharacters = 150", bots);
        Assert.DoesNotContain("= 200", bots);
        var playerbotConf = Read(beta, "server/aiplayerbot.conf");
        Assert.Contains("AiPlayerbot.NewSetting = 1", playerbotConf);
        Assert.Contains("AiPlayerbot.MinRandomBots = 50", playerbotConf);
    }

    [Fact]
    public void After_that_settings_the_player_never_changed_follow_the_release_and_their_own_changes_stay()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);
        TortoiseBetaUpdate.SaveShippedConf(beta, beta);   // what a 0.1.45 launcher keeps when it installs the beta
        // the player edits one setting and adds one of their own
        var file = Path.Combine(beta, "server", "worldserver.conf.d", "zz-tortoisebots-beta.conf");
        File.WriteAllText(file, File.ReadAllText(file).Replace("TargetOnline = 60", "TargetOnline = 30") + "TortoiseBots.MyOwn = 7\n");
        // the next release changes both shipped values
        var next = NewPackage(dir, "0.1.45");
        File.WriteAllText(Path.Combine(next, "server", "worldserver.conf.d", "zz-tortoisebots-beta.conf"),
            "[worldserver]\nTortoiseBots.Pool.MaxCharacters = 300\nTortoiseBots.Pool.TargetOnline = 100\n");

        TortoiseBetaUpdate.Apply(next, beta, TortoiseBetaUpdate.NewBackupFolder(beta, "b", DateTime.Now), "tortoisebots-v0.4.1-0.1.45");

        var merged = File.ReadAllText(file);
        Assert.Contains("TortoiseBots.Pool.MaxCharacters = 300", merged);   // untouched by the player: the new value
        Assert.Contains("TortoiseBots.Pool.TargetOnline = 30", merged);     // the player's change stays
        Assert.Contains("TortoiseBots.MyOwn = 7", merged);                  // the player's own setting stays
    }

    [Fact]
    public void A_failure_halfway_puts_every_file_back()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);
        var next = NewPackage(dir);
        // a folder where the new package has a file: the copy of that file fails after other files were already written
        Directory.CreateDirectory(Path.Combine(beta, "sql", "custom", "world", "new.sql"));
        var before = Snapshot(beta);

        Assert.ThrowsAny<Exception>(() =>
            TortoiseBetaUpdate.Apply(next, beta, TortoiseBetaUpdate.NewBackupFolder(beta, "t", DateTime.Now), "tortoisebots-v0.4.1-0.1.45"));

        Assert.Equal(before, Snapshot(beta, ignoreBackups: true));
        Assert.Null(TortoiseBeta.InstalledTag(beta));
    }

    private static string Snapshot(string root, bool ignoreBackups = false) => string.Join("\n",
        Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(r => !ignoreBackups || !r.StartsWith("backups/"))
            .OrderBy(r => r, StringComparer.Ordinal)
            .Select(r => r + "=" + File.ReadAllText(Path.Combine(root, r))));

    [Theory]
    [InlineData("server/worldserver.exe", "Copy")]
    [InlineData("server/aiplayerbot.conf", "Merge")]
    [InlineData("server/worldserver.conf.d/tortoisebots.conf", "Merge")]
    [InlineData("repack/templates/realm.conf", "Copy")]
    [InlineData("repack/shipped-conf/server/aiplayerbot.conf", "Skip")]
    [InlineData("config/my.ini", "Skip")]
    [InlineData("mysql-data/auth/x.ibd", "Skip")]
    [InlineData("mysql/bin/mysqld.exe", "Skip")]
    [InlineData("server/data/maps/0000.map", "Skip")]
    [InlineData("certs/chain.pem", "Skip")]
    [InlineData("version.json", "Skip")]
    public void Knows_what_to_do_with_each_file(string relative, string expected) =>
        Assert.Equal(expected, TortoiseBetaUpdate.ActionFor(relative).ToString());

    private static byte[] PackageZip(string version)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                using var writer = new StreamWriter(archive.CreateEntry("WoW-Forever-Bots-beta/" + name).Open());
                writer.Write(text);
            }
            Add(TortoiseBeta.MarkerFile, "beta");
            Add("version.json", $"{{\"version\": \"{version}\"}}");
            Add("server/worldserver" + Exe, "new world");
        }
        return memory.ToArray();
    }

    private static HttpClient Serving(byte[] zip) => new(new FakeHandler(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256")
        ? new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant() + "  x.zip\n", Encoding.ASCII),
        }
        : FakeHandler.Bytes(zip)));

    [Fact]
    public async Task Prepare_unpacks_beside_the_beta_and_changes_nothing_in_it()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);
        var before = Snapshot(beta);

        var root = await TortoiseBetaUpdate.PrepareAsync(Serving(PackageZip("0.1.45")), Release(), beta, _ => { }, default);

        Assert.StartsWith(TortoiseBeta.WorkFolder(beta), root);
        Assert.Equal("new world", Read(root, "server/worldserver" + Exe));
        Assert.Equal(before, Snapshot(beta));
        TortoiseBeta.DeleteWork(beta);
        Assert.False(Directory.Exists(TortoiseBeta.WorkFolder(beta)));
    }

    [Fact]
    public async Task Prepare_refuses_an_older_package()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir, "0.1.44");
        var before = Snapshot(beta);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TortoiseBetaUpdate.PrepareAsync(Serving(PackageZip("0.1.43")), Release(), beta, _ => { }, default));

        Assert.Equal(before, Snapshot(beta));
    }

    [Fact]
    public async Task Backs_up_auth_and_characters_and_playerbot_only_when_the_beta_has_it()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);
        var layout = new MySqlLayout(beta, Path.Combine(beta, "mysql", "bin", "mysqld"), "", Path.Combine(beta, "config", "my.ini"),
            Path.Combine(beta, "mysql-data"), "", "", 3307);
        var backup = Path.Combine(beta, "backups", "pre-test");
        var dumped = new List<string>();

        await TortoiseBetaUpdate.BackupDatabasesAsync(layout, backup, default, (db, file, _) =>
        {
            dumped.Add(db);
            File.WriteAllText(file, new string('x', 200));
            return Task.FromResult<string?>(null);
        });

        Assert.Equal(["auth", "characters"], dumped);
        Assert.True(File.Exists(Path.Combine(backup, "characters.sql.gz")));
        Assert.False(File.Exists(Path.Combine(backup, "characters.sql")));
    }

    [Fact]
    public async Task A_failed_backup_stops_the_update()
    {
        using var dir = new TempDir();
        var beta = InstalledBeta(dir);
        var layout = new MySqlLayout(beta, "", "", "", Path.Combine(beta, "mysql-data"), "", "", 3307);

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => TortoiseBetaUpdate.BackupDatabasesAsync(layout,
            Path.Combine(beta, "backups", "pre-test"), default, (_, _, _) => Task.FromResult<string?>("Access denied")));

        Assert.Contains("auth", e.Message);
        Assert.Contains("Access denied", e.Message);
    }
}
