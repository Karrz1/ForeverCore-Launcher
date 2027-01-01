using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Setup;

/// <summary>What the account step did.</summary>
/// <param name="LoginName">What to type in the game.</param>
/// <param name="Confirmed">The server printed that the account exists; false when the command was sent but no answer was seen.</param>
public sealed record AccountOutcome(string LoginName, bool Confirmed);

public sealed partial class SetupEngine
{
    /// <summary>Whether the servers run and listen, as the account step needs them.</summary>
    public SetupResult<ServerSnapshot> CheckServerRunning(SetupState state)
    {
        if (!state.ServerWanted)
            return Result<ServerSnapshot>(SetupStatus.Skipped, "No server on this PC.", null);
        if (state.Server.Validate() is { } problem)
            return Result<ServerSnapshot>(SetupStatus.Failed, problem, null, "Fix the server folder in the server step.");
        using var controller = services.Controllers(state.Server);
        var snapshot = controller.GetSnapshot();
        if (snapshot.Online)
            return Result(SetupStatus.Ok, "The server runs.", snapshot);
        if (snapshot.World.Running || snapshot.Login.Running)
            return Result(SetupStatus.Warning, "The server is still starting.", snapshot, "The first start can take several minutes. Wait until it is online.");
        return Result(SetupStatus.Warning, "The server is not running.", snapshot, "An account is made through the running server. Start it now.");
    }

    /// <summary>
    /// Starts the servers (the world server may need several minutes the first time) and returns when both listen. A server that already
    /// runs is left alone. <paramref name="progress"/> gets the controller's messages.
    /// </summary>
    public async Task<SetupResult<ServerSnapshot>> StartServerAsync(SetupState state, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        if (!state.ServerWanted)
            return Result<ServerSnapshot>(SetupStatus.Skipped, "No server on this PC.", null);
        if (state.Server.Validate() is { } problem)
            return Result<ServerSnapshot>(SetupStatus.Failed, problem, null, "Fix the server folder in the server step.");

        using var controller = services.Controllers(state.Server);
        controller.Message += text => progress?.Report(text);
        try
        {
            await controller.StartAsync(cancel);
        }
        catch (Exception e) when (e is ServerException or PortBusyException)
        {
            return Result<ServerSnapshot>(SetupStatus.Failed, e.Message, null);
        }
        var snapshot = controller.GetSnapshot();
        return snapshot.Online
            ? Result(SetupStatus.Ok, "The server runs.", snapshot)
            : Result(SetupStatus.Warning, "The servers started but do not listen yet.", snapshot, "The first start can take several minutes. Wait, then try the account again.");
    }

    /// <summary>
    /// Makes a Battle.net account through the running world server: types <c>bnetaccount create name password</c> into its console and
    /// reads the console log for the server's answer. The server must run and have finished loading. The password is used for that one
    /// command only; it is not kept and not part of any message.
    /// </summary>
    public async Task<SetupResult<AccountOutcome>> CreateAccountAsync(SetupState state, string name, string password, CancellationToken cancel = default)
        => await CreateAccountAsync(state, name, password, false, cancel);

    /// <summary>
    /// <see cref="CreateAccountAsync(SetupState, string, string, CancellationToken)"/>, and with <paramref name="gameMaster"/> the new
    /// account gets the GM rights right after (<see cref="SetGameMasterAsync"/>). The account stays made when that part fails: the result
    /// is then a warning that says how to give the rights.
    /// </summary>
    public async Task<SetupResult<AccountOutcome>> CreateAccountAsync(SetupState state, string name, string password, bool gameMaster, CancellationToken cancel = default)
    {
        var made = await CreatePlayerAccountAsync(state, name, password, cancel);
        if (!gameMaster || made.Status is not (SetupStatus.Ok or SetupStatus.Warning) || made.Value is null)
            return made;
        var gm = await SetGameMasterAsync(state, AccountCommand.Normalize(name), true, cancel);
        var status = gm.Status == SetupStatus.Ok ? made.Status : SetupStatus.Warning;
        var advice = string.Join("\n", new[] { made.Advice, gm.Advice }.Where(a => a is { Length: > 0 }));
        return state.Record(SetupStep.Account, Result(status, made.Message + "\n" + gm.Message, made.Value, advice.Length > 0 ? advice : null));
    }

    private async Task<SetupResult<AccountOutcome>> CreatePlayerAccountAsync(SetupState state, string name, string password, CancellationToken cancel)
    {
        if (!state.ServerWanted)
            return Result<AccountOutcome>(SetupStatus.Skipped, "No server on this PC, so no account is made here.", null, "Ask the host of the server you join for an account.");
        if (AccountCommand.ValidateName(name) is { } badName)
            return Result<AccountOutcome>(SetupStatus.Failed, badName, null);
        if (AccountCommand.ValidatePassword(password) is { } badPassword)
            return Result<AccountOutcome>(SetupStatus.Failed, badPassword, null);

        var email = AccountCommand.Normalize(name);
        var loginName = AccountCommand.LoginName(email);
        using var controller = services.Controllers(state.Server);

        var ready = await WaitForWorld(controller, cancel);
        if (ready is not null)
            return Result<AccountOutcome>(SetupStatus.Failed, ready, null, "Start the server (the server step or the Server tab), wait until it is online, then try again.");

        var log = state.Server.ConsoleLogPath(ServerRole.World);
        var start = LogLength(log);
        try
        {
            await controller.SendConsoleCommandAsync(ServerRole.World, AccountCommand.Command(email, password), cancel);
        }
        catch (ServerException e)
        {
            return Result<AccountOutcome>(SetupStatus.Failed, e.Message, null,
                $"In the world server's window type:  {AccountCommand.Command(email, "<your password>")}");
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (AccountCommand.Judge(ReadSince(log, start)) is { } verdict)
            {
                if (verdict.Verdict == AccountCommand.Verdict.Created)
                {
                    state.AccountEmail = loginName;
                    return state.Record(SetupStep.Account, Result(SetupStatus.Ok,
                        $"Account created. In the game, log in with \"{loginName}\" and your password.", new AccountOutcome(loginName, true)));
                }
                return state.Record(SetupStep.Account, Result<AccountOutcome>(SetupStatus.Failed, AccountCommand.Explain(verdict.Line), null));
            }
            if (clock.Elapsed >= services.ConsoleAnswerTimeout)
                break;
            await Task.Delay(services.PollInterval, cancel);
        }

        state.AccountEmail = loginName;
        return state.Record(SetupStep.Account, Result(SetupStatus.Warning,
            "The command was sent, but the server's answer did not show up in its console log.", new AccountOutcome(loginName, false),
            $"Try to log in with \"{loginName}\". If that fails, type the command in the world server's window:  {AccountCommand.Command(email, "<your password>")}"));
    }

    /// <summary>The players' game accounts with their GM level, for the GM rights list. The database must run; the world server need not.</summary>
    public async Task<SetupResult<IReadOnlyList<GameAccount>>> ListAccountsAsync(SetupState state, CancellationToken cancel = default)
    {
        if (!state.ServerWanted)
            return Result<IReadOnlyList<GameAccount>>(SetupStatus.Skipped, "No server on this PC, so there are no accounts here.", null);
        try
        {
            var accounts = await services.Accounts.ListAsync(state.Server, cancel);
            return Result(SetupStatus.Ok, accounts.Count == 0 ? "There is no account yet." : $"{accounts.Count} account(s).", accounts);
        }
        catch (InvalidOperationException e)
        {
            return Result<IReadOnlyList<GameAccount>>(SetupStatus.Failed, e.Message, null, StartFirst);
        }
    }

    private const string StartFirst = "Start the server first (or at least its database), then try again.";

    /// <summary>
    /// Gives the account <paramref name="name"/> names (a login, or a game account like 1#1) the GM rights on every realm, or takes them
    /// away: the world server's <c>account set gmlevel</c> for each of its game accounts, then the database is read again until it shows
    /// the new level. The world server must run. An account just made can take a moment to appear, so it is looked for a while.
    /// </summary>
    public async Task<SetupResult<bool>> SetGameMasterAsync(SetupState state, string name, bool gameMaster, CancellationToken cancel = default)
    {
        if (!state.ServerWanted)
            return Result(SetupStatus.Skipped, "No server on this PC, so there are no accounts here.", false);
        if (GmAccounts.ValidateName(name) is { } badName)
            return Result(SetupStatus.Failed, badName, false);
        var shown = name.Trim();

        IReadOnlyList<GameAccount> targets;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (true)
            {
                targets = GmAccounts.Find(await services.Accounts.ListAsync(state.Server, cancel), shown);
                if (targets.Count > 0 || clock.Elapsed >= services.ConsoleAnswerTimeout)
                    break;
                await Task.Delay(services.PollInterval, cancel);
            }
        }
        catch (InvalidOperationException e)
        {
            return Result(SetupStatus.Failed, e.Message, false, StartFirst);
        }
        if (targets.Count == 0)
            return Result(SetupStatus.Failed, $"There is no account \"{shown}\".", false, "Pick it from the list, or check the spelling.");
        var change = targets.Where(t => t.IsGameMaster != gameMaster).ToList();
        if (change.Count == 0)
            return Result(SetupStatus.Ok, gameMaster ? $"\"{shown}\" is a GM already." : $"\"{shown}\" has no GM rights.", gameMaster);

        using var controller = services.Controllers(state.Server);
        if (await WaitForWorld(controller, cancel) is { } notReady)
            return Result(SetupStatus.Failed, notReady, false, "Start the server, wait until it is online, then try again.");
        var commands = change.Select(t => GmAccounts.Command(t.Name, gameMaster)).ToList();
        try
        {
            foreach (var command in commands)
                await controller.SendConsoleCommandAsync(ServerRole.World, command, cancel);
        }
        catch (ServerException e)
        {
            return Result(SetupStatus.Failed, e.Message, false, "In the world server's window type:  " + string.Join("  and  ", commands));
        }

        clock.Restart();
        while (true)
        {
            try
            {
                var now = GmAccounts.Find(await services.Accounts.ListAsync(state.Server, cancel), shown);
                if (now.Count > 0 && now.All(t => t.IsGameMaster == gameMaster))
                    return Result(SetupStatus.Ok, gameMaster
                        ? $"\"{shown}\" is a GM now (level {GmAccounts.GmLevel}). It counts from the next login: log out to the login screen if you are in the game."
                        : $"\"{shown}\" is a player again. It counts from the next login.", gameMaster);
            }
            catch (InvalidOperationException)
            {
                // the database went away in between: the warning below says what to type
            }
            if (clock.Elapsed >= services.ConsoleAnswerTimeout)
                break;
            await Task.Delay(services.PollInterval, cancel);
        }
        return Result(SetupStatus.Warning, "The command was sent, but the database does not show the change yet.", gameMaster,
            "If it does not work at the next login, type in the world server's window:  " + string.Join("  and  ", commands));
    }

    /// <summary>
    /// Gives the Battle.net account <paramref name="name"/> (a login as typed in the game, or the full login) a new password through the
    /// running world server: types <c>bnetaccount set password name new new</c> into its console and reads the console log for the
    /// server's answer. For the host, who may change any account of the own server. When the database can be read, a name that is not
    /// there fails before anything is sent. The password is used for that one command only; it is not kept and not part of any message.
    /// </summary>
    public async Task<SetupResult<bool>> SetPasswordAsync(SetupState state, string name, string password, CancellationToken cancel = default)
    {
        if (!state.ServerWanted)
            return Result(SetupStatus.Skipped, "No server on this PC, so no password is changed here.", false,
                "On a friend's server, change your own password in the game (My account shows how), or ask the host.");
        if (AccountCommand.ValidateName(name) is { } badName)
            return Result(SetupStatus.Failed, badName, false);
        if (AccountCommand.ValidatePassword(password) is { } badPassword)
            return Result(SetupStatus.Failed, badPassword, false);

        var email = AccountCommand.Normalize(name);
        var shown = AccountCommand.LoginName(email);
        try
        {
            var accounts = await services.Accounts.ListAsync(state.Server, cancel);
            if (!accounts.Any(a => string.Equals(a.Login, email, StringComparison.OrdinalIgnoreCase)))
                return Result(SetupStatus.Failed, $"There is no account \"{shown}\".", false, "Pick it from the list, or check the spelling.");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // the database could not be read: the server's own answer below says whether the account exists
        }

        using var controller = services.Controllers(state.Server);
        if (await WaitForWorld(controller, cancel) is { } notReady)
            return Result(SetupStatus.Failed, notReady, false, "Start the server, wait until it is online, then try again.");

        var typed = AccountCommand.SetPasswordCommand(email, "<new password>");
        var log = state.Server.ConsoleLogPath(ServerRole.World);
        var start = LogLength(log);
        try
        {
            await controller.SendConsoleCommandAsync(ServerRole.World, AccountCommand.SetPasswordCommand(email, password), cancel);
        }
        catch (ServerException e)
        {
            return Result(SetupStatus.Failed, e.Message, false, $"In the world server's window type:  {typed}");
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (AccountCommand.JudgePassword(ReadSince(log, start)) is { } verdict)
            {
                return verdict.Verdict == AccountCommand.PasswordVerdict.Changed
                    ? Result(SetupStatus.Ok, $"The password of \"{shown}\" is changed. Use the new one at the next login.", true)
                    : Result(SetupStatus.Failed, AccountCommand.ExplainPassword(verdict.Line), false);
            }
            if (clock.Elapsed >= services.ConsoleAnswerTimeout)
                break;
            await Task.Delay(services.PollInterval, cancel);
        }
        return Result(SetupStatus.Warning, "The command was sent, but the server's answer did not show up in its console log.", false,
            $"Try to log in with the new password. If that fails, type in the world server's window:  {typed}");
    }

    /// <summary>Null when the world server runs and listens (waiting a while for one that still loads), else why not.</summary>
    private async Task<string?> WaitForWorld(IServerController controller, CancellationToken cancel)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var world = controller.GetSnapshot().World;
            if (!world.Running)
                return "The world server is not running.";
            if (world.Listening)
                return null;
            if (clock.Elapsed >= services.WorldReadyTimeout)
                return "The world server is still loading.";
            await Task.Delay(services.PollInterval, cancel);
        }
    }

    private static long LogLength(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>The complete lines written to the log after byte <paramref name="start"/> (all of them when the log was replaced by a shorter one).</summary>
    private static IReadOnlyList<string> ReadSince(string path, long start)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < start)
                start = 0;
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
