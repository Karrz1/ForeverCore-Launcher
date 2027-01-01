using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// Gives a page shown in the Night Elf page panel (Server, Settings, AI Bots: drawn at 420 x 354 and scaled up) the look of the
/// Multiplayer page: glass buttons with plain letters instead of the old bevel buttons, and see-through text boxes with a hairline.
/// Letter sizes are set so they come out like the Multiplayer page after the scaling. Safe to run again (pages add buttons later).
/// </summary>
public static class ElfPage
{
    private static readonly IBrush BoxFill = new ImmutableSolidColorBrush(Color.FromArgb(225, 27, 26, 27));
    private static readonly IBrush BoxRim = new ImmutableSolidColorBrush(Color.FromArgb(139, 151, 120, 91));

    private static readonly IBrush BoxFillHover = new ImmutableSolidColorBrush(Color.FromArgb(235, 65, 48, 39));
    private static readonly IBrush BoxRimHover = new ImmutableSolidColorBrush(Color.FromArgb(220, 221, 161, 98));
    private static readonly IBrush ListFill = new ImmutableSolidColorBrush(Color.FromRgb(30, 28, 29));
    private static readonly IBrush ItemHover = new ImmutableSolidColorBrush(Color.FromArgb(90, 154, 109, 70));
    private static readonly IBrush ItemSelected = new ImmutableSolidColorBrush(Color.FromArgb(190, 116, 73, 45));
    private static readonly IBrush Letters = Brushes.White;

    /// <summary>
    /// The dropdown's brushes come from the original look's theme (dark brown box, gold rim on hover and focus, the list in a gold
    /// frame with a brick red selected row). In the Night Elf look they are swapped, on the control itself, for the glass of the other
    /// controls: see-through box with a hairline, a dark list with a grey rim and a violet selected row. Other looks get the theme back.
    /// </summary>
    public static void GlassCombo(ComboBox box)
    {
        var keys = new (string Key, IBrush Brush)[]
        {
            ("ComboBoxBackground", BoxFill), ("ComboBoxBackgroundUnfocused", BoxFill), ("ComboBoxBackgroundFocused", BoxFill),
            ("ComboBoxBackgroundPointerOver", BoxFillHover), ("ComboBoxBackgroundPressed", BoxFillHover), ("ComboBoxBackgroundFocusedPressed", BoxFillHover),
            ("ComboBoxBorderBrush", BoxRim), ("ComboBoxBorderBrushPointerOver", BoxRimHover), ("ComboBoxBorderBrushPressed", BoxRimHover),
            ("ComboBoxBorderBrushFocused", BoxRimHover), ("ComboBoxBorderBrushFocusedPressed", BoxRimHover),
            ("ComboBoxForeground", Letters), ("ComboBoxForegroundPointerOver", Letters), ("ComboBoxForegroundPressed", Letters),
            ("ComboBoxForegroundFocused", Letters), ("ComboBoxForegroundFocusedPressed", Letters), ("ComboBoxDropDownGlyphForeground", Letters),
            ("ComboBoxDropDownBackground", ListFill), ("ComboBoxDropDownBorderBrush", SkinPalette.Brush(NightElfArt.Rim)),
            ("ComboBoxItemForeground", Letters), ("ComboBoxItemForegroundPointerOver", Letters), ("ComboBoxItemForegroundPressed", Letters),
            ("ComboBoxItemForegroundSelected", Letters), ("ComboBoxItemForegroundSelectedPointerOver", Letters), ("ComboBoxItemForegroundSelectedPressed", Letters),
            ("ComboBoxItemBackgroundPointerOver", ItemHover), ("ComboBoxItemBackgroundPressed", ItemSelected), ("ComboBoxItemBackgroundSelected", ItemSelected),
            ("ComboBoxItemBackgroundSelectedPointerOver", ItemSelected), ("ComboBoxItemBackgroundSelectedPressed", ItemSelected),
            // the generic list highlights (some theme versions use them for the rows)
            ("SystemControlHighlightListAccentLowBrush", ItemSelected), ("SystemControlHighlightListAccentMediumBrush", ItemSelected),
            ("SystemControlHighlightListAccentHighBrush", ItemSelected), ("SystemControlHighlightListLowBrush", ItemHover),
            ("SystemControlHighlightListMediumBrush", ItemHover),
        };
        // every look: the launcher's layout is the Night Elf one whatever the colours (a look changes the colours only)
        foreach (var (key, brush) in keys)
            box.Resources[key] = brush;
        box.CornerRadius = new CornerRadius(7);
    }

    /// <summary>
    /// A pop-up window (<see cref="ArtBackdrop.Popup"/>) in the main window's look: the old bevel buttons become the glass buttons of Home,
    /// text boxes, lists and dropdowns become see-through with a hairline, labels lose their outline, and the title of the old framed header
    /// becomes a plain white heading at the card's top left, like "News" on Home. Sizes and places stay, so every window keeps its layout.
    /// Safe to run again; the pop-up bases run it for controls they add later.
    /// </summary>
    /// <summary>
    /// The letter size (design pixels) of the pop-ups' glass buttons: 8.5 pt. 10 pt was too big and too in your face next to the text of
    /// the window (21 Nov 2026); the rest of the text stays.
    /// </summary>
    public static readonly double PopupButtonText = SkinFonts.Px(8.5);

    public static void RestylePopup(Control root)
    {
        foreach (var control in root.GetSelfAndLogicalDescendants().OfType<Control>())
        {
            switch (control)
            {
                case FButton { Kind: BtnKind.Small } button:
                    button.Kind = BtnKind.Rune;
                    button.RuneTextMax = PopupButtonText;
                    break;
                case FButton { Kind: BtnKind.Rune } button:
                    button.RuneTextMax = PopupButtonText;
                    break;
                case ComboBox combo:
                    GlassCombo(combo);
                    break;
                case TextBox box:
                    box.Background = BoxFill;
                    box.BorderBrush = BoxRim;
                    box.BorderThickness = new Thickness(1);
                    box.CornerRadius = new CornerRadius(3.5);
                    break;
                case ListBox list:
                    list.Background = BoxFill;
                    list.BorderBrush = BoxRim;
                    list.BorderThickness = new Thickness(1);
                    list.CornerRadius = new CornerRadius(3.5);
                    break;
                case PanelHeader title:
                    title.Outlined = false;
                    title.Color = Colors.White;
                    title.PointSize = Math.Max(title.PointSize, 12.5);
                    break;
                case OutlineText text:
                    text.Outlined = false;
                    break;
            }
        }
    }

    /// <param name="scale">How much the page is scaled up on the screen.</param>
    public static void Restyle(Control page, double scale)
    {
        // every look, not only Night Elf: the pages sit in the Night Elf page panel whatever the colours, and a page restyled
        // for one look and not the other changed its letters and their size when the player switched looks (0.1.37)
        if (scale <= 0)
            return;
        var letters = 13 / scale;   // like the Multiplayer page's 13 px text
        foreach (var control in page.GetSelfAndLogicalDescendants().OfType<Control>())
        {
            switch (control)
            {
                case FButton { Kind: BtnKind.Small } button:
                    button.Kind = BtnKind.Rune;
                    button.RuneTextMax = letters;
                    break;
                case FButton { Kind: BtnKind.Rune } button:
                    button.RuneTextMax = letters;
                    break;
                case ComboBox combo:
                    GlassCombo(combo);
                    combo.FontSize = Math.Min(combo.FontSize, letters);
                    break;
                case TextBox box:
                    box.Background = BoxFill;
                    box.BorderBrush = BoxRim;
                    box.BorderThickness = new Thickness(1 / scale);
                    box.CornerRadius = new CornerRadius(3.5 / scale);
                    if (box.FontFamily != SkinFonts.Mono)
                        box.FontFamily = SkinFonts.Reading;
                    box.FontSize = Math.Min(box.FontSize, letters);
                    box.Padding = new Thickness(6 / scale, 4 / scale);
                    break;
                case OutlineText text:
                    text.PointSize = Math.Min(text.PointSize, (text.Kind == FontKind.Head ? 14.5 : 11.0) / scale);
                    text.Outlined = false;
                    break;
                case TextBlock block:
                    block.FontSize = Math.Min(block.FontSize, letters);
                    break;
            }
        }
    }
}
