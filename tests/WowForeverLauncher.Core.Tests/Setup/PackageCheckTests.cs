using WowForeverLauncher.Core.Tests.Bots;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Tests.Setup;

public class PackageCheckTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Put(string relative, int size)
    {
        var path = Path.Combine(_dir.Path, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private void List(params string[] lines)
    {
        Directory.CreateDirectory(Path.Combine(_dir.Path, "repack"));
        File.WriteAllLines(Path.Combine(_dir.Path, "repack", PackageCheck.ListFile), lines);
    }

    [Fact]
    public void A_complete_package_has_nothing_missing()
    {
        Put("server/worldserver", 10);
        Put("sql/world.sql", 5);
        List("10\tserver/worldserver", "5\tsql/world.sql");

        Assert.Empty(PackageCheck.MissingFiles(_dir.Path));
    }

    [Fact]
    public void A_missing_or_short_file_is_named_in_list_order_and_backslashes_are_read()
    {
        Put("server/worldserver", 7);
        List("10\tserver/worldserver", "5\tsql\\world.sql", "3\tREADME.md", "junk line", "x\tbad", "4\t");
        Put("README.md", 3);

        Assert.Equal(["server/worldserver", "sql/world.sql"], PackageCheck.MissingFiles(_dir.Path));
    }

    [Fact]
    public void The_launcher_program_is_not_checked_in_any_folder()
    {
        Put("WowForeverLauncher", 1);   // another size than the list says: a hotfix or an update replaced it
        List("100\tWowForeverLauncher", "100\tWoWForeverLauncher.exe", "100\trepack/WoWForeverLauncher.exe.new", "10\tserver/worldserver");

        Assert.Equal(["server/worldserver"], PackageCheck.MissingFiles(_dir.Path));
    }

    [Fact]
    public void Nothing_is_checked_without_a_list_after_the_install_or_once_a_database_exists()
    {
        Assert.Empty(PackageCheck.MissingFiles(_dir.Path));

        List("10\tserver/worldserver");
        Assert.Single(PackageCheck.MissingFiles(_dir.Path));

        Directory.CreateDirectory(Path.Combine(_dir.Path, "mysql-data"));
        Assert.Empty(PackageCheck.MissingFiles(_dir.Path));
        Directory.Delete(Path.Combine(_dir.Path, "mysql-data"));

        Put("secrets/first-login.txt", 1);
        Assert.Empty(PackageCheck.MissingFiles(_dir.Path));
    }

    [Fact]
    public void The_package_folder_is_the_one_with_the_list_also_from_the_repack_folder()
    {
        List("1\ta");
        var repack = Path.Combine(_dir.Path, "repack");

        Assert.Equal(_dir.Path, PackageCheck.FindRoot(null, "", repack));
        Assert.Equal(_dir.Path, PackageCheck.FindRoot(Path.Combine(_dir.Path, "nowhere"), _dir.Path + Path.DirectorySeparatorChar));
        Assert.Null(PackageCheck.FindRoot(Path.Combine(_dir.Path, "server"), null));
    }

    // ---- Find: the checks in order ------------------------------------------------------------------------------------------

    private string Package(string folderName, bool installable = true)
    {
        var root = Path.Combine(_dir.Path, "pkgs", folderName);
        Directory.CreateDirectory(Path.Combine(root, "repack"));
        File.WriteAllText(Path.Combine(root, "repack", "install.ps1"), "");
        if (installable)
        {
            Directory.CreateDirectory(Path.Combine(root, "mysql", "bin"));
            File.WriteAllText(Path.Combine(root, "mysql", "bin", "mysqld" + (OperatingSystem.IsWindows() ? ".exe" : "")), "");
        }
        return root;
    }

    private string Elsewhere => Path.Combine(_dir.Path, "other-temp");

    [Fact]
    public void A_launcher_run_from_the_temporary_folder_is_told_first()
    {
        var root = Package("pkg");
        var problem = PackageCheck.Find(Path.Combine(_dir.Path, "pkgs", "pkg"), [root], tempFolder: _dir.Path);

        Assert.Equal(PackageProblemKind.Temp, problem!.Kind);
        Assert.Equal(root, problem.Folder);
        Assert.Null(PackageCheck.Find(root, [root], tempFolder: Elsewhere));
        Assert.Null(PackageCheck.Find(root + "-more", [], tempFolder: root));   // a folder that only starts with the same letters is not inside it
    }

    [Fact]
    public void Missing_files_come_before_a_path_problem()
    {
        var root = Package(OperatingSystem.IsWindows() ? "my pkg" : "pkg-\u00e9");
        File.WriteAllLines(Path.Combine(root, "repack", PackageCheck.ListFile), ["10\tserver/worldserver"]);

        var problem = PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere);

        Assert.Equal(PackageProblemKind.Missing, problem!.Kind);
        Assert.Equal(["server/worldserver"], problem.Missing);
    }

    [Fact]
    public void A_package_that_needs_the_install_in_a_path_it_refuses_is_told()
    {
        // Windows refuses white space, Linux (MySQL) letters other than plain English ones; a space is fine there
        var root = Package(OperatingSystem.IsWindows() ? "my pkg" : "pkg-\u00e9");

        var problem = PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere);

        Assert.Equal(PackageProblemKind.Path, problem!.Kind);
        Assert.Equal(root, problem.Folder);
        Assert.False(PackageCheck.PathUsable(root));
        Assert.Equal(!OperatingSystem.IsWindows(), PackageCheck.PathUsable(Path.Combine(_dir.Path, "a folder with spaces")));
    }

    [Fact]
    public void A_path_waits_for_the_install_while_a_friends_server_is_selected()
    {
        // issue #27: a package used only to join a friend's server never runs the install, so its path is not a reason to close the launcher
        var root = Package(OperatingSystem.IsWindows() ? "my pkg" : "pkg-\u00e9");

        Assert.Null(PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere, ownServer: false));
        Assert.Equal(PackageProblemKind.Path, PackageCheck.InstallProblem(root)!.Kind);   // asked again when the install is opened
        Assert.Null(PackageCheck.InstallProblem(Package("plain")));
    }

    [Fact]
    public void A_friends_server_still_gets_the_temporary_folder_and_missing_files_checks()
    {
        var root = Package(OperatingSystem.IsWindows() ? "my pkg" : "pkg-\u00e9");
        File.WriteAllLines(Path.Combine(root, "repack", PackageCheck.ListFile), ["10\tserver/worldserver"]);

        Assert.Equal(PackageProblemKind.Missing, PackageCheck.Find(_dir.Path, [root], tempFolder: Elsewhere, ownServer: false)!.Kind);
        Assert.Equal(PackageProblemKind.Temp, PackageCheck.Find(Path.Combine(_dir.Path, "x"), [root], tempFolder: _dir.Path, ownServer: false)!.Kind);
    }

    [Fact]
    public void A_package_that_needs_the_install_inside_OneDrive_is_told()
    {
        var root = Package("plain");
        var above = Path.GetDirectoryName(root)!;

        Assert.Equal(PackageProblemKind.Cloud, PackageCheck.InstallProblem(root, cloudFolders: [null, "", above + Path.DirectorySeparatorChar])!.Kind);
        Assert.Null(PackageCheck.InstallProblem(root, cloudFolders: [Path.Combine(above, "pl"), null]));   // a folder that only starts with the same letters
        Directory.CreateDirectory(Path.Combine(root, "secrets"));
        File.WriteAllText(Path.Combine(root, "secrets", "first-login.txt"), "");
        Assert.Null(PackageCheck.InstallProblem(root, cloudFolders: [above]));   // an installed server keeps running where it is
    }

    [Fact]
    public void A_path_is_not_a_problem_once_installed_or_when_nothing_is_to_install()
    {
        var name = OperatingSystem.IsWindows() ? "my pkg" : "pkg-\u00e9";
        var installed = Package(name + "-1");
        Directory.CreateDirectory(Path.Combine(installed, "secrets"));
        File.WriteAllText(Path.Combine(installed, "secrets", "first-login.txt"), "");
        var noMysql = Package(name + "-2", installable: false);

        Assert.Null(PackageCheck.Find(_dir.Path, [installed], tempFolder: Elsewhere));
        Assert.Null(PackageCheck.Find(_dir.Path, [noMysql], tempFolder: Elsewhere));
        Assert.Null(PackageCheck.Find(_dir.Path, [null, "", Path.Combine(_dir.Path, "nowhere")], tempFolder: Elsewhere));   // no package at all: the launcher alone
        Assert.Null(PackageCheck.InstallProblem(installed));
        Assert.Null(PackageCheck.InstallProblem(noMysql));
    }

    [Fact]
    public void An_install_that_stopped_after_the_server_parts_needs_no_install()
    {
        var root = Package("stopped-late");
        Assert.True(PackageCheck.NeedsInstall(root));
        var exe = OperatingSystem.IsWindows() ? ".exe" : "";
        foreach (var file in new[] { "server/worldserver" + exe, "server/worldserver.conf", "server/bnetserver.conf", "certs/chain.pem" })
        {
            var path = Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
            Assert.True(PackageCheck.NeedsInstall(root));   // not before every part is there
        }
        Directory.CreateDirectory(Path.Combine(root, "mysql-data", "auth"));

        Assert.False(PackageCheck.NeedsInstall(root));   // no secrets/first-login.txt, but the server is set up (stopped at the account step)
        Assert.True(PackageCheck.HasOwnServer(root));
    }

    [Fact]
    public void First_login_alone_means_installed()
    {
        var root = Package("finished");
        Directory.CreateDirectory(Path.Combine(root, "secrets"));
        File.WriteAllText(Path.Combine(root, "secrets", "first-login.txt"), "");
        Assert.True(PackageCheck.HasOwnServer(root));
        Assert.False(PackageCheck.NeedsInstall(root));
    }
}
