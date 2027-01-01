using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Tests.Setup;

/// <summary>A login database in memory: the accounts the test sets, changed by the world console's gmlevel command when the test wires it up.</summary>
internal sealed class FakeAccounts : IAuthAccounts
{
    public List<GameAccount> Accounts { get; } = [];
    public string? Fails { get; set; }
    public int Reads { get; private set; }

    public Task<IReadOnlyList<GameAccount>> ListAsync(ServerSettings server, CancellationToken cancel = default)
    {
        Reads++;
        if (Fails is not null)
            throw new InvalidOperationException(Fails);
        return Task.FromResult<IReadOnlyList<GameAccount>>(Accounts.ToList());
    }

    /// <summary>What the world server does with "account set gmlevel NAME LEVEL -1": sets the level of that game account. Null: no answer line.</summary>
    public string? Apply(string command)
    {
        var m = Regex.Match(command, @"^account set gmlevel (\S+) (\d+) -1$");
        if (!m.Success)
            return null;
        var i = Accounts.FindIndex(a => a.Name == m.Groups[1].Value);
        if (i >= 0)
            Accounts[i] = Accounts[i] with { Level = int.Parse(m.Groups[2].Value) };
        return null;
    }
}

public class GmAccountsRulesTests
{
    [Fact]
    public void The_mysql_rows_are_read_and_other_lines_skipped()
    {
        var list = GmAccounts.Parse("alice@local\t1#1\t0\r\nbob@local\t2#1\t3\n\t5\t0\nNULL\tOLDNAME\t1\nnoise\n\n");
        Assert.Equal([
            new GameAccount("alice@local", "1#1", 0),
            new GameAccount("bob@local", "2#1", 3),
            new GameAccount("", "5", 0),
            new GameAccount("", "OLDNAME", 1),
        ], list);
        Assert.False(list[0].IsGameMaster);
        Assert.True(list[1].IsGameMaster);
        Assert.Equal("alice", list[0].Shown);
        Assert.Equal("OLDNAME", list[3].Shown);
    }

    [Fact]
    public void The_bots_are_left_out_by_the_query()
    {
        Assert.Contains("NOT LIKE '%@playerbot-v2.local'", GmAccounts.ListSql);
        Assert.Contains("NOT LIKE 'PBV2\\_%'", GmAccounts.ListSql);
    }

    [Theory]
    [InlineData("alice", true)]
    [InlineData("me@example.org", true)]
    [InlineData("12#1", true)]
    [InlineData(" 3#2 ", true)]
    [InlineData("#1", false)]
    [InlineData("1#1; drop", false)]
    [InlineData("has space", false)]
    public void Names(string name, bool ok) => Assert.Equal(ok, GmAccounts.ValidateName(name) is null);

    [Fact]
    public void A_name_finds_its_game_accounts_by_login_as_typed_full_login_or_own_name()
    {
        GameAccount[] all = [new("alice@local", "1#1", 0), new("alice@local", "1#2", 0), new("me@example.org", "2#1", 3), new("", "OLD", 0)];
        Assert.Equal(["1#1", "1#2"], GmAccounts.Find(all, " Alice ").Select(a => a.Name));
        Assert.Equal(["1#1", "1#2"], GmAccounts.Find(all, "alice@local").Select(a => a.Name));
        Assert.Equal(["1#2"], GmAccounts.Find(all, "1#2").Select(a => a.Name));
        Assert.Equal(["2#1"], GmAccounts.Find(all, "ME@example.org").Select(a => a.Name));
        Assert.Equal(["OLD"], GmAccounts.Find(all, "old").Select(a => a.Name));
        Assert.Empty(GmAccounts.Find(all, "bob"));
    }

    [Fact]
    public void The_command_is_the_servers_own_for_every_realm()
    {
        Assert.Equal("account set gmlevel 1#1 3 -1", GmAccounts.Command("1#1", true));
        Assert.Equal("account set gmlevel 1#1 0 -1", GmAccounts.Command("1#1", false));
    }

    [Fact]
    public void A_conf_login_is_read_with_or_without_quotes()
    {
        Assert.Equal(new MysqlCli.Login("127.0.0.1", "3306", "playerbot", "pw", "auth"), MysqlCli.ParseLogin("\"127.0.0.1;3306;playerbot;pw;auth\""));
        Assert.Equal(new MysqlCli.Login(".", "/run/mysqld/mysqld.sock", "u", "p", "db"), MysqlCli.ParseLogin(".;/run/mysqld/mysqld.sock;u;p;db"));
        Assert.Null(MysqlCli.ParseLogin("short;one"));
        Assert.Null(MysqlCli.ParseLogin(null));
    }
}

public class GmAccountsStepTests
{
    private static (SetupFixture Fixture, FakeAccounts Db, SetupEngine Engine, SetupState State) Make(Action<FakeController>? setup = null, bool apply = true)
    {
        var f = new SetupFixture();
        var db = new FakeAccounts();
        f.ControllerSetup = c =>
        {
            c.Answer = command =>
            {
                if (command.StartsWith("bnetaccount create ", StringComparison.Ordinal))
                {
                    db.Accounts.Add(new GameAccount(command.Split(' ')[2], $"{db.Accounts.Count + 1}#1", 0));
                    return "Account created: " + command.Split(' ')[2];
                }
                return apply ? db.Apply(command) : null;
            };
            setup?.Invoke(c);
        };
        var engine = new SetupEngine(f.Services() with { Accounts = db });
        return (f, db, engine, f.StateWithServer());
    }

    [Fact]
    public async Task The_list_comes_from_the_database_and_a_stopped_database_says_start_first()
    {
        var (f, db, engine, state) = Make();
        using var _ = f;
        db.Accounts.Add(new GameAccount("alice@local", "1#1", 3));
        var ok = await engine.ListAccountsAsync(state);
        Assert.Equal(SetupStatus.Ok, ok.Status);
        Assert.Single(ok.Value!);

        db.Fails = "Can't connect to MySQL server";
        var down = await engine.ListAccountsAsync(state);
        Assert.Equal(SetupStatus.Failed, down.Status);
        Assert.Contains("Can't connect", down.Message);
        Assert.Contains("Start the server first", down.Advice);
        Assert.Empty(f.Controllers);   // the list never needs the world server

        Assert.Equal(SetupStatus.Skipped, (await engine.ListAccountsAsync(new SetupState { SkipServer = true })).Status);
    }

    [Fact]
    public async Task Grant_sends_the_command_for_each_game_account_of_the_login_and_waits_for_the_database()
    {
        var (f, db, engine, state) = Make();
        using var _ = f;
        db.Accounts.AddRange([new("alice@local", "1#1", 0), new("alice@local", "1#2", 3), new("bob@local", "2#1", 0)]);

        var result = await engine.SetGameMasterAsync(state, "alice", true);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.True(result.Value);
        Assert.Contains("is a GM now", result.Message);
        Assert.Contains("next login", result.Message);
        Assert.Equal(["account set gmlevel 1#1 3 -1"], f.Controllers.Single().Sent);   // 1#2 is a GM already
        Assert.All(db.Accounts.Where(a => a.Login == "alice@local"), a => Assert.True(a.IsGameMaster));
        Assert.False(db.Accounts.Single(a => a.Name == "2#1").IsGameMaster);
    }

    [Fact]
    public async Task Remove_by_game_account_name_makes_a_player_again()
    {
        var (f, db, engine, state) = Make();
        using var _ = f;
        db.Accounts.Add(new("me@example.org", "4#1", 3));

        var result = await engine.SetGameMasterAsync(state, "4#1", false);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Contains("player again", result.Message);
        Assert.Equal(["account set gmlevel 4#1 0 -1"], f.Controllers.Single().Sent);
        Assert.Equal(0, db.Accounts.Single().Level);
    }

    [Fact]
    public async Task Nothing_is_sent_for_an_account_already_at_the_level_or_one_that_does_not_exist()
    {
        var (f, db, engine, state) = Make();
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 3));

        var already = await engine.SetGameMasterAsync(state, "alice", true);
        Assert.Equal(SetupStatus.Ok, already.Status);
        Assert.Contains("already", already.Message);

        var missing = await engine.SetGameMasterAsync(state, "bob", true);
        Assert.Equal(SetupStatus.Failed, missing.Status);
        Assert.Contains("no account \"bob\"", missing.Message);

        var bad = await engine.SetGameMasterAsync(state, "x; y", true);
        Assert.Equal(SetupStatus.Failed, bad.Status);
        Assert.Empty(f.Controllers);
    }

    [Fact]
    public async Task A_stopped_world_server_or_database_fails_with_advice()
    {
        var (f, db, engine, state) = Make(c => c.WorldRunning = false);
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 0));
        var stopped = await engine.SetGameMasterAsync(state, "alice", true);
        Assert.Equal(SetupStatus.Failed, stopped.Status);
        Assert.Contains("Start the server", stopped.Advice);
        Assert.Empty(f.Controllers.Single().Sent);

        db.Fails = "Can't connect to MySQL server";
        var down = await engine.SetGameMasterAsync(state, "alice", true);
        Assert.Equal(SetupStatus.Failed, down.Status);
        Assert.Contains("Start the server first", down.Advice);
    }

    [Fact]
    public async Task A_change_the_database_never_shows_is_a_warning_with_the_command_to_type()
    {
        var (f, db, engine, state) = Make(apply: false);
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 0));

        var result = await engine.SetGameMasterAsync(state, "alice", true);

        Assert.Equal(SetupStatus.Warning, result.Status);
        Assert.Contains("account set gmlevel 1#1 3 -1", result.Advice);
    }

    [Fact]
    public async Task A_console_that_cannot_be_reached_tells_the_player_what_to_type()
    {
        var (f, db, engine, state) = Make(c => c.SendFails = new ServerException("The console is a terminal window."));
        using var _ = f;
        db.Accounts.Add(new("alice@local", "1#1", 0));

        var result = await engine.SetGameMasterAsync(state, "alice", true);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Equal("The console is a terminal window.", result.Message);
        Assert.Contains("account set gmlevel 1#1 3 -1", result.Advice);
    }

    [Fact]
    public async Task Create_with_gm_ticked_makes_the_account_and_then_a_gm()
    {
        var (f, db, engine, state) = Make();
        using var _ = f;

        var result = await engine.CreateAccountAsync(state, "alice", "secret1", true);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Equal("alice", result.Value!.LoginName);
        Assert.Contains("is a GM now", result.Message);
        Assert.Equal(["bnetaccount create alice@local secret1"], f.Controllers[0].Sent);
        Assert.Equal(["account set gmlevel 1#1 3 -1"], f.Controllers[1].Sent);
        Assert.True(db.Accounts.Single().IsGameMaster);
        Assert.DoesNotContain("secret1", result.Message + result.Advice);
    }

    [Fact]
    public async Task Create_without_gm_sends_no_gm_command_and_a_failed_gm_part_keeps_the_account_as_a_warning()
    {
        var (f, db, engine, state) = Make();
        using var _ = f;
        var plain = await engine.CreateAccountAsync(state, "alice", "secret1", false);
        Assert.Equal(SetupStatus.Ok, plain.Status);
        Assert.Single(f.Controllers);
        Assert.Equal(0, db.Accounts.Single().Level);

        var (g, db2, engine2, state2) = Make(apply: false);
        using var __ = g;
        var warned = await engine2.CreateAccountAsync(state2, "bob", "secret1", true);
        Assert.Equal(SetupStatus.Warning, warned.Status);
        Assert.Equal("bob", warned.Value!.LoginName);
        Assert.Equal("bob", state2.AccountEmail);
        Assert.Contains("account set gmlevel 1#1 3 -1", warned.Advice);
        Assert.Single(db2.Accounts);
    }

    [Fact]
    public async Task The_real_reader_runs_mysql_with_the_world_confs_login_database()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var f = new SetupFixture();
        f.MakeServer();
        File.WriteAllText(Path.Combine(f.ServerDir, "worldserver.conf"), "[worldserver]\nLoginDatabaseInfo = \"127.0.0.1;3306;playerbot;pw;forever_auth\"\n");
        var seen = Path.Combine(f.ServerDir, "seen");
        var mysql = Path.Combine(f.ServerDir, "mysql");
        File.WriteAllText(mysql, $"#!/bin/sh\necho \"ARGS:$*\" > '{seen}'\nprintf 'alice@local\\t1#1\\t3\\n'\n");
        SetupFixture.MakeExecutable(mysql);
        var server = new ServerSettings { ServerDir = f.ServerDir };

        var list = await new MysqlAuthAccounts(_ => mysql).ListAsync(server);

        Assert.Equal([new GameAccount("alice@local", "1#1", 3)], list);
        Assert.Matches(@"ARGS:--defaults-file=\S+ -h 127.0.0.1 -P 3306 -u playerbot -N -B forever_auth -e SELECT", File.ReadAllText(seen));
        Assert.DoesNotContain(" pw", File.ReadAllText(seen));

        File.WriteAllText(mysql, "#!/bin/sh\necho 'ERROR 2003: Can not connect' >&2\nexit 1\n");
        var down = await Assert.ThrowsAsync<InvalidOperationException>(() => new MysqlAuthAccounts(_ => mysql).ListAsync(server));
        Assert.Contains("Can not connect", down.Message);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => new MysqlAuthAccounts(_ => Path.Combine(f.ServerDir, "nope")).ListAsync(server));
        Assert.Contains("was not found", missing.Message);
    }
}
