using System.Globalization;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Setup;

/// <summary>
/// A game account of the login database: the Battle.net login it belongs to (empty for an account without one), its own name
/// ("1#1" for the first game account of Battle.net account 1) and its highest GM level on any realm (0: a player).
/// </summary>
public sealed record GameAccount(string Login, string Name, int Level)
{
    public bool IsGameMaster => Level >= GmAccounts.GmLevel;

    /// <summary>What the player types to log in: the login without the @local the launcher adds, else the account's own name.</summary>
    public string Shown => Login.Length > 0 ? AccountCommand.LoginName(Login) : Name;
}

/// <summary>Reads the game accounts of the server's login database.</summary>
public interface IAuthAccounts
{
    /// <summary>Every player's game account (the bots' own are left out). Throws <see cref="InvalidOperationException"/> with a message for the player.</summary>
    Task<IReadOnlyList<GameAccount>> ListAsync(ServerSettings server, CancellationToken cancel = default);
}

/// <summary>
/// GM rights from the launcher instead of the console (StRaFIK's idea, Discord, 1 Dec 2026: "many people don't know how to grant
/// themselves GM rights, or sometimes those rights just disappear"). The accounts are read from the login database; the rights are given
/// and taken by the world server's own command, <c>account set gmlevel name 3 -1</c> (every realm), as the package's Create-Account
/// script does, so the server checks and writes them itself. A level counts from the next login.
/// </summary>
public static partial class GmAccounts
{
    /// <summary>The level the launcher gives: TrinityCore's administrator, every GM command.</summary>
    public const int GmLevel = 3;

    /// <summary>
    /// Battle.net login, game account name and highest level of every game account, bots left out (their logins end in
    /// @playerbot-v2.local, their game accounts of before the Battle.net rows start with PBV2_).
    /// </summary>
    public const string ListSql =
        "SELECT COALESCE(b.email, ''), a.username, COALESCE(MAX(aa.SecurityLevel), 0) FROM account a "
        + "LEFT JOIN battlenet_accounts b ON b.id = a.battlenet_account LEFT JOIN account_access aa ON aa.AccountID = a.id "
        + "WHERE COALESCE(b.email, '') NOT LIKE '%@playerbot-v2.local' AND a.username NOT LIKE 'PBV2\\_%' "
        + "GROUP BY a.id, b.email, a.username ORDER BY b.email, a.username";

    /// <summary>The rows of <c>mysql -N -B</c> for <see cref="ListSql"/>: login, name and level, tab separated. Other lines are skipped.</summary>
    public static IReadOnlyList<GameAccount> Parse(string output)
    {
        var list = new List<GameAccount>();
        foreach (var line in output.Split('\n'))
        {
            var f = line.TrimEnd('\r').Split('\t');
            if (f.Length == 3 && f[1].Length > 0 && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level))
                list.Add(new GameAccount(f[0] == "NULL" ? "" : f[0], f[1], level));
        }
        return list;
    }

    [GeneratedRegex(@"^\d{1,10}#\d{1,3}$")]
    private static partial Regex GameAccountName();

    /// <summary>Null when <paramref name="name"/> can name an account (a login as typed to log in, or a game account like 1#1), else a message.</summary>
    public static string? ValidateName(string name) =>
        GameAccountName().IsMatch(name.Trim()) ? null : AccountCommand.ValidateName(name);

    /// <summary>
    /// The game accounts <paramref name="typed"/> names: a login as typed in the game ("alice" for alice@local), a full login, or a game
    /// account's own name. A login names all its game accounts.
    /// </summary>
    public static IReadOnlyList<GameAccount> Find(IEnumerable<GameAccount> accounts, string typed)
    {
        var name = typed.Trim();
        var login = AccountCommand.Normalize(name);
        return accounts.Where(a =>
            string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)
            || a.Login.Length > 0 && (string.Equals(a.Login, name, StringComparison.OrdinalIgnoreCase) || string.Equals(a.Login, login, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>The world server's command that makes <paramref name="gameAccount"/> a GM on every realm, or a player again.</summary>
    public static string Command(string gameAccount, bool gameMaster) => $"account set gmlevel {gameAccount} {(gameMaster ? GmLevel : 0)} -1";
}

/// <summary>The real thing: the <c>mysql</c> client of the package with the login of worldserver.conf's LoginDatabaseInfo.</summary>
public sealed class MysqlAuthAccounts(Func<string?, string>? program = null) : IAuthAccounts
{
    public async Task<IReadOnlyList<GameAccount>> ListAsync(ServerSettings server, CancellationToken cancel = default)
    {
        var login = MysqlCli.ParseLogin(ServerConfFile.Load(server.WorldConfPath).Get("LoginDatabaseInfo"))
            ?? throw new InvalidOperationException($"The server's settings ({server.WorldConfPath}) name no login database (LoginDatabaseInfo).");
        var mysql = program is null ? Hosting.MysqlCliRealmListEditor.ProgramFor(server.ServerDir) : program(server.ServerDir);
        MysqlCli.Result result;
        try
        {
            result = await MysqlCli.RunAsync(mysql, login, ["-N", "-B"], GmAccounts.ListSql, cancel);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException($"The MySQL client ({mysql}) was not found, so the accounts cannot be read.");
        }
        catch (IOException e)
        {
            throw new InvalidOperationException($"The accounts could not be read: {e.Message}");
        }
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"The accounts could not be read: {result.Errors.Trim()}");
        return GmAccounts.Parse(result.Output);
    }
}
