using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.App.Server;

/// <summary>One server controller for the whole launcher session: auto-restart has to keep watching after a window is closed, and the tab and the window must agree.</summary>
internal static class ServerSession
{
    private static ServerSettings? s_settings;
    private static IServerController? s_controller;
    private static MySqlController? s_mysql;

    public static ServerSettings Settings => s_settings ??= ServerSettings.Load();

    public static IServerController Controller => s_controller ??= ServerControllers.Create(Settings);

    /// <summary>The repack's own MySQL next to the server folder, or null when the server folder has none (its database is the player's own).</summary>
    public static MySqlController? MySql
    {
        get
        {
            var layout = MySqlLayout.FromServerDir(Settings.ServerDir);
            if (layout is null)
                return s_mysql = null;
            return s_mysql is { } known && known.Layout == layout ? known : s_mysql = new MySqlController(layout);
        }
    }

    /// <summary>The server folder changed: auto-restart of the old folder's servers must end, and the controller is built again for the new folder.</summary>
    public static async Task ChangeFolderAsync(string dir)
    {
        if (dir == Settings.ServerDir)
            return;
        await Controller.SetAutoRestartAsync(false);
        Settings.ServerDir = dir;
        Settings.Save();
    }
}
