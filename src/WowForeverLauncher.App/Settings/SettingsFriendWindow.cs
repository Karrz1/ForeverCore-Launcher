using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Settings;

/// <summary>
/// The original's FriendFrame, in the main window's look since 0.1.39 (<see cref="ArtBackdrop.Popup"/>): 680 x 520, the main window's picture
/// across the top, a draggable header, minimize and close buttons, the dialog's title as the heading of its dark card, and a design-size <see cref="Page"/> on which the dialog places its controls at the original's
/// coordinates (the window scales them). Used by the bot, game settings, realm type and untested builds windows and the confirm dialog.
/// </summary>
public abstract class SettingsFriendWindow : ForeverWindow
{
    public const double PageWidth = 680, PageHeight = 520;

    private readonly PanelHeader _title = new() { Outlined = false, PointSize = 16 };

    protected SettingsFriendWindow()
    {
        ArtName = "setup";
        DesignWidth = PageWidth;
        // the form keeps its 680 x 520 coordinates; RaidDialogFrame shows it under a short header, without the empty top
        DesignHeight = RaidDialogFrame.DialogHeight;
        DragHeight = RaidDialogFrame.HeaderHeight;
        FontFamily = SkinFonts.Reading;
        ShowLogo = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Page = new Canvas { Width = PageWidth, Height = PageHeight };
        Content = RaidDialogFrame.CompactPage(Page);
        Place(_title, 24, RaidDialogFrame.ContentShift + 14);
        // controls a window adds after it opened get the pop-up look too (ForeverWindow restyles the rest when it shows)
        Page.Children.CollectionChanged += (_, e) =>
        {
            if (IsVisible && e.NewItems is { } added)
                foreach (var control in added.OfType<Control>())
                    ElfPage.RestylePopup(control);
        };
    }

    /// <summary>The design-size canvas; coordinates are the original's.</summary>
    protected Canvas Page { get; }

    /// <summary>Sets the title of the window and the heading at the top left of its card.</summary>
    protected void SetTitle(string title)
    {
        Title = title;
        _title.Text = title;
    }

    protected T Place<T>(T control, double x, double y, double width = double.NaN, double height = double.NaN) where T : Control
    {
        Canvas.SetLeft(control, x);
        Canvas.SetTop(control, y);
        if (!double.IsNaN(width))
            control.Width = width;
        if (!double.IsNaN(height))
            control.Height = height;
        Page.Children.Add(control);
        return control;
    }

    /// <summary>An outlined label of the original's Skin.Text: <paramref name="points"/> is the font size in points (9 and 10 for the Ui font).</summary>
    protected FitText Label(double x, double y, double width, double height, double points, Color color, string text = "", TextAlignment align = TextAlignment.Left, bool centerVertically = false)
        => Place(new FitText(width, height, points, 0) { Text = text, Color = color, Align = align, CenterVertically = centerVertically }, x, y);

    /// <summary>The blue or red small button of the original (BtnKind.Small).</summary>
    protected FButton Button(string text, double x, double y, double width, double height)
        => Place(new FButton { Text = text }, x, y, width, height);

    /// <summary>The original's FriendFrame.Box: a dark text box in the skin's Ui font.</summary>
    protected TextBox Box(double x, double y, double width, double height, double points, bool readOnly = false)
        => Place(new TextBox
        {
            IsReadOnly = readOnly,
            FontFamily = SkinFonts.Reading,
            FontWeight = FontWeight.Normal,
            FontSize = SkinFonts.Px(points),
            Background = SkinPalette.Brush(SkinPalette.PanelMid),
            Foreground = SkinPalette.Brush(SkinPalette.Txt),
            CornerRadius = new CornerRadius(7),
            MinHeight = height,
            Padding = new Thickness(7, 0),
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        }, x, y, width, height);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
