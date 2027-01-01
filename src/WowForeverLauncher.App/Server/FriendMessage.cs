using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Server;

/// <summary>The original's message boxes (MessageBox.Show with OK or Yes/No) in the skin: dark window, wrapped text, skin buttons.</summary>
public static class FriendMessage
{
    /// <summary>Shows <paramref name="text"/> with an OK button.</summary>
    public static async Task Info(Window owner, string text, string? title = null)
        => await Show(owner, text, title, [("OK", true)]);

    /// <summary>Asks a question; true when the player pressed <paramref name="yes"/> (the default: Yes), false for No or closing the window.</summary>
    public static async Task<bool> Ask(Window owner, string text, string? title = null, string? yes = null, string? no = null)
        => await Show(owner, text, title, [(yes ?? ServerStrings.T("yes"), true), (no ?? ServerStrings.T("no"), false)]);

    /// <summary>The background of the plain message boxes: the dark of the pop-ups' card.</summary>
    internal static readonly Color PopupDark = Color.FromRgb(16, 15, 21);

    /// <summary>The UI tests answer here instead of a dialog (true = OK / Yes); every text shown is passed to it.</summary>
    internal static Func<string, bool>? TestAnswer { get; set; }

    private static async Task<bool> Show(Window owner, string text, string? title, (string Label, bool Result)[] choices)
    {
        if (TestAnswer is { } answer)
            return answer(text);
        var dialog = new Window
        {
            Title = title ?? Localizer.Current.T("app"),
            Width = 470,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = SkinFonts.Ui,
            // the pop-ups' look: the dark of Home's cards, glass buttons
            Background = SkinPalette.Brush(PopupDark),
        };
        NoWhiteFlash.Attach(dialog);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var (label, result) in choices)
        {
            var button = new FButton { Text = label, Width = 100, Height = 34, Kind = BtnKind.Rune, RuneTextMax = ElfPage.PopupButtonText };
            button.Click += (_, _) => dialog.Close(result);
            buttons.Children.Add(button);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new ScrollViewer
                {
                    MaxHeight = 420,
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 18, Foreground = SkinPalette.Brush(SkinPalette.Txt) },
                },
                buttons,
            },
        };
        RaidDialogFrame.Apply(dialog);
        return await dialog.ShowDialog<bool>(owner);
    }
}
