using System.Net;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>
/// The addresses the realm list hands to the game: players in the home network (and this PC) get <see cref="LocalAddress"/>, players in a
/// shared VPN network get <see cref="Address3"/> when set, everyone else gets <see cref="Address"/>.
/// </summary>
public sealed record RealmAddresses(int RealmId, string Address, string LocalAddress, string LocalSubnetMask, string? Address3);

public interface IRealmListEditor
{
    /// <summary>Writes the addresses to the auth database's realmlist row. Throws <see cref="InvalidOperationException"/> with a message for the player.</summary>
    Task SetAsync(RealmAddresses addresses, CancellationToken cancel = default);
}

/// <summary>
/// Updates <c>auth.realmlist</c> with the <c>mysql</c> command line client (<see cref="MysqlCli"/>). The connection comes from bnetserver.conf
/// (<c>LoginDatabaseInfo = "host;port;user;password;database"</c>); the password goes in a private option file, not on the command line.
/// </summary>
public sealed class MysqlCliRealmListEditor(string bnetConfPath, IConfEditor conf, string mysqlProgram = "mysql") : IRealmListEditor
{
    /// <summary>
    /// The mysql client to use for the server in <paramref name="serverDir"/>: the package's own <c>mysql/bin/mysql(.exe)</c> beside the
    /// server folder, else "mysql" from PATH. Players of the package have no MySQL client on PATH, so 0.1.37 stopped with "not found".
    /// </summary>
    public static string ProgramFor(string? serverDir)
    {
        if (!string.IsNullOrWhiteSpace(serverDir))
        {
            var parent = Path.GetDirectoryName(serverDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (parent is { Length: > 0 })
            {
                var own = Path.Combine(parent, "mysql", "bin", "mysql" + (OperatingSystem.IsWindows() ? ".exe" : ""));
                if (File.Exists(own))
                    return own;
            }
        }
        return "mysql";
    }

    public async Task SetAsync(RealmAddresses addresses, CancellationToken cancel = default)
    {
        if (!BuildSql(addresses, out var sql, out var problem))
            throw new InvalidOperationException(problem);
        var info = conf.Get(bnetConfPath, "LoginDatabaseInfo")
            ?? throw new InvalidOperationException($"LoginDatabaseInfo is not set in {bnetConfPath}.");
        var login = MysqlCli.ParseLogin(info)
            ?? throw new InvalidOperationException("LoginDatabaseInfo must look like \"host;port;user;password;database\".");

        MysqlCli.Result result;
        try
        {
            result = await MysqlCli.RunAsync(mysqlProgram, login, ["-N", "-B"], sql, cancel);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException($"The '{mysqlProgram}' program was not found, so the realm list address was not changed. Install the MySQL/MariaDB client or set auth.realmlist.address by hand.");
        }
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"MySQL (realmlist): {result.Errors.Trim()}");
        if (!result.Output.Split('\n').Any(l => l.Trim() == "1"))
            throw new InvalidOperationException($"The realm list has no realm {addresses.RealmId}.");
    }

    /// <summary>A [client] option file with the password (see <see cref="MysqlCli.OptionFile"/>).</summary>
    internal static string OptionFile(string password) => MysqlCli.OptionFile(password);

    /// <summary>Only validated addresses reach the statement, so nothing needs quoting beyond the single quotes.</summary>
    internal static bool BuildSql(RealmAddresses a, out string sql, out string problem)
    {
        sql = "";
        problem = "";
        if (!HostNetwork.IsHostAddress(a.Address) || !IPAddress.TryParse(a.LocalAddress, out _) || !IPAddress.TryParse(a.LocalSubnetMask, out _)
            || a.Address3 is not null && !HostNetwork.IsIpv4(a.Address3) || a.RealmId <= 0)
        {
            problem = "The realm addresses are not valid.";
            return false;
        }
        var third = a.Address3 is null ? "NULL" : $"'{a.Address3}'";
        sql = $"UPDATE realmlist SET address='{a.Address}', localAddress='{a.LocalAddress}', localSubnetMask='{a.LocalSubnetMask}', address3={third} WHERE id={a.RealmId}; SELECT COUNT(*) FROM realmlist WHERE id={a.RealmId}";
        return true;
    }
}
