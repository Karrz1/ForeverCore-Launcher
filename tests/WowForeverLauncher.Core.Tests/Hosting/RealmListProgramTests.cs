using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Hosting;

/// <summary>0.1.37 hotfix: Host for friends must use the package's own mysql client and the package's own certificates.</summary>
public class RealmListProgramTests
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    [Fact]
    public void ThePackagesOwnMysqlClientIsUsed()
    {
        using var dir = new TempDir();
        var server = Directory.CreateDirectory(Path.Combine(dir.Path, "server")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(dir.Path, "mysql", "bin")).FullName;
        File.WriteAllText(Path.Combine(bin, "mysql" + Exe), "");
        Assert.Equal(Path.Combine(bin, "mysql" + Exe), MysqlCliRealmListEditor.ProgramFor(server));
        Assert.Equal(Path.Combine(bin, "mysql" + Exe), MysqlCliRealmListEditor.ProgramFor(server + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void WithoutAPackageMysqlThePathOneIsUsed()
    {
        using var dir = new TempDir();
        var server = Directory.CreateDirectory(Path.Combine(dir.Path, "server")).FullName;
        Assert.Equal("mysql", MysqlCliRealmListEditor.ProgramFor(server));
        Assert.Equal("mysql", MysqlCliRealmListEditor.ProgramFor(""));
        Assert.Equal("mysql", MysqlCliRealmListEditor.ProgramFor(null));
    }

    [Fact]
    public void ThePasswordGoesIntoAQuotedClientOptionFile()
    {
        Assert.Equal("[client]\npassword=\"\"\n", MysqlCliRealmListEditor.OptionFile(""));
        Assert.Equal("[client]\npassword=\"a\\\"b\\\\c#d\"\n", MysqlCliRealmListEditor.OptionFile("a\"b\\c#d"));
    }
}
