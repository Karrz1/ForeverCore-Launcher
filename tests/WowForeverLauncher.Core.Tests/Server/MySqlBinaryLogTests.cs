using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Tests.Bots;

namespace WowForeverLauncher.Core.Tests.Server;

public class MySqlBinaryLogTests
{
    private static MySqlLayout Layout(TempDir dir) => new(dir.Path, dir.Combine("mysql", "bin", "mysqld"), dir.Combine("mysql", "bin", "mysqladmin"),
        dir.Combine("config", "my.ini"), dir.Combine("mysql-data"), dir.Combine("mysql-data", "mysql-error.log"), dir.Combine("mysql-data", "stderr.log"), 3307);

    [Fact]
    public void The_binary_log_is_turned_off_and_its_old_files_removed()
    {
        using var dir = new TempDir();
        dir.Write("config/my.ini", "[mysqld]\nport=3307\n[client]\nport=3307\n");
        dir.Write("mysql-data/binlog.000001", "x");
        dir.Write("mysql-data/binlog.000412", "x");
        dir.Write("mysql-data/binlog.index", "x");
        dir.Write("mysql-data/ibdata1", "keep");
        dir.Write("mysql-data/binlog.notes.txt", "keep");

        SystemMySqlProcesses.NoBinaryLog(Layout(dir));

        Assert.Equal(["[mysqld]", "skip-log-bin", "port=3307", "[client]", "port=3307"], File.ReadAllLines(dir.Combine("config", "my.ini")));
        Assert.Equal(["binlog.notes.txt", "ibdata1"], Directory.GetFiles(dir.Combine("mysql-data")).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public void A_my_ini_that_already_has_it_is_left_as_it_is()
    {
        using var dir = new TempDir();
        const string ini = "[mysqld]\nport=3307\ndisable_log_bin\n";
        dir.Write("config/my.ini", ini);
        SystemMySqlProcesses.NoBinaryLog(Layout(dir));
        Assert.Equal(ini, File.ReadAllText(dir.Combine("config", "my.ini")));
    }
}
