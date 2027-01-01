using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class PackageChoiceTests
{
    private static BotPaths PackagePaths(TempDir dir, bool package = true)
    {
        Directory.CreateDirectory(dir.Combine("pkg", "server"));
        if (package)
            Directory.CreateDirectory(dir.Combine("pkg", "repack"));
        return new BotPaths(dir.Combine("home"), dir.Combine("pkg", "server"), dir.Combine("pkg", "repack", "bot-bridge"));
    }

    private static string[] ConfigLines(TempDir dir) => File.ReadAllLines(dir.Combine("pkg", "config", "ai-bots.txt"));

    [Fact]
    public void In_a_package_the_choice_is_written_to_config_ai_bots_txt_as_the_menu_start_reads_it()
    {
        using var dir = new TempDir();
        var paths = PackagePaths(dir);

        AiChoiceStore.Save(paths, new AiChoice { On = true, Model = "gemma4:12b", Workers = 4, Swearing = true });

        var lines = ConfigLines(dir);
        foreach (var expected in new[] { "on=1", "model=gemma4:12b", "workers=4", "swearing=1", "service=ollama" })
            Assert.Contains(expected, lines);
        Assert.True(File.Exists(paths.ChoiceFile));   // the launcher's own copy stays
    }

    [Fact]
    public void Turning_the_bots_off_turns_the_copy_off()
    {
        using var dir = new TempDir();
        var paths = PackagePaths(dir);
        AiChoiceStore.Save(paths, new AiChoice { On = true, Model = "gemma4:12b" });

        AiChoiceStore.Save(paths, new AiChoice { On = false, Model = "gemma4:12b" });

        Assert.Contains("on=0", ConfigLines(dir));
    }

    [Theory]
    [InlineData(AiService.Ollama, 1)]
    [InlineData(AiService.Api, 1)]
    [InlineData(AiService.Remote, 1)]
    [InlineData(AiService.Program, 0)]
    public void Only_the_players_own_program_is_written_as_off_and_the_service_is_named(string service, int on)
    {
        using var dir = new TempDir();
        var paths = PackagePaths(dir);

        AiChoiceStore.Save(paths, new AiChoice { On = true, Service = service, Model = "gemma4:12b", RemoteUrl = "http://other-pc:11434" });

        var lines = ConfigLines(dir);
        Assert.Contains($"on={on}", lines);
        Assert.Contains($"service={service}", lines);
        Assert.Equal(service == AiService.Remote, lines.Contains("bridgeurl=http://other-pc:11434/v1"));
    }

    [Fact]
    public void The_python_and_ollama_of_the_launchers_own_folder_are_named_when_they_are_there()
    {
        using var dir = new TempDir();
        var paths = PackagePaths(dir);
        AiChoiceStore.Save(paths, new AiChoice { On = true, Model = "gemma4:12b" });
        var before = ConfigLines(dir);
        Assert.DoesNotContain(before, l => l.StartsWith("python=", StringComparison.Ordinal));
        Assert.Contains($"home={paths.HomeDir}", before);

        var python = dir.Write(OperatingSystem.IsWindows() ? "home/python/python.exe" : "home/python/bin/python", "");
        var ollama = dir.Write(OperatingSystem.IsWindows() ? "home/ollama/bin/ollama.exe" : "home/ollama/bin/ollama", "");
        Assert.NotNull(python);
        AiChoiceStore.Save(paths, new AiChoice { On = true, Model = "gemma4:12b" });

        var after = ConfigLines(dir);
        Assert.Contains(after, l => l.StartsWith("python=", StringComparison.Ordinal) && l.EndsWith(Path.GetFileName(python), StringComparison.Ordinal));
        if (!OperatingSystem.IsWindows())
            Assert.Contains($"ollama={paths.OllamaDir}/bin/ollama", after);
    }

    [Fact]
    public void The_managed_marker_of_the_launchers_ollama_is_copied_for_the_stop_script()
    {
        using var dir = new TempDir();
        var paths = PackagePaths(dir);
        AiChoiceStore.Save(paths, new AiChoice { On = true, Model = "gemma4:12b" });
        Assert.False(File.Exists(dir.Combine("pkg", "config", "bot-chat.txt")));

        dir.Write("home/bot-chat.txt", "# Ollama was installed by the launcher's AI bots.\nmanaged=1\n");
        AiChoiceStore.Save(paths, new AiChoice { On = true, Model = "gemma4:12b" });

        Assert.Contains("managed=1", File.ReadAllLines(dir.Combine("pkg", "config", "bot-chat.txt")));
    }

    [Fact]
    public void Outside_a_package_no_config_folder_is_made()
    {
        using var dir = new TempDir();
        var paths = PackagePaths(dir, package: false);

        AiChoiceStore.Save(paths, new AiChoice { On = true, Model = "gemma4:12b" });

        Assert.False(Directory.Exists(dir.Combine("pkg", "config")));
        Assert.Null(paths.PackageConfigDir);
    }

    [Fact]
    public void The_bridge_program_is_found_in_the_packages_repack_folder()
    {
        using var dir = new TempDir();
        dir.Write("pkg/repack/bot-bridge/bot_bridge_ollama.py", "");
        Directory.CreateDirectory(dir.Combine("pkg", "server"));

        Assert.Equal(dir.Combine("pkg", "repack", "bot-bridge"), BotPaths.FindTools(dir.Combine("pkg", "server")));
        Assert.Equal(dir.Combine("lonely", "bot-bridge"), BotPaths.FindTools(dir.Combine("lonely")));
    }
}
