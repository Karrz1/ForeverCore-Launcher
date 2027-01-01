using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// The original's FriendFrame, in the main window's look since 0.1.39 (<see cref="ArtBackdrop.Popup"/>): a 680 x 520 window with the main
/// window's picture across the top, the draggable header, minimize and close buttons, and the window's title as the heading of its dark
/// card. Everything on it is placed at the original's design coordinates through the helpers below (the
/// Canvas <see cref="Page"/>); the content area of the frame is x 44..636, y 190..440, the button row sits at y 458.
/// </summary>
public abstract class ServerFriendWindow : ForeverWindow
{
    public const double FrameWidth = 680, FrameHeight = 520;

    private readonly PanelHeader _title = new() { Kind = FontKind.Head, Outlined = false, PointSize = 16, Color = SkinPalette.Gold };

    protected override Type StyleKeyOverride => typeof(ForeverWindow);

    protected ServerFriendWindow()
    {
        DesignWidth = FrameWidth;
        // the form keeps its 680 x 520 coordinates; RaidDialogFrame shows it under a short header, without the empty top
        DesignHeight = RaidDialogFrame.DialogHeight;
        DragHeight = RaidDialogFrame.HeaderHeight;
        FontFamily = SkinFonts.Reading;
        ArtName = "setup";
        ShowLogo = false;
        ShowInTaskbar = false;
        Page = new Canvas { Width = FrameWidth, Height = FrameHeight };
        Canvas.SetLeft(_title, 24);
        Canvas.SetTop(_title, RaidDialogFrame.ContentShift + 14);
        Page.Children.Add(_title);
        Content = RaidDialogFrame.CompactPage(Page);
        // controls a window adds after it opened get the pop-up look too (ForeverWindow restyles the rest when it shows)
        Page.Children.CollectionChanged += (_, e) =>
        {
            if (IsVisible && e.NewItems is { } added)
                foreach (var control in added.OfType<Control>())
                    ElfPage.RestylePopup(control);
        };
    }

    /// <summary>The canvas at design size everything is added to.</summary>
    protected Canvas Page { get; }

    /// <summary>The heading at the top left of the card; also the window's title.</summary>
    public string FrameTitle
    {
        get => Title ?? "";
        set
        {
            Title = value;
            _title.Text = value;
        }
    }

    // ---- control helpers ------------------------------------------------------------------------------------------------------

    /// <summary>A blue or red skin button (the original's Mk()).</summary>
    protected FButton AddButton(string text, double x, double y, double w, double h, EventHandler<Avalonia.Interactivity.RoutedEventArgs>? click = null)
    {
        var button = new FButton { Text = text, Width = w, Height = h };
        if (click is not null)
            button.Click += click;
        Place(button, x, y);
        return button;
    }

    /// <summary>The original's Box(): a text box with a thin border on the dark panel colour, Segoe UI <paramref name="points"/> pt (11 by default).</summary>
    protected TextBox AddBox(double x, double y, double w, double h, bool readOnly = false, double points = 11, bool mono = false, bool multiline = false)
    {
        var box = new TextBox
        {
            Width = w,
            Height = h,
            IsReadOnly = readOnly,
            FontFamily = mono ? SkinFonts.Mono : SkinFonts.Reading,
            FontSize = SkinFonts.Px(points),
            Padding = new Thickness(3, 1),
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            CornerRadius = new CornerRadius(7),
            MinHeight = 0,
            Background = SkinPalette.Brush(SkinPalette.PanelMid),
            Foreground = SkinPalette.Brush(SkinPalette.Txt),
        };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
        }
        Place(box, x, y);
        return box;
    }

    /// <summary>An outlined label (the original's Skin.Text): <paramref name="points"/> pt in the Label font (semibold), wrapped in the box when it has a size.</summary>
    protected OutlineText AddText(string text, double x, double y, double w = double.NaN, double h = double.NaN, double points = 9, Color? color = null,
        FontKind kind = FontKind.Label, TextAlignment align = TextAlignment.Left)
    {
        var label = new OutlineText { Text = text, PointSize = points, Outlined = false, Color = color ?? SkinPalette.Txt, Kind = kind, Align = align };
        if (!double.IsNaN(w))
            label.Width = w;
        if (!double.IsNaN(h))
            label.Height = h;
        Place(label, x, y);
        return label;
    }

    /// <summary>The big white status line of a form (Head 13 pt at 44, 198, 592 wide).</summary>
    protected OutlineText AddStatusLine(string text = "") => AddText(text, 44, 198, 592, 26, 13, Colors.White, FontKind.Head);

    protected void Place(Control control, double x, double y)
    {
        Canvas.SetLeft(control, x);
        Canvas.SetTop(control, y);
        Page.Children.Add(control);
    }
}
