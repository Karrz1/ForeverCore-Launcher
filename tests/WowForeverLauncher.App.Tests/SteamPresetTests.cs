using WowForeverLauncher.App.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Tests;

/// <summary>The "Proton (Steam)" launch preset: which Proton it runs and in which prefix (Steam Deck players, 30 Nov 2026).</summary>
public sealed class SteamPresetTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("steampreset").FullName;

    public void Dispose() => Directory.Delete(_home, true);

    private string Steam => Path.Combine(_home, ".local", "share", "Steam");

    private static void Proton(string library, string name)
    {
        var dir = Directory.CreateDirectory(Path.Combine(library, "steamapps", "common", name)).FullName;
        File.WriteAllText(Path.Combine(dir, "proton"), "#!/usr/bin/env python3\n");
    }

    private static string Prefix(string library, string id)
        => Directory.CreateDirectory(Path.Combine(library, "steamapps", "compatdata", id, "pfx", "drive_c")).Parent!.FullName;

    [Theory]
    [InlineData("Proton 10.0", "Proton 9.0")]
    [InlineData("Proton 10.0", "Proton Hotfix")]
    [InlineData("Proton 10.0", "Proton - Experimental")]
    [InlineData("Proton - Experimental", "Proton 11.0 (Beta)")]
    [InlineData("Proton 11.0 (Beta)", "Proton Hotfix")]
    [InlineData("Proton 9.0", "Proton 8.0")]
    [InlineData("Proton 7.0", "Proton 6.3")]
    [InlineData("Proton 6.3", "Proton 6.1")]
    public void A_release_ranks_by_its_number_before_experimental_then_betas_then_the_rest(string better, string worse)
        => Assert.True(RunnerPreset.ProtonRank(better).CompareTo(RunnerPreset.ProtonRank(worse)) > 0, $"{better} before {worse}");

    [Fact]
    public void The_newest_release_of_any_library_runs_in_a_prefix_of_its_own()
    {
        var card = Path.Combine(_home, "run", "media", "mmcblk0p1");
        Directory.CreateDirectory(Path.Combine(Steam, "steamapps"));
        File.WriteAllText(Path.Combine(Steam, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
            	"0"
            	{
            		"path"		"{{Steam.Replace(@"\", @"\\", StringComparison.Ordinal)}}"
            	}
            	"1"
            	{
            		"path"		"{{card.Replace(@"\", @"\\", StringComparison.Ordinal)}}"
            		"label"		""
            	}
            }
            """);
        Proton(Steam, "Proton 9.0");
        Proton(Steam, "Proton Hotfix");
        Proton(Steam, "Proton - Experimental");
        Proton(card, "Proton 10.0");
        Directory.CreateDirectory(Path.Combine(Steam, "steamapps", "common", "Proton 12.0"));   // no proton script: not installed
        var otherGame = Prefix(Steam, "1234");
        var cardGame = Prefix(card, "5678");
        File.WriteAllText(Path.Combine(otherGame, "user.reg"), "");   // the prefix 0.1.40 took: the last one Wine wrote to

        var preset = RunnerPreset.Steam(_home);

        Assert.Equal($"\"{Path.Combine(card, "steamapps", "common", "Proton 10.0")}/proton\" run {{exe}} {{args}}", preset.Command);
        Assert.Equal(Path.Combine(Steam, "steamapps", "compatdata", "forever"), preset.Environment["STEAM_COMPAT_DATA_PATH"]);
        Assert.Equal(Steam, preset.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"]);
        var roots = preset.DriveRoots().ToList();
        Assert.Contains(Path.Combine(otherGame, "drive_c"), roots);   // the game folder is still searched there
        Assert.Contains(Path.Combine(cardGame, "drive_c"), roots);
    }

    private void GeProton(string name, bool installed = true)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Steam, "compatibilitytools.d", name)).FullName;
        if (installed)
            File.WriteAllText(Path.Combine(dir, "proton"), "#!/usr/bin/env python3\n");
    }

    [Theory]
    [InlineData("GE-Proton11-12", "GE-Proton11-2")]
    [InlineData("GE-Proton11-1", "GE-Proton10-34")]
    [InlineData("GE-Proton10-4", "GE-Proton9-27")]
    public void GE_Proton_ranks_by_its_numbers(string better, string worse)
        => Assert.True(RunnerPreset.GeRank(better).CompareTo(RunnerPreset.GeRank(worse)) > 0, $"{better} before {worse}");

    // a player, 3 Dec 2026: GE-Proton 11-12 installed with ProtonUp-Qt was not in the list, only Valve's Protons
    [Fact]
    public void The_newest_installed_GE_Proton_is_offered_with_the_same_prefix_as_Steam_Proton()
    {
        GeProton("GE-Proton10-34");
        GeProton("GE-Proton11-12");
        GeProton("GE-Proton11-2");
        GeProton("GE-Proton12-1", installed: false);   // a folder without its proton script is not installed
        Proton(Steam, "Proton 11.0");

        var ge = RunnerPreset.GeProton(_home);

        Assert.NotNull(ge);
        Assert.Equal($"\"{Path.Combine(Steam, "compatibilitytools.d", "GE-Proton11-12")}/proton\" run {{exe}} {{args}}", ge.Command);
        Assert.Contains("GE-Proton11-12", ge.Name, StringComparison.Ordinal);
        var steam = RunnerPreset.Steam(_home);
        Assert.Equal(steam.Environment, ge.Environment);
        Assert.Equal(Path.Combine(Steam, "steamapps", "compatdata", "forever"), ge.Environment["STEAM_COMPAT_DATA_PATH"]);
    }

    // players, Steam Deck, 3-4 Dec 2026: the Proton presets' prefix does not exist before the first start, so their check is a
    // warning; counting only a clean check as ready left a fresh Deck with no command, and PLAY ran Wow.exe itself
    [Fact]
    public void A_command_whose_program_was_found_is_ready_even_with_a_warning()
    {
        static SetupResult<LaunchCheck> Check(SetupStatus status, string? program) => new(status, "", null, new LaunchCheck(["proton"], program));
        Assert.True(RunnerPreset.IsReady(Check(SetupStatus.Ok, "/steam/proton")));
        Assert.True(RunnerPreset.IsReady(Check(SetupStatus.Warning, "/steam/proton")));
        Assert.False(RunnerPreset.IsReady(Check(SetupStatus.Failed, null)));
        Assert.False(RunnerPreset.IsReady(Check(SetupStatus.Warning, null)));
        Assert.False(RunnerPreset.IsReady(null));
    }

    [Fact]
    public void Without_GE_Proton_there_is_no_GE_preset() => Assert.Null(RunnerPreset.GeProton(_home));

    [Fact]
    public void Its_own_prefix_is_searched_once()
    {
        var own = Prefix(Steam, "forever");
        var roots = RunnerPreset.Steam(_home).DriveRoots().ToList();
        Assert.Equal([Path.Combine(own, "drive_c")], roots);
    }

    [Fact]
    public void Without_steam_it_names_experimental_and_its_own_prefix()
    {
        var preset = RunnerPreset.Steam(_home);
        Assert.Contains(Path.Combine(Steam, "steamapps", "common", "Proton - Experimental"), preset.Command);
        Assert.Equal(Path.Combine(Steam, "steamapps", "compatdata", "forever"), preset.Environment["STEAM_COMPAT_DATA_PATH"]);
        Assert.Empty(preset.DriveRoots());
    }

    /// <summary>A Steam Linux Runtime in <paramref name="library"/>: its folder with the entry point, and the appmanifest that names the folder.</summary>
    private static string Runtime(string library, string folder, string? appId = null)
    {
        var dir = Directory.CreateDirectory(Path.Combine(library, "steamapps", "common", folder)).FullName;
        File.WriteAllText(Path.Combine(dir, "_v2-entry-point"), "#!/bin/sh\n");
        if (appId is not null)
            File.WriteAllText(Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf"), $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{appId}\"\n\t\"installdir\"\t\t\"{folder}\"\n}}\n");
        return Path.Combine(dir, "_v2-entry-point");
    }

    [Fact]
    public void Proton_runs_inside_the_runtime_its_toolmanifest_names_with_the_game_folder_handed_in()
    {
        Proton(Steam, "Proton 10.0");
        var proton = Path.Combine(Steam, "steamapps", "common", "Proton 10.0");
        File.WriteAllText(Path.Combine(proton, "toolmanifest.vdf"), "\"manifest\"\n{\n  \"version\" \"2\"\n  \"commandline\" \"/proton %verb%\"\n  \"require_tool_appid\" \"1628350\"\n}\n");
        Runtime(Steam, "SteamLinuxRuntime_4");                       // installed, but not the one this Proton asks for
        var sniper = Runtime(Steam, "SteamLinuxRuntime_sniper", "1628350");

        var preset = RunnerPreset.Steam(_home);

        Assert.Equal($"\"{sniper}\" --verb=waitforexitandrun -- \"{proton}/proton\" waitforexitandrun {{exe}} {{args}}", preset.Command);
        Assert.Equal("{gameDir}", preset.Environment["STEAM_COMPAT_INSTALL_PATH"]);
        Assert.Equal("{gameDir}", preset.Environment["STEAM_COMPAT_MOUNTS"]);
        Assert.Equal(Steam, preset.Environment["STEAM_COMPAT_LIBRARY_PATHS"]);
        Assert.Equal(proton, preset.Environment["STEAM_COMPAT_TOOL_PATHS"]);
        Assert.Equal("1", preset.Environment["WINE_SIMULATE_WRITECOPY"]);
        Assert.Equal("", preset.Environment["LD_PRELOAD"]);
        Assert.Equal(Path.Combine(Steam, "steamapps", "compatdata", "forever"), preset.Environment["STEAM_COMPAT_DATA_PATH"]);
        // what the start-game window saves and reads back is the same preset
        Assert.Equal(preset.Environment.OrderBy(kv => kv.Key).ToList(), RunnerPreset.ParseEnvironment(RunnerPreset.FormatEnvironment(preset.Environment)).OrderBy(kv => kv.Key).ToList());
    }

    [Fact]
    public void Without_a_manifest_the_newest_known_runtime_of_any_library_is_taken_and_without_one_it_is_proton_run()
    {
        Proton(Steam, "Proton 9.0");
        var proton = Path.Combine(Steam, "steamapps", "common", "Proton 9.0");
        Assert.Equal($"\"{proton}/proton\" run {{exe}} {{args}}", RunnerPreset.Steam(_home).Command);
        Assert.DoesNotContain("LD_PRELOAD", RunnerPreset.Steam(_home).Environment.Keys);

        var card = Path.Combine(_home, "card");
        var sniper = Runtime(card, "SteamLinuxRuntime_sniper");
        Assert.Equal(sniper, RunnerPreset.SteamRuntime([Steam, card], proton));
        var four = Runtime(card, "SteamLinuxRuntime_4");
        Assert.Equal(four, RunnerPreset.SteamRuntime([Steam, card], proton));
        Assert.Null(RunnerPreset.SteamRuntime([Steam], proton));
    }

    [Fact]
    public void An_untouched_old_steam_preset_moves_to_the_runtime_and_anything_changed_by_hand_stays()
    {
        var own = Path.Combine(Steam, "steamapps", "compatdata", "forever");
        Proton(Steam, "Proton 10.0");
        var proton = Path.Combine(Steam, "steamapps", "common", "Proton 10.0");
        var old = $"\"{proton}/proton\" run {{exe}} {{args}}";
        Dictionary<string, string> OldEnv() => new() { ["STEAM_COMPAT_DATA_PATH"] = own, ["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = Steam, ["PROTON_LOG"] = "0" };

        // no runtime installed: the old command is today's too, nothing to change
        var settings = new WowForeverLauncher.Core.Settings.LauncherSettings { LaunchCommand = old, LaunchEnvironment = OldEnv() };
        Assert.True(RunnerPreset.IsOldSteamPreset(old, settings.LaunchEnvironment, _home));
        Assert.False(RunnerPreset.UpgradeOldSteam(settings, _home));

        var runtime = Runtime(Steam, "SteamLinuxRuntime_4");
        Assert.True(RunnerPreset.UpgradeOldSteam(settings, _home));
        Assert.StartsWith($"\"{runtime}\" --verb=waitforexitandrun", settings.LaunchCommand);
        Assert.Equal("1", settings.LaunchEnvironment["WINE_SIMULATE_WRITECOPY"]);
        Assert.False(RunnerPreset.UpgradeOldSteam(settings, _home));   // once

        // changed by hand: another prefix, an extra variable, another command
        Assert.False(RunnerPreset.IsOldSteamPreset(old, new Dictionary<string, string>(OldEnv()) { ["STEAM_COMPAT_DATA_PATH"] = Path.Combine(Steam, "x") }, _home));
        Assert.False(RunnerPreset.IsOldSteamPreset(old, new Dictionary<string, string>(OldEnv()) { ["DXVK_HUD"] = "1" }, _home));
        Assert.False(RunnerPreset.IsOldSteamPreset($"gamemoderun {old}", OldEnv(), _home));
        Assert.False(RunnerPreset.IsOldSteamPreset("wine {exe} {args}", OldEnv(), _home));
    }

    [Fact]
    public void A_library_listed_twice_or_unreadable_is_taken_once()
    {
        Directory.CreateDirectory(Path.Combine(Steam, "steamapps"));
        Assert.Equal([Steam], RunnerPreset.SteamLibraries(Steam));
        File.WriteAllText(Path.Combine(Steam, "steamapps", "libraryfolders.vdf"),
            $"\"path\" \"{Steam.Replace(@"\", @"\\", StringComparison.Ordinal)}\"\n\t\t\"path\"\t\t\"/mnt/games\"\n\"path\" \"/mnt/games/\"\n");
        Assert.Equal([Steam, "/mnt/games"], RunnerPreset.SteamLibraries(Steam));
    }

    [Fact]
    public void GE_Proton_stays_GE_Proton_and_runs_without_the_runtime_keys()
    {
        Proton(Steam, "Proton 10.0");
        Runtime(Steam, "SteamLinuxRuntime_4");
        GeProton("GE-Proton10-34");
        var own = Path.Combine(Steam, "steamapps", "compatdata", "forever");
        var ge = RunnerPreset.GeProton(_home)!;

        // the plain prefix keys only: the Steam Linux Runtime keys belong to the runtime command of the Steam preset
        Assert.Equal(["PROTON_LOG", "STEAM_COMPAT_CLIENT_INSTALL_PATH", "STEAM_COMPAT_DATA_PATH"], ge.Environment.Keys.Order(StringComparer.Ordinal).ToList());
        Assert.Equal(own, ge.Environment["STEAM_COMPAT_DATA_PATH"]);

        // a player on GE-Proton is never moved to the Steam preset at start
        var settings = new WowForeverLauncher.Core.Settings.LauncherSettings { LaunchCommand = ge.Command, LaunchEnvironment = new Dictionary<string, string>(ge.Environment) };
        Assert.False(RunnerPreset.IsOldSteamPreset(ge.Command, settings.LaunchEnvironment, _home));
        Assert.False(RunnerPreset.UpgradeOldSteam(settings, _home));
        Assert.Equal(ge.Command, settings.LaunchCommand);
    }
}
