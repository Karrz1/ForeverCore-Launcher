using Avalonia.Controls;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// "Start server" with the repack's MySQL down: the servers keep everything in that database and close at once without it, so the player is
/// asked whether MySQL should be started too. Shared by the SERVER tab and the console menu.
/// </summary>
internal static class MySqlStartup
{
    /// <summary>
    /// The MySQL to start before the servers: asks when the repack's MySQL exists and does not run. Null when there is nothing to start
    /// (no MySQL of the repack, it runs or is starting, another program holds its port) or the player said no. <paramref name="ask"/> false:
    /// no question, it is started (the automatic start when the launcher opens).
    /// </summary>
    public static async Task<MySqlController?> AskAsync(Window owner, bool ask = true)
    {
        if (ServerSession.MySql is not { } mysql)
            return null;
        var snapshot = await Task.Run(mysql.GetSnapshot);
        // a Stop is still ending it (MySqlShutdown): it counts as running until then, and the servers would start without a database
        while (snapshot.Operation == MySqlOperation.Stopping)
        {
            await Task.Delay(250);
            snapshot = await Task.Run(mysql.GetSnapshot);
        }
        if (snapshot.Running || snapshot.PortTaken)
            return null;
        if (!ask)
            return mysql;
        return await FriendMessage.Ask(owner, ServerStrings.T("mysql.ask.start", snapshot.Port), ServerStrings.T("mysql.title")) ? mysql : null;
    }

    /// <summary>Starts <paramref name="mysql"/> and waits until it answers; its progress goes to <paramref name="progress"/>.</summary>
    public static async Task StartAsync(MySqlController mysql, Action<string> progress)
    {
        mysql.Message += progress;
        try
        {
            await mysql.StartAsync();
        }
        finally
        {
            mysql.Message -= progress;
        }
    }
}
