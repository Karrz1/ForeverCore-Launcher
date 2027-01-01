using WowForeverLauncher.Core.Config;

namespace WowForeverLauncher.Core.Tests.Config;

public class ConfEditorTests
{
    private const string Mark = "# Bots (";

    private static List<string> Lines(params string[] l) => [.. l];

    [Fact]
    public void WriteIntoEmptyFileCreatesSection()
    {
        var lines = new List<string>();
        int disabled = ConfEditor.WriteBlock(lines, Mark, "3)", ["Bots.Size", "Bots.Mode"], ["Off", "2"], [], []);
        Assert.Equal(0, disabled);
        Assert.Equal(
            ["[worldserver]", "# Your own settings. Anything here overrides the realm settings and survives updates.", "# Bots (3)", "Bots.Size = Off", "Bots.Mode = 2"],
            lines);
    }

    [Fact]
    public void WriteIntoFileWithoutSectionAddsHeaderFirst()
    {
        var lines = Lines("# comment", "Other = 1");
        ConfEditor.WriteBlock(lines, Mark, "x)", ["A"], ["1"], [], []);
        Assert.Equal(["[worldserver]", "# Bots (x)", "A = 1", "# comment", "Other = 1"], lines);
    }

    [Fact]
    public void WriteReplacesOldBlockInPlace()
    {
        var lines = Lines("[worldserver]", "First = 1", "# Bots (old)", "A = 5", "B = 6", "Last = 9");
        ConfEditor.WriteBlock(lines, Mark, "new)", ["A", "B"], ["7", "8"], [], []);
        Assert.Equal(["[worldserver]", "First = 1", "# Bots (new)", "A = 7", "B = 8", "Last = 9"], lines);
    }

    [Fact]
    public void WriteMatchesKeysCaseInsensitively()
    {
        var lines = Lines("[worldserver]", "bots.size=1");
        ConfEditor.WriteBlock(lines, Mark, ")", ["Bots.Size"], ["Off"], [], []);
        Assert.Equal(["[worldserver]", "# Bots ()", "Bots.Size = Off"], lines);
    }

    [Fact]
    public void WriteDropsKeysAndOldMarksAndInsertsThereWhenNoOwnBlock()
    {
        var lines = Lines("[worldserver]", "Keep = 1", "# Old tool: x", "Gone = 2", "Tail = 3");
        ConfEditor.WriteBlock(lines, Mark, ")", ["A"], ["1"], ["Gone"], ["# Old tool: "]);
        Assert.Equal(["[worldserver]", "Keep = 1", "# Bots ()", "A = 1", "Tail = 3"], lines);
    }

    [Fact]
    public void WriteTurnsOffSecondWorldserverHeader()
    {
        var lines = Lines("[worldserver]", "A = 1", "[worldserver]", "B = 2");
        int disabled = ConfEditor.WriteBlock(lines, Mark, ")", ["C"], ["3"], [], []);
        Assert.Equal(1, disabled);
        Assert.Contains("# [worldserver]   (a second one stops the server; turned off by the launcher)", lines);
    }

    [Fact]
    public void WriteCommentsOutEarlierDuplicates()
    {
        var lines = Lines("[worldserver]", "X = 1", "Y = 2", "x = 3");
        int disabled = ConfEditor.WriteBlock(lines, Mark, ")", ["C"], ["3"], [], []);
        Assert.Equal(1, disabled);
        Assert.Contains("# X = 1   (set again further down; the later line is used)", lines);
        Assert.Contains("x = 3", lines);
    }

    [Fact]
    public void WriteKeepsBlockOutOfForeignSection()
    {
        // The old block sat under another header: the new one goes right under [worldserver].
        var lines = Lines("[worldserver]", "A = 1", "[other]", "# Bots (old)", "K = 1");
        ConfEditor.WriteBlock(lines, Mark, "new)", ["K"], ["2"], [], []);
        Assert.Equal(["[worldserver]", "# Bots (new)", "K = 2", "A = 1", "[other]"], lines);
    }

    [Fact]
    public void WriteRejectsEmptyMarkAndLengthMismatch()
    {
        Assert.Throws<ArgumentException>(() => ConfEditor.WriteBlock([], "", "", ["A"], ["1"], [], []));
        Assert.Throws<ArgumentException>(() => ConfEditor.WriteBlock([], Mark, "", ["A", "B"], ["1"], [], []));
    }

    [Fact]
    public void SetInPlaceKeepsPositionAndReportsMissing()
    {
        var lines = Lines("[worldserver]", "# note", "A = 1", "Z = 5");
        var edit = ConfEditor.SetInPlace(lines, ["A", "B"], ["10", "20"]);
        Assert.True(edit.SectionFound);
        Assert.True(edit.Changed);
        Assert.Equal(["[worldserver]", "# note", "A = 10", "Z = 5"], lines);
        Assert.Equal([new KeyValuePair<string, string>("B", "20")], edit.Missing);
    }

    [Fact]
    public void SetInPlaceCommentsOutShadowedLine()
    {
        var lines = Lines("[worldserver]", "A = 1", "A = 2");
        var edit = ConfEditor.SetInPlace(lines, ["A"], ["9"]);
        Assert.Equal(1, edit.Disabled);
        Assert.Equal(["[worldserver]", "# A = 1   (set again further down; the later line is used)", "A = 9"], lines);
    }

    [Fact]
    public void SetInPlaceStopsAtNextSection()
    {
        var lines = Lines("[worldserver]", "[other]", "A = 1");
        var edit = ConfEditor.SetInPlace(lines, ["A"], ["9"]);
        Assert.False(edit.Changed);
        Assert.Equal("A = 1", lines[2]);
        Assert.Single(edit.Missing);
    }

    [Theory]
    [InlineData("A = 1")]
    [InlineData("[other]")]
    public void SetInPlaceWithoutLeadingWorldserverSectionTouchesNothing(string first)
    {
        var lines = Lines(first, "A = 1");
        var edit = ConfEditor.SetInPlace(lines, ["A"], ["9"]);
        Assert.False(edit.SectionFound);
        Assert.Equal([first, "A = 1"], lines);
    }

    [Fact]
    public void RemoveBlockRemovesMarkAndFollowingKeys()
    {
        var lines = Lines("[worldserver]", "# Bots off: x", "A = 1", "B = 2", "C = 3");
        var mark = ConfEditor.RemoveBlock(lines, "# Bots off", ["A", "B"]);
        Assert.Equal("# Bots off: x", mark);
        Assert.Equal(["[worldserver]", "C = 3"], lines);
        Assert.Null(ConfEditor.RemoveBlock(lines, "# nothing", ["A"]));
    }

    [Fact]
    public void OwnLinesSkipsTheLauncherBlock()
    {
        var lines = Lines("[worldserver]", "A = 1", "# Bots off: x", "A = 2", "B = 3", "# mine", "A = 4", "[other]", "A = 9");
        Assert.Equal(["A = 1", "A = 4"], ConfEditor.OwnLines(lines, "# Bots off", ["A", "B"]));
    }

    [Fact]
    public void ReadValuesUsesFirstSectionLastLineAndStripsQuotes()
    {
        var values = new string?[3];
        var lines = Lines("# top", "[worldserver]", "A = \"x y\"", "A = z", "B=  \"q\"  ", "[other]", "C = no");
        Assert.True(ConfEditor.ReadValues(lines, ["A", "B", "C"], values));
        Assert.Equal<IEnumerable<string?>>(["z", "q", null], values);
    }

    [Fact]
    public void ReadValuesIgnoresCommentedLines()
    {
        var values = new string?[1];
        Assert.False(ConfEditor.ReadValues(Lines("[worldserver]", "# A = 1"), ["A"], values));
    }

    [Fact]
    public void TurnOffCommentsEveryMatchingLine()
    {
        var lines = new[] { "[worldserver]", "  A = 1 ", "B = 2" };
        Assert.True(ConfEditor.TurnOff(lines, ["A"], "zz-9-local.conf"));
        Assert.Equal("# A = 1   (turned off by the launcher: zz-9-local.conf holds this setting; choose in the launcher)", lines[1]);
        Assert.Equal("B = 2", lines[2]);
        Assert.False(ConfEditor.TurnOff(lines, ["A"], "x"));
    }
}
