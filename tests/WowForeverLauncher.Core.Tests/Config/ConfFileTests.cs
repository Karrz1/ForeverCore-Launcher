using WowForeverLauncher.Core.Config;

namespace WowForeverLauncher.Core.Tests.Config;

public sealed class ConfFileTests : IDisposable
{
    private const string Mark = "# Realm type: ";
    private readonly string _server = Directory.CreateTempSubdirectory("conftest").FullName;
    private readonly ConfFile _conf;

    public ConfFileTests() => _conf = new ConfFile(new ServerLayout(_server));

    public void Dispose() => Directory.Delete(_server, true);

    private string Dropin(string name) => Path.Combine(_server, "worldserver.conf.d", name);

    private void Put(string relative, string text)
    {
        var path = Path.Combine(_server, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Local => File.ReadAllText(Dropin("zz-9-local.conf"));

    [Fact]
    public void WriteCreatesDropinWithSection()
    {
        var change = _conf.Write(Mark, "PvE", ["GameType"], ["0"]);
        Assert.Equal(0, change.DisabledLines);
        Assert.Empty(change.LaterFilesOff);
        Assert.Contains("[worldserver]", Local);
        Assert.Contains("# Realm type: PvE", Local);
        Assert.Contains("GameType = 0", Local);
    }

    [Fact]
    public void WriteKeepsExistingLineEndingsAndBacksUp()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\r\nA = 1\r\n");
        _conf.Write(Mark, "", ["B"], ["2"]);
        Assert.Equal("[worldserver]\r\n# Realm type: \r\nB = 2\r\nA = 1\r\n", Local);
        Assert.Equal("[worldserver]\r\nA = 1\r\n", File.ReadAllText(Dropin("zz-9-local.conf.bak")));
    }

    [Fact]
    public void WriteUsesLfWhenFileUsesLf()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nA = 1\n");
        _conf.Write(Mark, "", ["B"], ["2"]);
        Assert.DoesNotContain('\r', Local);
    }

    [Fact]
    public void ReadAppliesServerOrderAndReportsOverride()
    {
        Put("worldserver.conf", "[worldserver]\nGameType = 1\nRealmZone = 1\n");
        Put("worldserver.conf.d/aa-first.conf", "[worldserver]\nGameType = 6\n");
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nGameType = 0\n");
        Put("worldserver.conf.d/zz-late.conf", "[worldserver]\nGameType = \"4\"\n");

        var read = _conf.Read(["GameType", "RealmZone", "Missing"]);
        Assert.Equal<IEnumerable<string?>>(["4", "1", null], read.Values);
        Assert.Equal(Dropin("zz-late.conf"), read.OverriddenBy);
    }

    [Fact]
    public void ReadWithoutOverrideReportsNone()
    {
        Put("worldserver.conf.d/aa.conf", "[worldserver]\nGameType = 6\n");
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nGameType = 0\n");
        var read = _conf.Read(["GameType"]);
        Assert.Equal<IEnumerable<string?>>(["0"], read.Values);
        Assert.Null(read.OverriddenBy);
    }

    [Fact]
    public void ReadIgnoresSecondSectionAndMissingFiles()
    {
        Put("worldserver.conf.d/a.conf", "[worldserver]\nA = 1\n[other]\nA = 2\n");
        Assert.Equal<IEnumerable<string?>>(["1"], _conf.Read(["A"]).Values);
        Assert.Equal<IEnumerable<string?>>([null], new ConfFile(new ServerLayout(Path.Combine(_server, "nope"))).Read(["A"]).Values);
    }

    [Fact]
    public void WriteTurnsOffLaterOverridesAndKeepsOneBackup()
    {
        Put("worldserver.conf.d/zz-late.conf", "[worldserver]\nGameType = 4\nOther = 1\n");
        var change = _conf.Write(Mark, "", ["GameType"], ["0"]);
        Assert.Equal(["zz-late.conf"], change.LaterFilesOff);
        var late = File.ReadAllText(Dropin("zz-late.conf"));
        Assert.Contains("# GameType = 4   (turned off by the launcher: zz-9-local.conf", late);
        Assert.Contains("Other = 1", late);
        Assert.Equal("[worldserver]\nGameType = 4\nOther = 1\n", File.ReadAllText(Dropin("zz-late.conf.bak")));

        File.WriteAllText(Dropin("zz-late.conf"), "[worldserver]\nGameType = 5\n");
        _conf.Write(Mark, "", ["GameType"], ["1"]);
        Assert.Equal("[worldserver]\nGameType = 4\nOther = 1\n", File.ReadAllText(Dropin("zz-late.conf.bak")));
    }

    [Fact]
    public void LaterFindsOnlyFilesAfterLocalThatSetKeysInFirstSection()
    {
        Put("worldserver.conf.d/aa.conf", "[worldserver]\nK = 1\n");
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\n");
        Put("worldserver.conf.d/zz-b.conf", "[worldserver]\nK = 2\n");
        Put("worldserver.conf.d/zz-c.conf", "[worldserver]\nOther = 2\n");
        Put("worldserver.conf.d/zz-d.conf", "[worldserver]\n[x]\nK = 2\n");
        Assert.Equal([Dropin("zz-b.conf")], _conf.Later(["K"]));
    }

    [Fact]
    public void SetInPlaceEditsInPlaceAndAppendsMissingKeys()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\n# mine\nA = 1\nZ = 2\n");
        var change = _conf.SetInPlace("# Game settings", ["A", "B"], ["5", "6"]);
        Assert.Equal(0, change.DisabledLines);
        var lines = File.ReadAllLines(Dropin("zz-9-local.conf"));
        Assert.Contains("A = 5", lines);
        Assert.Contains("B = 6", lines);
        Assert.Contains("# mine", lines);
        Assert.Contains("# Game settings", lines);
        Assert.Equal(1, lines.Count(l => l.StartsWith("A = ")));
        Assert.True(Array.IndexOf(lines, "A = 5") < Array.IndexOf(lines, "Z = 2"));
    }

    [Fact]
    public void SetInPlaceWithoutSectionFallsBackToBlock()
    {
        _conf.SetInPlace("# Game settings", ["A"], ["5"]);
        Assert.Equal(["[worldserver]", "# Your own settings. Anything here overrides the realm settings and survives updates.", "# Game settings", "A = 5"],
            File.ReadAllLines(Dropin("zz-9-local.conf")));
    }

    [Fact]
    public void SetInPlaceTurnsOffLaterFile()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nA = 1\n");
        Put("worldserver.conf.d/zz-x.conf", "[worldserver]\nA = 7\n");
        var change = _conf.SetInPlace("# m", ["A"], ["2"]);
        Assert.Equal(["zz-x.conf"], change.LaterFilesOff);
        Assert.StartsWith("# A = 7", File.ReadAllLines(Dropin("zz-x.conf"))[1]);
    }

    [Fact]
    public void AdoptCopiesEffectiveValuesWhenOverridden()
    {
        Put("worldserver.conf", "[worldserver]\nA = 1\nB = 2\n");
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nA = 0\n");
        Put("worldserver.conf.d/zz-x.conf", "[worldserver]\nA = 9\n");
        string?[]? seen = null;
        var off = _conf.Adopt("# Adopted: ", have => { seen = have; return "n"; }, ["A", "B", "C"]);
        Assert.Equal(["zz-x.conf"], off);
        Assert.Equal<IEnumerable<string?>>(["9", "2", null], seen);
        var local = File.ReadAllLines(Dropin("zz-9-local.conf"));
        Assert.Contains("# Adopted: n", local);
        Assert.Contains("A = 9", local);
        Assert.Contains("B = 2", local);
        Assert.DoesNotContain(local, l => l.StartsWith("C"));
    }

    [Fact]
    public void AdoptDoesNothingWithoutOverride()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nA = 0\n");
        Assert.Empty(_conf.Adopt("# m", _ => "", ["A"]));
        Assert.Equal("[worldserver]\nA = 0\n", Local);
    }

    [Fact]
    public void RemoveBlockAndOwnLines()
    {
        Put("worldserver.conf.d/zz-9-local.conf", "[worldserver]\nA = 1\n# Off: x\nA = 2\nB = 3\n");
        Assert.Equal(["A = 1"], _conf.OwnLines("# Off", ["A", "B"]));
        Assert.Equal("# Off: x", _conf.RemoveBlock("# Off", ["A", "B"]));
        Assert.Equal("[worldserver]\nA = 1\n", Local);
        Assert.Null(_conf.RemoveBlock("# Off", ["A"]));
    }

    [Fact]
    public void MissingDropinIsHandled()
    {
        Assert.Null(_conf.RemoveBlock("# x", ["A"]));
        Assert.Empty(_conf.OwnLines("# x", ["A"]));
    }
}

public sealed class ServerLayoutTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("layout").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private void Config(string name, string text)
    {
        Directory.CreateDirectory(Path.Combine(_root, "config"));
        File.WriteAllText(Path.Combine(_root, "config", name), text);
    }

    [Fact]
    public void Defaults()
    {
        var layout = ServerLayout.FromRoot(_root);
        Assert.Equal(Path.Combine(_root, "server"), layout.ServerDir);
        Assert.Equal(Path.Combine(_root, "server", "worldserver.conf.d", "zz-9-local.conf"), layout.LocalConfPath);
    }

    [Fact]
    public void ServerDirOverrideNeedsExistingFolder()
    {
        Directory.CreateDirectory(Path.Combine(_root, "elsewhere"));
        Config("server-dir.txt", "# comment\n\nelsewhere\n");
        Assert.Equal(Path.Combine(_root, "elsewhere"), ServerLayout.FromRoot(_root).ServerDir);
        Config("server-dir.txt", "missing");
        Assert.Equal(Path.Combine(_root, "server"), ServerLayout.FromRoot(_root).ServerDir);
    }

    [Theory]
    [InlineData("my-local.conf", "my-local.conf")]
    [InlineData("../evil.conf", "zz-9-local.conf")]
    [InlineData("noext", "zz-9-local.conf")]
    public void LocalNameIsValidated(string given, string expected)
    {
        Config("local-conf-name.txt", given);
        Assert.Equal(expected, Path.GetFileName(ServerLayout.FromRoot(_root).LocalConfPath));
    }

    [Fact]
    public void RestartScriptMustExist()
    {
        Assert.Null(ServerLayout.RestartScript(_root));
        var script = Path.Combine(_root, "restart.sh");
        File.WriteAllText(script, "");
        Config("restart-script.txt", script);
        Assert.Equal(script, ServerLayout.RestartScript(_root));
    }

    [Fact]
    public void ConfFilesAreWorldserverConfThenSortedDropins()
    {
        var layout = new ServerLayout(_root);
        Directory.CreateDirectory(layout.ConfDir);
        File.WriteAllText(layout.WorldserverConfPath, "");
        File.WriteAllText(Path.Combine(layout.ConfDir, "b.conf"), "");
        File.WriteAllText(Path.Combine(layout.ConfDir, "A.conf"), "");
        File.WriteAllText(Path.Combine(layout.ConfDir, "c.conf.dist"), "");
        Assert.Equal([layout.WorldserverConfPath, Path.Combine(layout.ConfDir, "A.conf"), Path.Combine(layout.ConfDir, "b.conf")], layout.ConfFiles());
        Assert.False(layout.IsLocalConf(Path.Combine(layout.ConfDir, "b.conf")));
        Assert.True(layout.IsLocalConf(Path.Combine(layout.ConfDir, "..", "worldserver.conf.d", "zz-9-local.conf")));
    }
}
