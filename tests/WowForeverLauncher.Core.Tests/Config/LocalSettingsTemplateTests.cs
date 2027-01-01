using WowForeverLauncher.Core.Config;

namespace WowForeverLauncher.Core.Tests.Config;

public class LocalSettingsTemplateTests
{
    private const string Template = "[worldserver]\n# intro\n#BOTS#\n# Rates\nRate.XP.Kill = 1\n#Rate.XP.DungeonKill = 1.8\nPlayerbot.ChatModel.Model = \"llama3.2:3b\"\nSkipCinematics = 0\n";

    [Fact]
    public void Every_setting_is_commented_out_with_the_realms_value_except_the_one_kept_on()
    {
        var text = LocalSettingsTemplate.Build(Template, key => key switch
        {
            "Rate.XP.Kill" => "3",
            "Playerbot.ChatModel.Model" => "gemma",
            "SkipCinematics" => "2",
            _ => null,
        });
        var lines = text.Split('\n');
        Assert.Equal("[worldserver]", lines[0]);
        Assert.Contains("#Rate.XP.Kill = 3", lines);
        Assert.Contains("#Rate.XP.DungeonKill = 1.8", lines);
        Assert.Contains("#Playerbot.ChatModel.Model = \"gemma\"", lines);
        Assert.Contains("SkipCinematics = 2", lines);
        Assert.DoesNotContain("#BOTS#", lines);
        Assert.False(LocalSettingsTemplate.IsStub(lines));   // the server stops on a drop-in without any setting
        Assert.Single(lines, l => !l.StartsWith('#') && l.Contains('='));
    }

    [Fact]
    public void A_stub_is_upgraded_and_a_file_with_settings_is_left_alone()
    {
        var dir = Directory.CreateTempSubdirectory("fl-local-").FullName;
        try
        {
            var layout = new ServerLayout(Path.Combine(dir, "server"));
            Directory.CreateDirectory(layout.ConfDir);
            File.WriteAllText(layout.WorldserverConfPath, "[worldserver]\nRate.XP.Kill = 4\n");
            File.WriteAllText(layout.LocalConfPath, "[worldserver]\n# Your own settings.\n");

            Assert.True(LocalSettingsTemplate.EnsureFile(layout));       // the built-in template
            var text = File.ReadAllText(layout.LocalConfPath);
            Assert.Contains("#Rate.XP.Kill = 4", text);
            Assert.True(File.Exists(layout.LocalConfPath + ".bak"));

            Assert.False(LocalSettingsTemplate.EnsureFile(layout));       // a file the launcher wrote has every setting already
            Assert.Equal(text, File.ReadAllText(layout.LocalConfPath));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private const string Headed = "[worldserver]\n# intro\n\n# ---- Bots ----\n#BOTS#\n# 0 = bots off, 1 = on.\nPlayerbot.Enable = 1\n\n"
        + "# ---- Rates ----\n# Kill XP.\nRate.XP.Kill = 1\n# Dungeon kill XP.\n#Rate.XP.DungeonKill = 1.8\n";

    [Fact]
    public void The_missing_block_has_only_the_settings_the_file_does_not_set_with_their_notes()
    {
        var block = LocalSettingsTemplate.MissingBlock(Headed, key => key == "Playerbot.Enable", key => key == "Rate.XP.Kill" ? "3" : null);
        Assert.Equal(LocalSettingsTemplate.MissingMark, block[1]);
        Assert.DoesNotContain(block, l => l.Contains("Playerbot.Enable") || l.Contains("# ---- Bots") || l.Contains("bots off"));
        Assert.DoesNotContain("# intro", block);
        Assert.Contains("# ---- Rates ----", block);
        Assert.Contains("# Kill XP.", block);
        Assert.Contains("#Rate.XP.Kill = 3", block);
        Assert.Contains("#Rate.XP.DungeonKill = 1.8", block);
        Assert.DoesNotContain(block, l => l.Length > 0 && !l.StartsWith('#'));   // nothing in the block is on

        Assert.Empty(LocalSettingsTemplate.MissingBlock(Headed, _ => true, _ => null));
    }

    [Fact]
    public void A_file_with_settings_keeps_its_lines_and_gets_the_missing_ones_once()
    {
        var dir = Directory.CreateTempSubdirectory("fl-local-").FullName;
        try
        {
            var layout = new ServerLayout(Path.Combine(dir, "server"));
            Directory.CreateDirectory(layout.ConfDir);
            Directory.CreateDirectory(Path.Combine(dir, "templates"));
            File.WriteAllText(Path.Combine(dir, "templates", "zz-9-local.template"), Headed);
            File.WriteAllText(layout.WorldserverConfPath, "[worldserver]\nRate.XP.Kill = 4\n");
            var mine = "[worldserver]\r\n# my own\r\nPlayerbot.Enable = 0\r\nRate.Custom = 7";
            File.WriteAllText(layout.LocalConfPath, mine);

            Assert.True(LocalSettingsTemplate.EnsureFile(layout));
            var text = File.ReadAllText(layout.LocalConfPath);
            Assert.StartsWith(mine + "\r\n", text);                       // his lines, unchanged and in order
            Assert.Equal(mine, File.ReadAllText(layout.LocalConfPath + ".bak"));
            var added = text[mine.Length..];
            Assert.Contains(LocalSettingsTemplate.MissingMark, added);
            Assert.Contains("#Rate.XP.Kill = 4", added);                     // the realm's value
            Assert.Contains("#Rate.XP.DungeonKill = 1.8", added);
            Assert.DoesNotContain("Playerbot.Enable", added);
            Assert.DoesNotContain("\n", added.Replace("\r\n", ""));         // his newline style

            Assert.False(LocalSettingsTemplate.EnsureFile(layout));        // only once
            Assert.Equal(text, File.ReadAllText(layout.LocalConfPath));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void A_file_with_more_than_one_section_is_left_alone()
    {
        var dir = Directory.CreateTempSubdirectory("fl-local-").FullName;
        try
        {
            var layout = new ServerLayout(Path.Combine(dir, "server"));
            Directory.CreateDirectory(layout.ConfDir);
            Directory.CreateDirectory(Path.Combine(dir, "templates"));
            File.WriteAllText(Path.Combine(dir, "templates", "zz-9-local.template"), Headed);
            var mine = "[worldserver]\nPlayerbot.Enable = 0\n[other]\nX = 1\n";
            File.WriteAllText(layout.LocalConfPath, mine);

            Assert.False(LocalSettingsTemplate.EnsureFile(layout));
            Assert.Equal(mine, File.ReadAllText(layout.LocalConfPath));
            Assert.False(File.Exists(layout.LocalConfPath + ".bak"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
