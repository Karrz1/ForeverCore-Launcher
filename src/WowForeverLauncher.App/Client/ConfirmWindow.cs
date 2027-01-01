using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Client;

/// <summary>
/// A modal question or notice in the original's dialog frame (the original used the system message box): the message in the framed panel,
/// the buttons at the bottom right. The closing result is true for yes; closing the window counts as no.
/// </summary>
public sealed class ConfirmWindow : SettingsFriendWindow
{
    private ConfirmWindow(string title, string message, string yes, string? no, string? other = null)
    {
        SetTitle(title);
        var text = new TextBlock
        {
            Text = message,
            FontFamily = SkinFonts.Reading,
            FontSize = 13,
            LineHeight = 18,
            TextWrapping = TextWrapping.Wrap,
            Foreground = SkinPalette.Brush(SkinPalette.Txt),
        };
        Place(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = text,
        }, 44, 198, 592, 246);

        var yesButton = Button(yes, no is null ? 548 : 340, 458, no is null ? 88 : 144, 40);
        yesButton.Click += (_, _) =>
        {
            _choice = 0;
            Close(true);
        };
        if (no is not null)
        {
            var noButton = Button(no, 492, 458, 144, 40);
            noButton.Click += (_, _) => Close(false);
        }
        if (other is not null)
        {
            var otherButton = Button(other, 188, 458, 144, 40);
            otherButton.Click += (_, _) =>
            {
                _choice = 1;
                Close(false);
            };
        }
    }

    /// <summary>True when the player answered yes; closing the window counts as no.</summary>
    public static async Task<bool> Ask(Window owner, string title, string message, string yes = "Yes", string no = "No") =>
        await new ConfirmWindow(title, message, yes, no).ShowDialog<bool>(owner);

    /// <summary>
    /// A question with two ways to say yes: 0 for <paramref name="first"/>, 1 for <paramref name="second"/>, -1 for <paramref name="cancel"/>
    /// or a closed window.
    /// </summary>
    public static async Task<int> Choose(Window owner, string title, string message, string first, string second, string cancel)
    {
        var window = new ConfirmWindow(title, message, first, cancel, second);
        await window.ShowDialog<bool>(owner);
        return window._choice;
    }

    /// <summary>A notice with one button.</summary>
    public static async Task Tell(Window owner, string title, string message, string ok = "OK") =>
        await new ConfirmWindow(title, message, ok, null).ShowDialog<bool>(owner);

    /// <summary>Shows a notice or question without an owner window; completes when it is closed. True for yes.</summary>
    public static Task<bool> AskStandalone(string title, string message, string yes, string? no)
    {
        var window = new ConfirmWindow(title, message, yes, no) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var answer = false;
        var closed = new TaskCompletionSource<bool>();
        window.Closing += (_, _) => answer = window._answer;
        window.Closed += (_, _) => closed.TrySetResult(answer);
        window.Show();
        return closed.Task;
    }

    private int _choice = -1;

    private bool _answer;

    private void Close(bool answer)
    {
        _answer = answer;
        base.Close(answer);
    }
}
