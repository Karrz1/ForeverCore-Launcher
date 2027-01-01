using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// "Stop MySQL too when I stop the server" (the check box of the MySQL window, off by default): the Stop buttons of the SERVER tab, the realm
/// card and the console menu. Restart, Repair and the stop before joining a friend's server leave MySQL running.
/// </summary>
internal static class MySqlShutdown
{
    /// <summary>A backup or restore script works in the database right now: MySQL is not stopped under it.</summary>
    public static bool DatabaseBusy { get; set; }

    /// <summary>
    /// Stops the servers and, when <paramref name="withMySql"/>, the repack's MySQL after them: only once both are really gone, because the world
    /// server writes every character while it shuts down. <paramref name="mysql"/> is the one beside the server folder in use (the TortoiseBots
    /// beta has its own), null when the database is the player's own; that one is never touched.
    /// </summary>
    public static async Task StopAsync(IServerController servers, MySqlController? mysql, bool withMySql, Action<string> progress)
    {
        await servers.StopAsync();
        if (!withMySql || mysql is null || !(await Task.Run(mysql.GetSnapshot)).Running)
            return;
        if (DatabaseBusy)
        {
            progress(ServerStrings.T("mysql.keep.backup"));
            return;
        }
        // a server that could not be ended, or one that was started again meanwhile
        var now = await Task.Run(servers.GetSnapshot);
        if (now.AnyRunning || now.Operation != ServerOperation.Idle)
        {
            progress(ServerStrings.T("mysql.keep.servers"));
            return;
        }
        mysql.Message += progress;
        try
        {
            await mysql.StopAsync();
        }
        finally
        {
            mysql.Message -= progress;
        }
    }
}
