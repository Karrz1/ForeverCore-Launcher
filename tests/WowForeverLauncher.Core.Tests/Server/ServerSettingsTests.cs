using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

public class ServerSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fl-settings-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Settings_round_trip_through_json()
    {
        var path = Path.Combine(_dir, "sub", "server-settings.json");
        new ServerSettings { ServerDir = "/srv/wow", WorldStopTimeoutSeconds = 7, LogsDir = "elsewhere" }.Save(path);

        var loaded = ServerSettings.Load(path);

        Assert.Equal("/srv/wow", loaded.ServerDir);
        Assert.Equal(7, loaded.WorldStopTimeoutSeconds);
        Assert.Equal("elsewhere", loaded.LogsDir);
        Assert.Equal(new ServerSettings().LoginConf, loaded.LoginConf);
    }

    [Fact]
    public void Load_of_a_missing_or_broken_file_gives_defaults()
    {
        Assert.False(ServerSettings.Load(Path.Combine(_dir, "none.json")).IsConfigured);
        var broken = Path.Combine(_dir, "broken.json");
        File.WriteAllText(broken, "{ not json");
        Assert.False(ServerSettings.Load(broken).IsConfigured);
    }

    [Fact]
    public void Sibling_server_folder_needs_both_servers()
    {
        var program = Path.Combine(_dir, "WoWForeverLauncher");
        Assert.Null(ServerSettings.SiblingServerDir(program));
        Directory.CreateDirectory(Path.Combine(_dir, "server"));
        var defaults = new ServerSettings();
        File.WriteAllText(Path.Combine(_dir, "server", defaults.WorldBinary), "");
        Assert.Null(ServerSettings.SiblingServerDir(program));
        File.WriteAllText(Path.Combine(_dir, "server", defaults.LoginBinary), "");
        Assert.Equal(Path.Combine(_dir, "server"), ServerSettings.SiblingServerDir(program));
        Assert.Null(ServerSettings.SiblingServerDir(null));
    }

    [Fact]
    public void Sibling_server_folder_is_found_beside_a_mac_app_bundle()
    {
        var defaults = new ServerSettings();
        var server = Directory.CreateDirectory(Path.Combine(_dir, "server")).FullName;
        File.WriteAllText(Path.Combine(server, defaults.WorldBinary), "");
        File.WriteAllText(Path.Combine(server, defaults.LoginBinary), "");
        var program = Path.Combine(_dir, "WoW Forever Launcher.app", "Contents", "MacOS", "WowForeverLauncher");

        Assert.Equal(server, ServerSettings.SiblingServerDir(program));
    }

    [Fact]
    public void Default_path_is_next_to_settings_json()
    {
        Assert.Equal("server-settings.json", Path.GetFileName(ServerSettings.DefaultPath));
        Assert.Equal(Path.GetDirectoryName(WowForeverLauncher.Core.Settings.LauncherSettings.DefaultPath), Path.GetDirectoryName(ServerSettings.DefaultPath));
    }

    [Fact]
    public void Validate_names_the_first_problem()
    {
        var s = new ServerSettings { LoginBinary = "bnetserver", WorldBinary = "worldserver" };
        Assert.Equal("Choose the server folder.", s.Validate());
        s.ServerDir = Path.Combine(_dir, "gone");
        Assert.Contains("does not exist", s.Validate());
        s.ServerDir = _dir;
        Assert.Equal($"bnetserver was not found in \"{_dir}\".", s.Validate());
        foreach (var f in new[] { "bnetserver", "worldserver", "bnetserver.conf", "worldserver.conf" })
            File.WriteAllText(Path.Combine(_dir, f), "");
        Assert.Null(s.Validate());
    }

    [Fact]
    public void Paths_resolve_against_the_server_folder_and_logs_dir_comes_from_the_conf()
    {
        var s = new ServerSettings { ServerDir = _dir };
        Assert.Equal(Path.Combine(_dir, "worldserver.conf"), s.WorldConfPath);
        Assert.Equal(Path.Combine(_dir, "logs"), s.ResolveLogsDir());
        File.WriteAllText(s.WorldConfPath, "LogsDir = \"/var/log/wow\"\n");
        var logs = Path.GetFullPath("/var/log/wow");   // C:\var\log\wow on Windows
        Assert.Equal(logs, s.ResolveLogsDir());
        Assert.Equal(Path.Combine(logs, "Server.log"), s.LogFilePath(ServerRole.World));
        Assert.Equal(Path.Combine(logs, "Bnet.log"), s.LogFilePath(ServerRole.Login));
        s.LogsDir = "mine";
        Assert.Equal(Path.Combine(_dir, "mine"), s.ResolveLogsDir());
    }

    [Fact]
    public void Ports_use_conf_values_and_fall_back_to_the_server_defaults()
    {
        var s = new ServerSettings { ServerDir = _dir };
        Assert.Equal(new ServerPorts(1119, 8081, 8085), s.ResolvePorts());
        File.WriteAllText(s.LoginConfPath, "BattlenetPort = 2000\nLoginREST.Port=2001\n");
        File.WriteAllText(s.WorldConfPath, "WorldServerPort = 3000\n");
        Assert.Equal(new ServerPorts(2000, 2001, 3000), s.ResolvePorts());
    }

    [Fact]
    public void ConfFile_parses_comments_sections_quotes_and_later_files_override()
    {
        var conf = ServerConfFile.Parse("[worldserver]\n# Comment = no\nA = 1\r\nB = \"two words\"\nbad line\nA = 3\n");
        Assert.Equal("3", conf.Get("a"));
        Assert.Equal("two words", conf.Get("B"));
        Assert.Null(conf.Get("Comment"));

        var path = Path.Combine(_dir, "w.conf");
        File.WriteAllText(path, "X = main\nY = main\n");
        Directory.CreateDirectory(path + ".d");
        File.WriteAllText(Path.Combine(path + ".d", "b.conf"), "X = b\n");
        File.WriteAllText(Path.Combine(path + ".d", "a.conf"), "X = a\nY = a\n");
        File.WriteAllText(Path.Combine(path + ".d", "ignored.txt"), "X = txt\n");
        var merged = ServerConfFile.Load(path);
        Assert.Equal("b", merged.Get("X"));
        Assert.Equal("a", merged.Get("Y"));
    }

    [Fact]
    public void ConfFile_load_gives_the_same_values_until_a_file_changes()
    {
        // the status polls load the conf files every 2-3 s; unchanged files are not read again, a changed or added one is
        var path = Path.Combine(_dir, "c.conf");
        File.WriteAllText(path, "X = 1\n");
        var old = DateTime.UtcNow.AddMinutes(-5);
        File.SetLastWriteTimeUtc(path, old);
        var first = ServerConfFile.Load(path);
        Assert.Same(first, ServerConfFile.Load(path));

        File.WriteAllText(path, "X = 2\n");   // same size, new time
        File.SetLastWriteTimeUtc(path, old.AddSeconds(1));
        Assert.Equal("2", ServerConfFile.Load(path).Get("X"));

        Directory.CreateDirectory(path + ".d");
        File.WriteAllText(Path.Combine(path + ".d", "z.conf"), "X = 3\n");
        Assert.Equal("3", ServerConfFile.Load(path).Get("X"));   // just written: read straight from the files

        File.WriteAllText(path, "X = 4\n");   // a write in the last 2 s is never cached, however quick the next one is
        Assert.Equal("3", ServerConfFile.Load(path).Get("X"));
        File.Delete(Path.Combine(path + ".d", "z.conf"));
        Assert.Equal("4", ServerConfFile.Load(path).Get("X"));
    }

    [Fact]
    public void Database_endpoint_comes_from_LoginDatabaseInfo()
    {
        Assert.Equal(("127.0.0.1", 3306), ServerConfFile.Parse("LoginDatabaseInfo = \"127.0.0.1;3306;trinity;pw;auth\"").DatabaseEndpoint());
        Assert.Null(ServerConfFile.Parse("LoginDatabaseInfo = \"junk\"").DatabaseEndpoint());
        Assert.Null(ServerConfFile.Parse("").DatabaseEndpoint());
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    public void Factory_returns_the_unix_controller_on_linux_and_macos()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            return;
        using var controller = ServerControllers.Create(new ServerSettings { ServerDir = _dir });
        Assert.IsType<UnixServerController>(controller);
    }

    private string MakeServers(string dir)
    {
        Directory.CreateDirectory(dir);
        var d = new ServerSettings();
        File.WriteAllText(Path.Combine(dir, d.LoginBinary), "");
        File.WriteAllText(Path.Combine(dir, d.WorldBinary), "");
        return dir;
    }

    [Fact]
    public void The_unpacked_package_folder_is_taken_for_its_server_folder()
    {
        var server = MakeServers(Path.Combine(_dir, "pkg", "server"));
        Assert.Equal(server, ServerSettings.ServerFolderFrom(Path.Combine(_dir, "pkg")));
        Assert.Equal(server, ServerSettings.ServerFolderFrom(Path.Combine(_dir, "pkg") + Path.DirectorySeparatorChar));
        Assert.Equal(server, ServerSettings.ServerFolderFrom(server));
    }

    [Fact]
    public void A_zip_unpacked_into_a_folder_of_its_own_is_found_one_level_down()
    {
        var server = MakeServers(Path.Combine(_dir, "Downloads", "WoW-Forever-Bots-0.1.37.4", "server"));
        Assert.Equal(server, ServerSettings.ServerFolderFrom(Path.Combine(_dir, "Downloads")));
    }

    [Fact]
    public void A_folder_without_servers_is_left_as_picked()
    {
        var game = Path.Combine(_dir, "World of Warcraft", "_forever_");
        Directory.CreateDirectory(game);
        Assert.Equal(game, ServerSettings.ServerFolderFrom(game));
        Assert.Equal("", ServerSettings.ServerFolderFrom(""));
        var missing = Path.Combine(_dir, "nowhere");
        Assert.Equal(missing, ServerSettings.ServerFolderFrom(missing));
    }
}
