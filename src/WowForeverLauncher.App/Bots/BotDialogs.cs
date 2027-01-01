using Avalonia.Controls;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Bots;

/// <summary>The small modal dialogs of the bot windows and the AI BOTS tab, in the original's dialog frame, and file opening.</summary>
internal static class BotDialogs
{
    public static async Task<bool> ConfirmAsync(Window? owner, string message, string? yes = null, string? no = null)
    {
        var title = Localizer.Current.T("app");
        yes ??= BotStrings.T("yes");
        no ??= BotStrings.T("no");
        return owner is null
            ? await ConfirmWindow.AskStandalone(title, message, yes, no)
            : await ConfirmWindow.Ask(owner, title, message, yes, no);
    }

    public static async Task MessageAsync(Window? owner, string message)
    {
        var title = Localizer.Current.T("app");
        if (owner is null)
            await ConfirmWindow.AskStandalone(title, message, BotStrings.T("ok"), null);
        else
            await ConfirmWindow.Tell(owner, title, message, BotStrings.T("ok"));
    }

    /// <summary>Opens a file with the system's default program (the settings file in the player's editor).</summary>
    public static async Task OpenFileAsync(TopLevel top, string path)
    {
        try
        {
            if (await top.StorageProvider.TryGetFileFromPathAsync(new Uri(Path.GetFullPath(path))) is { } file)
                await top.Launcher.LaunchFileAsync(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
        }
    }

    public static string NoServerMessage(WowForeverLauncher.Core.Bots.BotPaths paths) => BotStrings.T("noserver", paths.ServerDir);
}
