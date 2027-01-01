using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class ConfEditorTests
{
    private static (TempDir Dir, LocalConfEditor Conf) Setup(string? worldserverConf = null)
    {
        var dir = new TempDir();
        if (worldserverConf is not null)
            dir.Write("server/worldserver.conf", worldserverConf);
        Directory.CreateDirectory(dir.Combine("server", "worldserver.conf.d"));
        return (dir, new LocalConfEditor(dir.Combine("server")));
    }

    [Fact]
    public void Write_creates_the_file_with_header_and_block()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var result = conf.Write(new ConfBlock("# Realm type: ", "PvP (note)", ["GameType"], ["1"]));

        Assert.Equal(0, result.Tidied);
        var lines = File.ReadAllLines(conf.LocalConfPath);
        Assert.Equal("[worldserver]", lines[0]);
        Assert.Contains("# Realm type: PvP (note)", lines);
        Assert.Contains("GameType = 1", lines);
    }

    [Fact]
    public void Write_replaces_the_old_block_and_keeps_other_lines()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nMine = 5\n# Realm type: Normal\nGameType = 0\nOther = 1\n");

        conf.Write(new ConfBlock("# Realm type: ", "RP", ["GameType"], ["6"]));

        var lines = File.ReadAllLines(conf.LocalConfPath);
        Assert.Equal(["[worldserver]", "Mine = 5", "# Realm type: RP", "GameType = 6", "Other = 1"], lines);
        Assert.True(File.Exists(conf.LocalConfPath + ".bak"));
    }

    [Fact]
    public void Write_comments_out_duplicates_and_a_second_header_and_counts_them()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nA = 1\nA = 2\n[worldserver]\n");

        var result = conf.Write(new ConfBlock("# X: ", "", ["B"], ["3"]));

        Assert.Equal(2, result.Tidied);
        var text = File.ReadAllText(conf.LocalConfPath);
        Assert.Contains("# A = 1   (set again further down; the later line is used)", text);
        Assert.Contains("(a second one stops the server; turned off by the launcher)", text);
    }

    [Fact]
    public void Write_drops_old_keys_and_old_marks()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n# Bot numbers: old\nPlayerbot.World.MaxBots = 120\nKeep = 1\n");

        conf.Write(new ConfBlock("# Bots (", "Low): n", ["Bots.Reserve"], ["600"]) { Drop = ["Playerbot.World.MaxBots"], OldMarks = ["# Bot numbers: "] });

        Assert.Equal(["[worldserver]", "# Bots (Low): n", "Bots.Reserve = 600", "Keep = 1"], File.ReadAllLines(conf.LocalConfPath));
    }

    [Fact]
    public void Read_returns_the_last_value_and_names_a_later_file_that_wins()
    {
        var (dir, conf) = Setup("[worldserver]\nGameType = 1\nA = \"quoted\"\n");
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nGameType = 6\n");
        var later = dir.Write("server/worldserver.conf.d/zz-9-zlater.conf", "[worldserver]\nGameType = 8\n");

        var read = conf.Read(["GameType", "A", "Missing"]);

        Assert.Equal(new string?[] { "8", "quoted", null }, read.Values);
        Assert.Equal(Path.GetFullPath(later), Path.GetFullPath(read.LaterFile!));   // the same file, whichever separators
    }

    [Fact]
    public void Read_ignores_a_second_section()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nA = 1\n[other]\nA = 2\n");
        Assert.Equal("1", conf.Read(["A"]).Values[0]);
    }

    [Fact]
    public void Write_turns_off_the_same_keys_in_later_files_and_keeps_a_bak()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        var later = dir.Write("server/worldserver.conf.d/zz-9-zlater.conf", "[worldserver]\nGameType = 8\nKeep = 1\n");

        var result = conf.Write(new ConfBlock("# Realm type: ", "", ["GameType"], ["0"]));

        Assert.Equal(["zz-9-zlater.conf"], result.LaterOff);
        var text = File.ReadAllText(later);
        Assert.Contains("# GameType = 8   (turned off by the launcher: zz-9-local.conf holds this setting", text);
        Assert.Contains("Keep = 1", text);
        Assert.True(File.Exists(later + ".bak"));
        Assert.Equal("0", conf.Read(["GameType"]).Values[0]);
    }

    [Fact]
    public void SetInPlace_changes_the_value_where_it_is_and_appends_missing_keys()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n# my note\nPlayerbot.Enable = 1\nOther = 2\n");

        conf.SetInPlace("# Bots on or off: ", ["Playerbot.Enable", "New.Key"], ["0", "7"]);

        var lines = File.ReadAllLines(conf.LocalConfPath);
        Assert.Equal(1, lines.Count(l => l.StartsWith("Playerbot.Enable")));
        Assert.Contains("Playerbot.Enable = 0", lines);
        Assert.Contains("Other = 2", lines);
        Assert.Contains("# my note", lines);
        Assert.Contains("New.Key = 7", lines);
        Assert.Contains(lines, l => l.StartsWith("# Bots on or off: "));
    }

    [Fact]
    public void RemoveBlock_removes_the_mark_and_its_key_lines_only()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n# Bots off: x | yours before: A = 1\nA = 0\nB = 0\nC = 9\n");

        var mark = conf.RemoveBlock("# Bots off: ", ["A", "B"]);

        Assert.Equal("# Bots off: x | yours before: A = 1", mark);
        Assert.Equal(["[worldserver]", "C = 9"], File.ReadAllLines(conf.LocalConfPath));
        Assert.Null(conf.RemoveBlock("# Missing", ["A"]));
    }

    [Fact]
    public void OwnLines_skips_the_launchers_block()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\nA = 5\n# Bots off: x\nA = 0\nB = 0\nC = 1\nB = 3\n");
        Assert.Equal(["A = 5", "B = 3"], conf.OwnLines("# Bots off: ", ["A", "B"]));
    }

    [Fact]
    public void Adopt_moves_a_later_files_values_into_the_launchers_block()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\n");
        var later = dir.Write("server/worldserver.conf.d/zz-9-zlater.conf", "[worldserver]\nGameType = 8\n");

        var turnedOff = conf.Adopt("# Realm type: ", values => "note " + values[0], ["GameType"]);

        Assert.Equal(["zz-9-zlater.conf"], turnedOff);
        Assert.Contains("GameType = 8", File.ReadAllLines(conf.LocalConfPath));
        Assert.Contains("# GameType = 8", File.ReadAllText(later));
        Assert.Empty(conf.Adopt("# Realm type: ", _ => "", ["GameType"])); // nothing later any more
    }

    [Fact]
    public void Crlf_files_stay_crlf()
    {
        var (dir, conf) = Setup();
        using var _ = dir;
        File.WriteAllText(conf.LocalConfPath, "[worldserver]\r\nA = 1\r\n");
        conf.Write(new ConfBlock("# X: ", "", ["B"], ["2"]));
        var text = File.ReadAllText(conf.LocalConfPath);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
    }

    [Fact]
    public void A_local_name_with_a_path_is_refused()
        => Assert.Throws<ArgumentException>(() => new LocalConfEditor("/x", "../evil.conf"));
}
