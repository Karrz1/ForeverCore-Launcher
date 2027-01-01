using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Client;

namespace WowForeverLauncher.Core.Tests.Setup;

public class LaunchStepTests
{
    private static readonly Dictionary<string, string> NoEnv = [];

    /// <summary>A script that would leave a marker file if it ever ran: a dry run must not.</summary>
    private static string Runner(SetupFixture f, string name = "runner")
    {
        var bin = f.Dir.Combine("bin");
        Directory.CreateDirectory(bin);
        var path = Path.Combine(bin, name);
        File.WriteAllText(path, $"#!/bin/sh\ntouch \"{f.Dir.Combine("RAN")}\"\n");
        SetupFixture.MakeExecutable(path);
        return path;
    }

    private static GameFolder Game(SetupFixture f)
    {
        var dir = ClientFixture.MakeClient(f.Dir.Combine("wow"), ("wowf", "1.60.1.70888", ""));
        return ClientBuildInfo.GameDirIn(dir, f.Catalog)!;
    }

    [Fact]
    public void A_program_on_path_with_known_placeholders_is_fine_and_is_never_run()
    {
        using var f = new SetupFixture();
        var runner = Runner(f);
        var game = Game(f);

        var result = f.Engine().CheckCommand("runner {exe} {args}", NoEnv, game);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Equal(runner, result.Value!.Program);
        Assert.Equal([ "runner", game.ExePath, "-config", "ForeverLauncher.wtf" ], result.Value.CommandLine);
        Assert.False(File.Exists(f.Dir.Combine("RAN")));
    }

    [Fact]
    public void An_absolute_path_works_and_a_missing_one_is_refused_with_advice()
    {
        using var f = new SetupFixture();
        var runner = Runner(f);
        var engine = f.Engine();

        Assert.Equal(SetupStatus.Ok, engine.CheckCommand($"\"{runner}\" {{exe}}", NoEnv).Status);

        var missing = engine.CheckCommand($"{f.Dir.Combine("nothing-here")} {{exe}}", NoEnv);
        Assert.Equal(SetupStatus.Failed, missing.Status);
        Assert.Contains("Check the path", missing.Advice);

        var notOnPath = engine.CheckCommand("not-installed-anywhere {exe}", NoEnv);
        Assert.Equal(SetupStatus.Failed, notOnPath.Status);
        Assert.Contains("PATH", notOnPath.Advice);
    }

    [Fact]
    public void A_file_that_may_not_run_is_not_a_program()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var f = new SetupFixture();
        var bin = f.Dir.Combine("bin");
        Directory.CreateDirectory(bin);
        var path = Path.Combine(bin, "plain");
        File.WriteAllText(path, "text");
        SetupFixture.MakeExecutable(path, runnable: false);

        Assert.Equal(SetupStatus.Failed, f.Engine().CheckCommand("plain {exe}", NoEnv).Status);
    }

    [Fact]
    public void Unknown_placeholders_are_named_in_the_message()
    {
        using var f = new SetupFixture();
        Runner(f);
        var result = f.Engine().CheckCommand("runner {exe} {prefix}", new Dictionary<string, string> { ["A"] = "{other}" });
        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("{prefix}", result.Message);
        Assert.Contains("{other}", result.Message);
        Assert.Contains("{gameDir}", result.Advice);
    }

    [Fact]
    public void An_unclosed_quote_and_a_bad_variable_name_fail()
    {
        using var f = new SetupFixture();
        Runner(f);
        var engine = f.Engine();
        Assert.Contains("unclosed quote", engine.CheckCommand("runner \"{exe}", NoEnv).Message);
        var bad = engine.CheckCommand("runner {exe}", new Dictionary<string, string> { ["1BAD"] = "x" });
        Assert.Equal(SetupStatus.Failed, bad.Status);
        Assert.Contains("1BAD", bad.Message);
    }

    [Fact]
    public void An_empty_command_runs_the_game_program_itself_and_warns_off_windows()
    {
        using var f = new SetupFixture();
        var game = Game(f);
        var result = f.Engine().CheckCommand("", NoEnv, game);
        Assert.Equal(game.ExePath, result.Value!.CommandLine[0]);
        Assert.Equal(OperatingSystem.IsWindows() ? SetupStatus.Ok : SetupStatus.Warning, result.Status);
        Assert.True(result.CanContinue);
    }

    [Fact]
    public void Warnings_name_a_missing_game_placeholder_and_a_missing_environment_folder()
    {
        using var f = new SetupFixture();
        Runner(f);
        var env = new Dictionary<string, string> { ["PREFIX_DIR"] = f.Dir.Combine("no-such-folder"), ["MODE"] = "fast" };

        var result = f.Engine().CheckCommand("runner something", env);

        Assert.Equal(SetupStatus.Warning, result.Status);
        Assert.Contains("never names the game program", result.Advice);
        Assert.Contains("PREFIX_DIR points at", result.Advice);
        Assert.DoesNotContain("MODE", result.Advice);
    }

    [Fact]
    public void A_list_of_folders_is_checked_folder_by_folder()
    {
        using var f = new SetupFixture();
        Runner(f);
        var there = f.Dir.Combine("bin");
        var env = new Dictionary<string, string> { ["STEAM_COMPAT_LIBRARY_PATHS"] = there + Path.PathSeparator + there };
        Assert.Equal(SetupStatus.Ok, f.Engine().CheckCommand("runner {exe}", env).Status);

        env["STEAM_COMPAT_LIBRARY_PATHS"] = there + Path.PathSeparator + f.Dir.Combine("sd-card");
        var result = f.Engine().CheckCommand("runner {exe}", env);
        Assert.Equal(SetupStatus.Warning, result.Status);
        Assert.Contains($"STEAM_COMPAT_LIBRARY_PATHS points at {f.Dir.Combine("sd-card")},", result.Advice);
    }

    [Fact]
    public void Choosing_the_command_records_the_result_in_the_state()
    {
        using var f = new SetupFixture();
        Runner(f);
        var state = new SetupState { LaunchCommand = "runner {exe}", Game = Game(f) };
        var result = f.Engine().ChooseLaunchCommand(state);
        Assert.Same(result, state.Results[SetupStep.Launch]);
    }
}

public class ServerStepTests
{
    [Fact]
    public void A_complete_folder_is_found_with_its_ports()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();

        var result = f.Engine().ConfigureServer(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Empty(result.Value!.Missing);
        Assert.Equal(1119, result.Value.Ports.Login);
        Assert.Equal(8085, result.Value.Ports.World);
        Assert.False(result.Value.ConfFolder);
        Assert.Contains("1119", result.Message);
        Assert.True(state.ServerWanted);
    }

    [Fact]
    public void Missing_pieces_are_all_listed()
    {
        using var f = new SetupFixture();
        f.MakeServer();
        File.Delete(Path.Combine(f.ServerDir, "worldserver" + SetupFixture.Exe));
        File.Delete(Path.Combine(f.ServerDir, "bnetserver.conf"));
        var state = new SetupState { Server = new() { ServerDir = f.ServerDir } };

        var result = f.Engine().ConfigureServer(state);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Equal(["worldserver" + SetupFixture.Exe, "bnetserver.conf"], result.Value!.Missing.Order(StringComparer.Ordinal).Reverse());
        Assert.False(result.Value.WorldBinary);
        Assert.True(result.Value.LoginBinary);
        Assert.Contains("bnetserver.conf", result.Advice);
        Assert.Contains("worldserver", result.Message);
    }

    [Fact]
    public void Programs_in_a_bin_folder_are_pointed_out()
    {
        using var f = new SetupFixture();
        var bin = Path.Combine(f.ServerDir, "bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "worldserver" + SetupFixture.Exe), "x");
        var state = new SetupState { Server = new() { ServerDir = f.ServerDir } };

        var result = f.Engine().ConfigureServer(state);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains(bin, result.Advice);
    }

    [Fact]
    public void A_folder_that_does_not_exist_or_is_not_chosen_fails_with_a_message()
    {
        using var f = new SetupFixture();
        var engine = f.Engine();
        var none = engine.ConfigureServer(new SetupState());
        Assert.Equal(SetupStatus.Failed, none.Status);
        Assert.Contains("Choose the server folder", none.Message);

        var gone = engine.ConfigureServer(new SetupState { Server = new() { ServerDir = f.Dir.Combine("gone") } });
        Assert.Equal(SetupStatus.Failed, gone.Status);
        Assert.Contains("does not exist", gone.Message);
    }

    [Fact]
    public void A_program_that_may_not_run_gets_a_chmod_hint()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var f = new SetupFixture();
        f.MakeServer(runnable: false);
        var result = f.Engine().ConfigureServer(new SetupState { Server = new() { ServerDir = f.ServerDir } });
        Assert.Equal(SetupStatus.Warning, result.Status);
        Assert.Contains("chmod +x", result.Advice);
    }

    [Fact]
    public void Skipping_the_server_is_not_an_error_even_when_a_folder_is_set()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        state.SkipServer = true;
        var result = f.Engine().ConfigureServer(state);
        Assert.Equal(SetupStatus.Skipped, result.Status);
        Assert.True(result.CanContinue);
        Assert.False(state.ServerWanted);
    }
}
