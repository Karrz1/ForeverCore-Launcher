using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.App.Main;

namespace WowForeverLauncher.App.Play;

/// <summary>
/// The original's HostsMissingDialog: the login server stopped because the name of its login page does not resolve on this PC. The text
/// says what to do; "How to fix" copies the hosts line and opens the steps (hosts-fix.txt in the config folder); the launcher never
/// changes the hosts file here. With <c>askPlay</c> (the player pressed PLAY) a second button starts the game anyway.
/// </summary>
internal static class HostsMissingDialog
{
    /// <summary>True when the player chose to start the game anyway (only offered with <paramref name="askPlay"/>).</summary>
    public static async Task<bool> ShowAsync(Window owner, string name, bool askPlay, string configDir)
    {
        var l = Localizer.Current;
        var dialog = new Window
        {
            Title = l.T("app"),
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = SkinFonts.Ui,
            Background = SkinPalette.Brush(WowForeverLauncher.App.Server.FriendMessage.PopupDark),
        };
        NoWhiteFlash.Attach(dialog);
        // the buttons share the dialog width, the middle one a little wider
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions(askPlay ? "*,1.2*,*" : "*,*"), ColumnSpacing = 8, Margin = new Thickness(0, 16, 0, 0) };
        var how = new FButton { Text = MainStrings.T("hosts.howto"), HorizontalAlignment = HorizontalAlignment.Stretch, Height = 34, Kind = BtnKind.Rune, RuneTextMax = ElfPage.PopupButtonText };
        how.Click += async (_, _) => await HowToFixAsync(owner, name, configDir);
        buttons.Children.Add(how);
        if (askPlay)
        {
            var play = new FButton { Text = MainStrings.T("hosts.play"), HorizontalAlignment = HorizontalAlignment.Stretch, Height = 34, Kind = BtnKind.Rune, RuneTextMax = ElfPage.PopupButtonText };
            play.Click += (_, _) => dialog.Close(true);
            Grid.SetColumn(play, 1);
            buttons.Children.Add(play);
        }
        var close = new FButton { Text = MainStrings.T(askPlay ? "hosts.cancel" : "hosts.close"), HorizontalAlignment = HorizontalAlignment.Stretch, Height = 34, Kind = BtnKind.Rune, RuneTextMax = ElfPage.PopupButtonText };
        close.Click += (_, _) => dialog.Close(false);
        Grid.SetColumn(close, askPlay ? 2 : 1);
        buttons.Children.Add(close);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = MainStrings.T("hosts.missing", name), TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 18, Foreground = SkinPalette.Brush(SkinPalette.Txt) },
                buttons,
            },
        };
        RaidDialogFrame.Apply(dialog);
        return await dialog.ShowDialog<bool>(owner);
    }

    private static async Task HowToFixAsync(Window owner, string name, string configDir)
    {
        if (TopLevel.GetTopLevel(owner)?.Clipboard is { } clipboard)
        {
            try
            {
                await clipboard.SetTextAsync("127.0.0.1 " + name);
            }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
            {
            }
        }
        try
        {
            Directory.CreateDirectory(configDir);
            var file = Path.Combine(configDir, "hosts-fix.txt");
            await File.WriteAllTextAsync(file, MainStrings.T("hosts.steps", name), new System.Text.UTF8Encoding(true));
            await BotDialogs.OpenFileAsync(owner, file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await BotDialogs.MessageAsync(owner, e.Message);
        }
    }
}
