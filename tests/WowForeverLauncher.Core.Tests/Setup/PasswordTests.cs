using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Tests.Setup;

public class PasswordRulesTests
{
    [Fact]
    public void The_host_and_chat_commands_are_the_servers_own()
    {
        Assert.Equal("bnetaccount set password alice@local secret2 secret2", AccountCommand.SetPasswordCommand("alice@local", "secret2"));
        Assert.Equal(".bnetaccount password secret1 secret2 secret2", AccountCommand.ChatPasswordCommand("secret1", "secret2"));
    }

    [Fact]
    public void The_servers_answers_are_read_and_noise_is_ignored()
    {
        Assert.Null(AccountCommand.JudgePassword(["", "Player Bob logged in", "Account created: x@local"]));
        Assert.Equal(AccountCommand.PasswordVerdict.Changed, AccountCommand.JudgePassword(["noise", "The password was changed"])!.Value.Verdict);
        Assert.Equal(AccountCommand.PasswordVerdict.Refused, AccountCommand.JudgePassword(["Account BOB@LOCAL does not exist"])!.Value.Verdict);
        Assert.Equal(AccountCommand.PasswordVerdict.Refused,
            AccountCommand.JudgePassword(["Your password can't be longer than 16 characters (client limit), password not changed!"])!.Value.Verdict);
        Assert.Equal(AccountCommand.PasswordVerdict.Refused, AccountCommand.JudgePassword(["Password not changed (unknown error)!"])!.Value.Verdict);
        Assert.Contains("no such account", AccountCommand.ExplainPassword("Account BOB@LOCAL does not exist"));
        Assert.Contains("too long", AccountCommand.ExplainPassword("password can't be longer than 16 characters"));
        Assert.StartsWith("The server refused:", AccountCommand.ExplainPassword("Password not changed (unknown error)!"));
    }
}

public class PasswordStepTests
{
    private const string New = "secret2";

    private static (SetupFixture Fixture, FakeAccounts Db, SetupEngine Engine, SetupState State) Make(Func<string, string?> answer)
    {
        var f = new SetupFixture();
        var db = new FakeAccounts();
        f.ControllerSetup = c => c.Answer = answer;
        var engine = new SetupEngine(f.Services() with { Accounts = db });
        return (f, db, engine, f.StateWithServer());
    }

    [Fact]
    public async Task The_host_sets_a_new_password_through_the_world_console()
    {
        var (f, db, engine, state) = Make(_ => "The password was changed");
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 0));

        var result = await engine.SetPasswordAsync(state, "alice", New);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Contains("\"alice\" is changed", result.Message);
        var controller = Assert.Single(f.Controllers);
        Assert.Equal(["bnetaccount set password alice@local secret2 secret2"], controller.Sent);
        Assert.DoesNotContain(New, result.Message + result.Advice);
    }

    [Fact]
    public async Task A_name_the_database_does_not_have_fails_before_anything_is_sent()
    {
        var (f, db, engine, state) = Make(_ => "The password was changed");
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 0));

        var result = await engine.SetPasswordAsync(state, "bob", New);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("no account \"bob\"", result.Message);
        Assert.Empty(f.Controllers);
    }

    [Fact]
    public async Task A_database_that_cannot_be_read_still_lets_the_server_answer()
    {
        var (f, db, engine, state) = Make(_ => "Account BOB@LOCAL does not exist");
        using var _ = f;
        db.Fails = "Can't connect to MySQL server";

        var result = await engine.SetPasswordAsync(state, "bob", New);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("no such account", result.Message);
        Assert.Equal(["bnetaccount set password bob@local secret2 secret2"], f.Controllers.Single().Sent);
    }

    [Fact]
    public async Task A_silent_server_is_a_warning_with_the_command_to_type_without_the_password()
    {
        var (f, db, engine, state) = Make(_ => null);
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 0));

        var result = await engine.SetPasswordAsync(state, "alice", New);

        Assert.Equal(SetupStatus.Warning, result.Status);
        Assert.Contains("bnetaccount set password alice@local <new password>", result.Advice);
        Assert.DoesNotContain(New, result.Message + result.Advice);
    }

    [Fact]
    public async Task Bad_input_and_a_stopped_server_send_nothing()
    {
        var (f, db, engine, state) = Make(_ => "The password was changed");
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 0));
        Assert.Equal(SetupStatus.Failed, (await engine.SetPasswordAsync(state, "x y", New)).Status);
        Assert.Equal(SetupStatus.Failed, (await engine.SetPasswordAsync(state, "alice", "bad pass")).Status);
        Assert.Equal(SetupStatus.Failed, (await engine.SetPasswordAsync(state, "alice", "short")).Status);
        Assert.Empty(f.Controllers);
        Assert.Equal(SetupStatus.Skipped, (await engine.SetPasswordAsync(new SetupState { SkipServer = true }, "alice", New)).Status);

        var (g, db2, engine2, state2) = Make(_ => "The password was changed");
        using var __ = g;
        db2.Accounts.Add(new("alice@local", "1#1", 0));
        g.ControllerSetup = c => c.WorldRunning = false;
        var stopped = await engine2.SetPasswordAsync(state2, "alice", New);
        Assert.Equal(SetupStatus.Failed, stopped.Status);
        Assert.Contains("Start the server", stopped.Advice);
        Assert.Empty(g.Controllers.Single().Sent);
    }
}
