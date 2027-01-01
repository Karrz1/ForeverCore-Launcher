using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Server;

namespace WowForeverLauncher.Core.Tests.Setup;

public class AccountRulesTests
{
    [Theory]
    [InlineData("alice", true)]
    [InlineData("a@b.c", true)]
    [InlineData("al", false)]
    [InlineData("has space", false)]
    [InlineData("semi;colon", false)]
    public void Names(string name, bool ok) => Assert.Equal(ok, AccountCommand.ValidateName(name) is null);

    [Theory]
    [InlineData("secret1", true)]
    [InlineData("short", false)]
    [InlineData("waytoolongpassword1", false)]
    [InlineData("has space1", false)]
    [InlineData("quote\"d123", false)]
    [InlineData("semi;colon1", false)]
    [InlineData("tick`123", false)]
    [InlineData("new\nline12", false)]
    public void Passwords(string password, bool ok) => Assert.Equal(ok, AccountCommand.ValidatePassword(password) is null);

    [Fact]
    public void A_name_without_an_at_gets_the_default_domain_and_logs_in_with_the_plain_name()
    {
        Assert.Equal("alice@local", AccountCommand.Normalize(" alice "));
        Assert.Equal("a@b.c", AccountCommand.Normalize("a@b.c"));
        Assert.Equal("alice", AccountCommand.LoginName("alice@local"));
        Assert.Equal("a@b.c", AccountCommand.LoginName("a@b.c"));
    }

    [Fact]
    public void The_servers_lines_are_read_and_other_console_noise_is_ignored()
    {
        Assert.Null(AccountCommand.Judge(["", "2026-01-01 Invalid something happened", "Player created a character"]));
        Assert.Equal(AccountCommand.Verdict.Created, AccountCommand.Judge(["noise", "Account created: a@b.c"])!.Value.Verdict);
        Assert.Equal(AccountCommand.Verdict.Refused, AccountCommand.Judge(["Account with this name already exist."])!.Value.Verdict);
        Assert.Equal(AccountCommand.Verdict.Refused,
            AccountCommand.Judge(["The password cannot be longer than 16 characters (client limit), account not created."])!.Value.Verdict);
        Assert.Contains("already exists", AccountCommand.Explain("Account with this name already exist."));
        Assert.Contains("too long", AccountCommand.Explain("Account name is too long"));
        Assert.StartsWith("The server refused:", AccountCommand.Explain("Something odd"));
    }
}

public class AccountStepTests
{
    private const string Good = "secret1";

    private static string Created(string command) => "Account created: " + command.Split(' ')[2];

    [Fact]
    public async Task The_command_is_sent_to_the_world_console_and_the_answer_read_from_the_log()
    {
        using var f = new SetupFixture();
        f.ControllerSetup = c => c.Answer = Created;
        var state = f.StateWithServer();

        var result = await f.Engine().CreateAccountAsync(state, "alice", Good);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Equal("alice", result.Value!.LoginName);
        Assert.True(result.Value.Confirmed);
        Assert.Equal("alice", state.AccountEmail);
        var controller = Assert.Single(f.Controllers);
        Assert.Equal(["bnetaccount create alice@local secret1"], controller.Sent);
        Assert.True(controller.Disposed);
        Assert.DoesNotContain(Good, result.Message + result.Advice);
    }

    [Fact]
    public async Task An_email_style_name_is_used_as_typed()
    {
        using var f = new SetupFixture();
        f.ControllerSetup = c => c.Answer = Created;
        var result = await f.Engine().CreateAccountAsync(f.StateWithServer(), "me@example.org", Good);
        Assert.Equal("me@example.org", result.Value!.LoginName);
        Assert.Equal(["bnetaccount create me@example.org secret1"], f.Controllers.Single().Sent);
    }

    [Fact]
    public async Task Answers_from_before_the_command_do_not_count()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var log = state.Server.ConsoleLogPath(ServerRole.World);
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "Account created: old@one\n");
        f.ControllerSetup = c => c.Answer = _ => null; // the server stays silent

        var result = await f.Engine().CreateAccountAsync(state, "alice", Good);

        Assert.Equal(SetupStatus.Warning, result.Status);
        Assert.False(result.Value!.Confirmed);
        Assert.Contains("did not show up", result.Message);
        Assert.Contains("<your password>", result.Advice);
        Assert.DoesNotContain(Good, result.Message + result.Advice);
        Assert.True(result.CanContinue);
    }

    [Fact]
    public async Task A_taken_name_is_a_failure_with_a_plain_message()
    {
        using var f = new SetupFixture();
        f.ControllerSetup = c => c.Answer = _ => "Account with this name already exist.";
        var state = f.StateWithServer();

        var result = await f.Engine().CreateAccountAsync(state, "alice", Good);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("already exists", result.Message);
        Assert.Equal("", state.AccountEmail);
    }

    [Fact]
    public async Task Bad_input_is_refused_before_anything_is_sent()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var engine = f.Engine();
        Assert.Equal(SetupStatus.Failed, (await engine.CreateAccountAsync(state, "x y", Good)).Status);
        Assert.Equal(SetupStatus.Failed, (await engine.CreateAccountAsync(state, "alice", "bad pass")).Status);
        Assert.Empty(f.Controllers);
    }

    [Fact]
    public async Task A_server_that_does_not_run_fails_with_advice_and_a_loading_one_is_waited_for()
    {
        using var f = new SetupFixture();
        f.ControllerSetup = c => c.WorldRunning = false;
        var notRunning = await f.Engine().CreateAccountAsync(f.StateWithServer(), "alice", Good);
        Assert.Equal(SetupStatus.Failed, notRunning.Status);
        Assert.Contains("not running", notRunning.Message);
        Assert.Contains("Start the server", notRunning.Advice);
        Assert.Empty(f.Controllers.Single().Sent);

        using var g = new SetupFixture();
        g.ControllerSetup = c => c.WorldListening = false;
        var loading = await g.Engine().CreateAccountAsync(g.StateWithServer(), "alice", Good);
        Assert.Equal(SetupStatus.Failed, loading.Status);
        Assert.Contains("still loading", loading.Message);
        Assert.Empty(g.Controllers.Single().Sent);
    }

    [Fact]
    public async Task A_console_that_cannot_be_reached_tells_the_player_what_to_type()
    {
        using var f = new SetupFixture();
        f.ControllerSetup = c => c.SendFails = new ServerException("The console is a terminal window.");
        var result = await f.Engine().CreateAccountAsync(f.StateWithServer(), "alice", Good);
        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Equal("The console is a terminal window.", result.Message);
        Assert.Contains("bnetaccount create alice@local <your password>", result.Advice);
        Assert.DoesNotContain(Good, result.Message + result.Advice);
    }

    [Fact]
    public async Task Without_a_server_no_account_is_made()
    {
        using var f = new SetupFixture();
        var result = await f.Engine().CreateAccountAsync(new SetupState { SkipServer = true }, "alice", Good);
        Assert.Equal(SetupStatus.Skipped, result.Status);
        Assert.Empty(f.Controllers);
    }

    [Fact]
    public async Task Starting_the_server_reports_progress_and_the_snapshot()
    {
        using var f = new SetupFixture();
        f.ControllerSetup = c => c.WorldRunning = c.WorldListening = c.LoginListening = false;
        var messages = new List<string>();

        var result = await f.Engine().StartServerAsync(f.StateWithServer(), new Progress<string>(messages.Add));

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.True(result.Value!.Online);
        Assert.Equal(1, f.Controllers.Single().Starts);
        for (var i = 0; i < 100 && messages.Count == 0; i++)
            await Task.Delay(20); // Progress<T> reports on the thread pool in a test
        Assert.Contains("worldserver started (pid 12).", messages);
    }

    [Fact]
    public void The_server_check_tells_running_starting_and_stopped_apart()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var engine = f.Engine();
        Assert.Equal(SetupStatus.Ok, engine.CheckServerRunning(state).Status);

        f.ControllerSetup = c => c.LoginListening = false;
        var starting = engine.CheckServerRunning(state);
        Assert.Equal(SetupStatus.Warning, starting.Status);
        Assert.Contains("still starting", starting.Message);

        f.ControllerSetup = c => c.WorldRunning = c.WorldListening = false;
        var stopped = engine.CheckServerRunning(state);
        Assert.Equal(SetupStatus.Warning, stopped.Status);
        Assert.Contains("not running", stopped.Message);
        Assert.All(f.Controllers, c => Assert.True(c.Disposed));
        Assert.Equal(SetupStatus.Skipped, engine.CheckServerRunning(new SetupState { SkipServer = true }).Status);
    }

    [LinuxFact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task End_to_end_with_a_fake_server_process_the_account_command_arrives_and_its_answer_is_read()
    {
        using var fake = new FakeServer();
        using var f = new SetupFixture();
        var state = new SetupState { Server = fake.Settings() };
        using var controller = fake.Controller();
        await controller.StartAsync();
        await fake.StdinState("worldserver"); // the fake looks at its stdin once at startup
        var services = f.Services() with { Controllers = _ => new NoDisposeController(controller), ConsoleAnswerTimeout = TimeSpan.FromSeconds(10), WorldReadyTimeout = TimeSpan.FromSeconds(10) };
        var engine = new SetupEngine(services);

        var created = await engine.CreateAccountAsync(state, "alice", Good);
        Assert.Equal(SetupStatus.Ok, created.Status);
        Assert.Equal(["bnetaccount create alice@local secret1"], await fake.Commands("worldserver"));

        var taken = await engine.CreateAccountAsync(state, "taken", Good);
        Assert.Equal(SetupStatus.Failed, taken.Status);
        Assert.Contains("already exists", taken.Message);
    }

    /// <summary>The engine disposes the controller it made; the real one belongs to the test.</summary>
    private sealed class NoDisposeController(IServerController inner) : IServerController
    {
        public event Action<string>? Message { add => inner.Message += value; remove => inner.Message -= value; }
        public ServerSnapshot GetSnapshot() => inner.GetSnapshot();
        public Task StartAsync(CancellationToken cancel = default) => inner.StartAsync(cancel);
        public Task StopAsync(CancellationToken cancel = default) => inner.StopAsync(cancel);
        public Task RestartAsync(CancellationToken cancel = default) => inner.RestartAsync(cancel);
        public bool AutoRestart => inner.AutoRestart;
        public Task SetAutoRestartAsync(bool enabled, CancellationToken cancel = default) => inner.SetAutoRestartAsync(enabled, cancel);
        public Task SendConsoleCommandAsync(ServerRole role, string text, CancellationToken cancel = default) => inner.SendConsoleCommandAsync(role, text, cancel);
        public void Dispose() { }
    }
}

public class SummaryTests
{
    [Fact]
    public void The_state_starts_from_what_is_already_set_up()
    {
        using var f = new SetupFixture();
        var settings = new LauncherSettings { GameDir = "/games/wow", LaunchCommand = "runner {exe}", LaunchEnvironment = { ["A"] = "1" } };
        settings.Servers[0].Portal = "mine.actual.battle.net";
        new ServerSettings { ServerDir = "/srv/forever" }.Save(f.Services().ServerSettingsPath);
        new HostingState { CertsDir = "/srv/certs" }.Save(f.Services().HostingStatePath);

        var state = f.Engine().CreateState(settings);

        Assert.Equal("/games/wow", state.GameDir);
        Assert.Equal("runner {exe}", state.LaunchCommand);
        Assert.Equal("1", state.LaunchEnvironment["A"]);
        Assert.Equal("/srv/forever", state.Server.ServerDir);
        Assert.Equal("mine.actual.battle.net", state.Portal);
        Assert.Equal("/srv/certs", state.CertsDir);
        state.LaunchEnvironment["B"] = "2";
        Assert.False(settings.LaunchEnvironment.ContainsKey("B")); // the wizard edits a copy
    }

    [Fact]
    public async Task Summary_writes_launcher_server_and_hosting_settings_and_marks_the_setup_done()
    {
        using var f = new SetupFixture();
        var engine = f.Engine();
        var state = f.StateWithServer();
        var client = Client.ClientFixture.MakeClient(f.Dir.Combine("wow"), ("wowf", "1.60.1.70888", ""));
        engine.CheckGameFolder(state, client);
        state.LaunchCommand = "runner {exe} {args}";
        state.LaunchEnvironment["WINE_X"] = "1";
        state.AccountEmail = "alice";
        await engine.EnsureCertificatesAsync(state);
        var settings = new LauncherSettings();
        Assert.False(settings.SetupDone);

        var result = engine.Summary(state, settings);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.True(settings.SetupDone);
        var saved = LauncherSettings.Load(f.Services().SettingsPath);
        Assert.True(saved.SetupDone);
        Assert.Equal(Path.Combine(client, "_forever_"), saved.GameDir);
        Assert.Equal("runner {exe} {args}", saved.LaunchCommand);
        Assert.Equal("1", saved.LaunchEnvironment["WINE_X"]);
        Assert.Equal(1119, saved.Servers[0].LoginPort);
        Assert.Equal(8081, saved.Servers[0].RestPort);
        Assert.Equal(8085, saved.Servers[0].WorldPort);
        Assert.Equal(f.ServerDir, ServerSettings.Load(f.Services().ServerSettingsPath).ServerDir);
        var hosting = HostingState.Load(f.Services().HostingStatePath);
        Assert.Equal(f.ServerDir, hosting.ServerDir);
        Assert.Equal(f.CertsDir, hosting.CertsDir);
        Assert.Contains(result.Value!, l => l.StartsWith("Game: "));
        Assert.Contains("Account: alice", result.Value!);
        Assert.Equal(SavedPick(f), Path.Combine(client, "_forever_"));
    }

    private static string? SavedPick(SetupFixture f) => WowForeverLauncher.Core.Client.SavedClient.Load(f.Config) is { Picked: true } saved ? saved.Dir : null;

    [Fact]
    public void Without_a_server_only_the_launcher_settings_are_written()
    {
        using var f = new SetupFixture();
        var state = new SetupState { SkipServer = true, LaunchCommand = "runner" };
        var settings = new LauncherSettings();

        var result = f.Engine().Summary(state, settings);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.True(LauncherSettings.Load(f.Services().SettingsPath).SetupDone);
        Assert.False(File.Exists(f.Services().ServerSettingsPath));
        Assert.False(File.Exists(f.Services().HostingStatePath));
        Assert.Contains(result.Value!, l => l.Contains("none on this PC"));
    }

    [Fact]
    public void An_unwritable_settings_path_fails_with_a_message_instead_of_throwing()
    {
        using var f = new SetupFixture();
        File.WriteAllText(f.Dir.Combine("out"), "a file where the settings folder should be");
        var result = f.Engine().Summary(new SetupState { SkipServer = true }, new LauncherSettings());
        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("could not be saved", result.Message);
    }

    [Fact]
    public void Skipping_marks_the_setup_done_without_other_changes()
    {
        using var f = new SetupFixture();
        var settings = new LauncherSettings { GameDir = "/keep" };
        var result = f.Engine().Skip(settings);
        Assert.Equal(SetupStatus.Ok, result.Status);
        var saved = LauncherSettings.Load(f.Services().SettingsPath);
        Assert.True(saved.SetupDone);
        Assert.Equal("/keep", saved.GameDir);
    }
}
