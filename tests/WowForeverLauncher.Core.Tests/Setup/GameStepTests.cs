using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Client;

namespace WowForeverLauncher.Core.Tests.Setup;

public class GameStepTests
{
    [Fact]
    public async Task A_client_battle_net_recorded_is_found_and_remembered_in_the_state()
    {
        using var probe = new TempDir();
        var client = ClientFixture.MakeClient(probe.Combine("wow"), ("wowf", "1.60.1.70888", ""));
        using var f = new SetupFixture(new FakeLocator([client]));
        var state = new SetupState();

        var result = await f.Engine().FindGameAsync(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Equal(Path.Combine(client, "_forever_"), state.GameDir);
        Assert.Equal("Wow.exe", state.Game!.Exe);
        Assert.False(state.GamePicked);
        Assert.Contains("70888", result.Message);
    }

    [Fact]
    public async Task A_folder_search_finds_a_client_nothing_recorded()
    {
        using var probe = new TempDir();
        var root = probe.Combine("games");
        var client = ClientFixture.MakeClient(Path.Combine(root, "World of Warcraft"), ("wowf", "1.60.1.70862", ""));
        using var f = new SetupFixture(new FakeLocator(roots: [new SearchRoot(root, 3)]));
        var state = new SetupState();

        var result = await f.Engine().FindGameAsync(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Equal(Path.Combine(client, "_forever_"), state.GameDir);
    }

    [Fact]
    public async Task Two_equally_good_clients_ask_the_player_to_choose_and_change_nothing()
    {
        using var probe = new TempDir();
        var a = ClientFixture.MakeClient(probe.Combine("a"), ("wowf", "1.60.1.70888", ""));
        var b = ClientFixture.MakeClient(probe.Combine("b"), ("wowf", "1.60.1.70888", ""));
        using var f = new SetupFixture(new FakeLocator([a, b]));
        var state = new SetupState();

        var result = await f.Engine().FindGameAsync(state);

        Assert.Equal(SetupStatus.NeedsChoice, result.Status);
        Assert.Equal([a, b], result.Value!.Candidates.Order());
        Assert.Equal("", state.GameDir);

        var chosen = f.Engine().CheckGameFolder(state, b);
        Assert.Equal(SetupStatus.Ok, chosen.Status);
        Assert.True(state.GamePicked);
        Assert.Equal(Path.Combine(b, "_forever_"), state.GameDir);
    }

    [Fact]
    public async Task Nothing_found_says_what_to_install()
    {
        using var f = new SetupFixture();
        var result = await f.Engine().FindGameAsync(new SetupState());
        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.False(result.CanContinue);
        Assert.Contains("Battle.net", result.Advice);
    }

    [Fact]
    public void A_folder_without_a_game_is_refused()
    {
        using var f = new SetupFixture();
        Directory.CreateDirectory(f.Dir.Combine("empty"));
        var state = new SetupState();
        var result = f.Engine().CheckGameFolder(state, f.Dir.Combine("empty"));
        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Equal("", state.GameDir);
    }

    [Fact]
    public void A_build_the_server_does_not_know_needs_a_yes_and_is_then_used_as_picked()
    {
        using var f = new SetupFixture();
        var old = ClientFixture.MakeClient(f.Dir.Combine("old"), ("wowf", "1.60.1.60000", ""));
        var state = new SetupState();
        var engine = f.Engine();

        var asked = engine.CheckGameFolder(state, old);

        Assert.Equal(SetupStatus.NeedsConfirmation, asked.Status);
        Assert.Equal(-1, asked.Value!.UntestedBuild);
        Assert.Contains("Use this folder anyway?", asked.Value.Question);
        Assert.Equal("", state.GameDir);

        var accepted = engine.AcceptGameFolder(state, asked.Value.Game!);
        Assert.Equal(SetupStatus.Warning, accepted.Status);
        Assert.True(accepted.CanContinue);
        Assert.Equal(Path.Combine(old, "_forever_"), state.GameDir);
        Assert.True(state.GamePicked);
    }

    [Fact]
    public void A_newer_build_is_offered_as_untested_and_allowing_it_makes_it_accepted()
    {
        using var f = new SetupFixture();
        var newer = ClientFixture.MakeClient(f.Dir.Combine("new"), ("wowf", "1.60.1.70950", ""));
        var state = new SetupState();
        var engine = f.Engine();

        var asked = engine.CheckGameFolder(state, newer);

        Assert.Equal(SetupStatus.NeedsConfirmation, asked.Status);
        Assert.Equal(70950, asked.Value!.UntestedBuild);
        Assert.Contains("AT YOUR OWN RISK", asked.Value.Question);
        Assert.Equal("", state.GameDir);

        var allowed = engine.AllowUntested(state, asked.Value.Game!, 70950);

        Assert.Equal(SetupStatus.Ok, allowed.Status);
        Assert.Equal(Path.Combine(newer, "_forever_"), state.GameDir);
        Assert.Contains(f.Catalog.Untested, u => u.Build == 70950);
        Assert.True(File.Exists(Path.Combine(f.Config, "untested-builds.txt")));
    }

    [Fact]
    public void Allowing_a_build_that_is_not_a_candidate_fails_without_changing_anything()
    {
        using var f = new SetupFixture();
        var old = ClientFixture.MakeClient(f.Dir.Combine("old"), ("wowf", "1.60.1.60000", ""));
        var engine = f.Engine();
        var game = engine.CheckGameFolder(new SetupState(), old).Value!.Game!;

        var result = engine.AllowUntested(new SetupState(), game, 60000);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Empty(f.Catalog.Untested);
    }

    [Fact]
    public async Task The_folder_already_in_the_state_is_judged_instead_of_searching()
    {
        using var probe = new TempDir();
        var client = ClientFixture.MakeClient(probe.Combine("wow"), ("wowf", "1.60.1.70888", ""));
        using var f = new SetupFixture(); // its locator knows nothing: only the state's folder can succeed
        var state = new SetupState { GameDir = client };

        var result = await f.Engine().FindGameAsync(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Equal(Path.Combine(client, "_forever_"), state.GameDir);
    }
}
