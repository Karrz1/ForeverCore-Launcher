using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;

namespace WowForeverLauncher.App.Skin;

/// <summary>The kinds of the original's custom button (BtnKind).</summary>
public enum BtnKind
{
    /// <summary>A tab of the left column: framed square with an icon and a label (art.tabs, art.icons).</summary>
    Nav,
    /// <summary>The blue or red 9-sliced button (art.btn_blue, art.btn_red).</summary>
    Small,
    /// <summary>The big PLAY button with a caption under its label (art.play_blue, art.play_red).</summary>
    Play,
    /// <summary>A minimize or close button of the window chrome (art.winbtns).</summary>
    Win,
    /// <summary>An entry of the menu bar: the label in white, the open page underlined.</summary>
    TopNav,
    /// <summary>A flat rounded button of the ForeverCore layout (PLAY, its settings gear, small actions).</summary>
    Bar,
    /// <summary>A menu entry of the Night Elf design: line icon and bold label; the open page has the moving light under it.</summary>
    ElfTab,
    /// <summary>The Night Elf PLAY face: teal lacquer in a champagne rim, play mark and label; with <see cref="FButton.Gear"/> the gear half.</summary>
    ElfPlay,
    /// <summary>A small glass button of the Night Elf cards (the realm card's + / -, Start / Stop).</summary>
    Rune,
}

/// <summary>Which window chrome button a <see cref="BtnKind.Win"/> button is.</summary>
public enum WinGlyph { Close, Minimize }

/// <summary>
/// The original's FButton: a button painted from the art sheets, with normal, hover, pressed/selected and disabled looks. Everything is drawn
/// at design size (the window scales it), so a button is positioned and sized exactly like the original's.
/// </summary>
public class FButton : Control
{
    public static readonly StyledProperty<BtnKind> KindProperty = AvaloniaProperty.Register<FButton, BtnKind>(nameof(Kind), BtnKind.Small);
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<FButton, string?>(nameof(Text), "");
    /// <summary>Second line of a <see cref="BtnKind.Play"/> button.</summary>
    public static readonly StyledProperty<string?> SubProperty = AvaloniaProperty.Register<FButton, string?>(nameof(Sub), "");
    /// <summary>Which icon of art.icons a <see cref="BtnKind.Nav"/> button shows (0 scroll, 1 board, 2 globe, 3 gear, 4 chat).</summary>
    public static readonly StyledProperty<int> IconProperty = AvaloniaProperty.Register<FButton, int>(nameof(Icon));
    public static readonly StyledProperty<bool> IsSelectedProperty = AvaloniaProperty.Register<FButton, bool>(nameof(IsSelected));
    public static readonly StyledProperty<WinGlyph> GlyphProperty = AvaloniaProperty.Register<FButton, WinGlyph>(nameof(Glyph));

    /// <summary>Which line icon an <see cref="BtnKind.ElfTab"/> shows (see <see cref="NightElfArt.Glyph"/>).</summary>
    public static readonly StyledProperty<string?> IconNameProperty = AvaloniaProperty.Register<FButton, string?>(nameof(IconName));
    /// <summary>An <see cref="BtnKind.ElfPlay"/> button that is the gear half of the face.</summary>
    public static readonly StyledProperty<bool> GearProperty = AvaloniaProperty.Register<FButton, bool>(nameof(Gear));
    /// <summary>A small down arrow at the right end (Small and Rune buttons): the button opens a list, like the server picker's arrow.</summary>
    public static readonly StyledProperty<bool> DropDownProperty = AvaloniaProperty.Register<FButton, bool>(nameof(DropDown));
    /// <summary>For <see cref="BtnKind.ElfPlay"/>: where the shared face starts (left of this button when negative) and how wide it is.</summary>
    public static readonly StyledProperty<double> FaceOffsetProperty = AvaloniaProperty.Register<FButton, double>(nameof(FaceOffset));
    public static readonly StyledProperty<double> FaceWidthProperty = AvaloniaProperty.Register<FButton, double>(nameof(FaceWidth));

    public static readonly RoutedEvent<RoutedEventArgs> ClickEvent = RoutedEvent.Register<FButton, RoutedEventArgs>(nameof(Click), RoutingStrategies.Bubble);

    private bool _hover, _down, _keyboardFocus;
    private double _runeTextMax = 14;

    /// <summary>The largest letter size (pixels) of a <see cref="BtnKind.Rune"/> button; smaller inside a page that is scaled up.</summary>
    public double RuneTextMax
    {
        get => _runeTextMax;
        set
        {
            _runeTextMax = value;
            InvalidateVisual();
        }
    }

    static FButton()
    {
        AffectsRender<FButton>(KindProperty, TextProperty, SubProperty, IconProperty, IsSelectedProperty, GlyphProperty, IsEnabledProperty,
            IconNameProperty, GearProperty, FaceOffsetProperty, FaceWidthProperty, DropDownProperty);
        FocusableProperty.OverrideDefaultValue<FButton>(true);
        CursorProperty.OverrideDefaultValue<FButton>(new Cursor(StandardCursorType.Hand));
    }

    public FButton()
    {
        SkinPalette.Changed += OnSkinChanged;
    }

    private void OnSkinChanged() => InvalidateVisual();

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SkinPalette.Changed -= OnSkinChanged;
        _attached = false;
        UpdateTicking();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SkinPalette.Changed -= OnSkinChanged;
        SkinPalette.Changed += OnSkinChanged;
        _attached = true;
        UpdateTicking();
    }

    private bool _attached, _ticking;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSelectedProperty || change.Property == KindProperty || change.Property == IsVisibleProperty || change.Property == IsEnabledProperty)
            UpdateTicking();
    }

    /// <summary>The open page's menu entry redraws with the shared clock so its light moves; every other button stays still.</summary>
    private void UpdateTicking()
    {
        // the selected tab's halo breathes, and PLAY eases into its hover and press states
        var want = _attached && IsVisible && ((IsSelected && Kind == BtnKind.ElfTab) || (IsEnabled && Kind == BtnKind.ElfPlay));
        if (want == _ticking)
            return;
        _ticking = want;
        if (want)
        {
            ElfClock.Tick += OnClockTick;
            ElfClock.Join();
        }
        else
        {
            ElfClock.Tick -= OnClockTick;
            ElfClock.Leave();
        }
    }

    private void OnClockTick() => InvalidateVisual();

    public BtnKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? Sub { get => GetValue(SubProperty); set => SetValue(SubProperty, value); }
    public int Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public bool IsSelected { get => GetValue(IsSelectedProperty); set => SetValue(IsSelectedProperty, value); }
    public WinGlyph Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string? IconName { get => GetValue(IconNameProperty); set => SetValue(IconNameProperty, value); }
    public bool Gear { get => GetValue(GearProperty); set => SetValue(GearProperty, value); }
    public bool DropDown { get => GetValue(DropDownProperty); set => SetValue(DropDownProperty, value); }
    public double FaceOffset { get => GetValue(FaceOffsetProperty); set => SetValue(FaceOffsetProperty, value); }
    public double FaceWidth { get => GetValue(FaceWidthProperty); set => SetValue(FaceWidthProperty, value); }

    public event EventHandler<RoutedEventArgs>? Click { add => AddHandler(ClickEvent, value); remove => RemoveHandler(ClickEvent, value); }

    /// <summary>0 normal, 1 hover, 2 pressed or selected, 3 disabled; the state numbers of the small and play sheets.</summary>
    public int State
    {
        get
        {
            if (!IsEnabled)
                return 3;
            if (_down)
                return 2;
            if (!_hover && !IsSelected)
                return 0;
            return !IsSelected || _hover ? 1 : 2;
        }
    }

    public void PerformClick()
    {
        if (IsEnabled)
            RaiseEvent(new RoutedEventArgs(ClickEvent, this));
    }

    // ---- input ----------------------------------------------------------------------------------------------------------------

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        _hover = true;
        InvalidateVisual();
        base.OnPointerEntered(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        _hover = false;
        _down = false;
        InvalidateVisual();
        base.OnPointerExited(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _down = true;
        _keyboardFocus = false;
        Focus();
        InvalidateVisual();
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_down)
            return;
        _down = false;
        e.Pointer.Capture(null);
        InvalidateVisual();
        if (new Rect(Bounds.Size).Contains(e.GetPosition(this)))
            PerformClick();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _down = false;
        InvalidateVisual();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsEnabled && e.Key is Key.Space or Key.Enter)
        {
            PerformClick();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        _keyboardFocus = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        InvalidateVisual();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        _keyboardFocus = false;
        InvalidateVisual();
        base.OnLostFocus(e);
    }

    // ---- painting -------------------------------------------------------------------------------------------------------------

    public override void Render(DrawingContext context)
    {
        // the whole rectangle takes clicks, also where the art is transparent
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        switch (Kind)
        {
            case BtnKind.Play: PaintPlay(context); break;
            case BtnKind.Nav: PaintNav(context); break;
            case BtnKind.Win: PaintWin(context); break;
            case BtnKind.TopNav: PaintTopNav(context); break;
            case BtnKind.Bar: PaintBar(context); break;
            case BtnKind.ElfTab: PaintElfTab(context); break;
            case BtnKind.ElfPlay: PaintElfPlay(context); break;
            case BtnKind.Rune: PaintRune(context); break;
            default: PaintRune(context); break;
        }
        if (Kind == BtnKind.ElfTab && DropDown)
            return;
        if (IsFocused && _keyboardFocus && Kind is BtnKind.ElfTab or BtnKind.ElfPlay)
        {
            var width = Math.Max(8, Math.Min(29, W / 3));
            context.DrawRectangle(Brushes.White, null, new Rect((W - width) / 2, H - (Kind == BtnKind.ElfTab ? 9 : 5), width, 1));
        }
        else if (IsFocused && _keyboardFocus && Kind != BtnKind.Win)
        {
            var pen = new Pen(new ImmutableSolidColorBrush(Color.FromArgb(160, SkinPalette.Gold.R, SkinPalette.Gold.G, SkinPalette.Gold.B)), 1, DashStyle.Dot);
            context.DrawRectangle(null, pen, new Rect(4.5, 4.5, Bounds.Width - 9, Bounds.Height - 9));
        }
    }

    private double W => Bounds.Width;
    private double H => Bounds.Height;

    /// <summary>The largest Ui font size, from <paramref name="points"/> down to 6.5 in half points, whose text fits <paramref name="width"/>.</summary>
    private static double FittingPoints(string text, double points, double width)
    {
        for (var size = points; size > 6.5; size -= 0.5)
        {
            if (text.Length == 0 || SkinText.Measure(text, SkinFonts.Label, SkinFonts.Px(size)) <= width)
                return size;
        }
        return 6.5;
    }

    private void PaintSmall(DrawingContext dc)
    {
        var state = State;
        var box = new Rect(0, 0, W, H);
        if (ArtSheet.Pic(SkinPalette.ButtonPic) is { } sheet)
            ArtSheet.Nine(dc, sheet, ArtSheet.ButtonState(state), box);
        else
            dc.DrawRectangle(new ImmutableSolidColorBrush(state == 3 ? Color.FromRgb(60, 56, 52) : Color.FromRgb(140, 24, 12)), null, box);

        if (IsSelected)
            dc.DrawRectangle(null, new Pen(new ImmutableSolidColorBrush(Color.FromArgb(220, 255, 214, 90)), 1.6), new Rect(3.5, 3.5, W - 8, H - 8));

        var color = state == 3 ? Color.FromRgb(196, 190, 182)
            : state == 1 || IsSelected ? Colors.White : Color.FromRgb(255, 238, 196);
        var text = Text ?? "";
        var arrow = DropDown ? DropArrowSpace : 0;
        var points = FittingPoints(text, 10.5, W - 14 - arrow);
        SkinText.Draw(dc, text, SkinFonts.Label, SkinFonts.Px(points), color, new Rect(0, state != 2 ? 1 : 2, W - arrow, H), TextAlignment.Center, centerVertically: true, wrap: false);
        if (DropDown)
            DrawDropArrow(dc, color, state != 2 ? 1 : 2);
    }

    private const double DropArrowSpace = 16;

    /// <summary>The down arrow of a <see cref="DropDown"/> button: a small open chevron near the right end, as on the server picker.</summary>
    private void DrawDropArrow(DrawingContext dc, Color color, double shift)
    {
        var x = W - 12;
        var y = H * .5 + shift * .5;
        var half = Math.Max(3.5, Math.Min(5, H * .15));
        var chevron = new StreamGeometry();
        using (var g = chevron.Open())
        {
            g.BeginFigure(new Point(x - half, y - half * .5), false);
            g.LineTo(new Point(x, y + half * .5));
            g.LineTo(new Point(x + half, y - half * .5));
            g.EndFigure(false);
        }
        dc.DrawGeometry(null, new Pen(new ImmutableSolidColorBrush(color), 1.5, null, PenLineCap.Round, PenLineJoin.Round), chevron);
    }

    // drawn minimize and close marks on a glass square under the pointer
    private void PaintWin(DrawingContext dc)
    {
        if (_hover || _down)
            NightElfArt.Glass(dc, new Rect(0, 0, W, H), true, true);
        var pen = new Pen(Brushes.White, 1.35);
        var c = new Point(W / 2, H / 2);
        if (Glyph == WinGlyph.Minimize)
            dc.DrawLine(pen, new Point(c.X - 4, c.Y + 2), new Point(c.X + 4, c.Y + 2));
        else
        {
            dc.DrawLine(pen, new Point(c.X - 4, c.Y - 4), new Point(c.X + 4, c.Y + 4));
            dc.DrawLine(pen, new Point(c.X + 4, c.Y - 4), new Point(c.X - 4, c.Y + 4));
        }
    }

    private void PaintNav(DrawingContext dc)
    {
        var state = IsSelected ? 2 : _hover ? 1 : 0;
        if (ArtSheet.Pic("tabs") is { } tabs)
            dc.DrawImage(tabs, ArtSheet.TabState(state), new Rect(0, 0, W, H));
        if (ArtSheet.Pic("icons") is { } icons)
            dc.DrawImage(icons, ArtSheet.Icon(Icon), new Rect((int)(W / 2) - 17, 10, 34, 34));
        SkinText.Draw(dc, (Text ?? "").ToUpperInvariant(), SkinFonts.Head, SkinFonts.Px(9), IsSelected ? Colors.White : SkinPalette.Gold,
            new Rect(0, H - 28, W, 18), TextAlignment.Center, centerVertically: true, wrap: false);
    }

    private void PaintTopNav(DrawingContext dc)
    {
        var lit = IsSelected || _hover || IsKeyboardFocusWithin;
        if (lit)
        {
            var tint = Color.Parse(_down ? "#995D3524" : IsSelected ? "#73543C29" : "#61483A31");
            dc.DrawRectangle(SkinPalette.Brush(tint), null, new RoundedRect(new Rect(2, 2, W - 4, H - 4), 6));
        }
        var text = Text ?? "";
        var face = IsSelected ? SkinFonts.Head : SkinFonts.Label;
        var size = SkinFonts.Px(FittingPoints(text, 9.5, W - 8));
        var color = !IsEnabled ? Color.FromRgb(120, 114, 132) : lit ? Colors.White : Color.FromRgb(200, 194, 214);
        SkinText.Draw(dc, text, face, size, color, new Rect(0, 0, W, H), TextAlignment.Center, centerVertically: true, wrap: false, outline: false);
        if (IsSelected)
        {
            var width = Math.Min(W - 8, SkinText.Measure(text, face, size) + 6);
            dc.DrawRectangle(Brushes.White, null, new Rect((W - width) / 2, H - 6, width, 2));
        }
    }

    /// <summary>"Accent": PLAY's teal; otherwise a dark violet plate. Hover lightens, disabled greys.</summary>
    public static readonly StyledProperty<bool> AccentProperty = AvaloniaProperty.Register<FButton, bool>(nameof(Accent));

    public bool Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private void PaintBar(DrawingContext dc)
    {
        var state = State;
        Color top, bottom, edge;
        if (state == 3)
            (top, bottom, edge) = (Color.FromRgb(46, 44, 52), Color.FromRgb(36, 34, 42), Color.FromRgb(70, 66, 80));
        else if (Accent)
            (top, bottom, edge) = state == 1 ? (Color.FromRgb(40, 120, 132), Color.FromRgb(24, 86, 98), Color.FromRgb(120, 200, 210))
                : (Color.FromRgb(30, 100, 112), Color.FromRgb(18, 70, 82), Color.FromRgb(90, 170, 182));
        else
            (top, bottom, edge) = state == 1 || IsSelected ? (Color.FromRgb(70, 54, 104), Color.FromRgb(48, 36, 76), Color.FromRgb(200, 184, 240))
                : (Color.FromRgb(44, 36, 64), Color.FromRgb(30, 24, 46), Color.FromRgb(120, 106, 160));
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) },
        };
        var shift = state == 2 ? 1 : 0;
        dc.DrawRectangle(brush, new Pen(new ImmutableSolidColorBrush(edge), 1), new RoundedRect(new Rect(0.5, 0.5 + shift, W - 1, H - 1), 5));
        var text = Text ?? "";
        var points = FittingPoints(text, Accent ? 13 : 9.5, W - 12);
        var color = state == 3 ? Color.FromRgb(150, 146, 160) : Colors.White;
        SkinText.Draw(dc, text, Accent ? SkinFonts.Head : SkinFonts.Label, SkinFonts.Px(points), color, new Rect(0, shift, W, H),
            TextAlignment.Center, centerVertically: true, wrap: false, outline: false);
    }

    /// <summary>
    /// <paramref name="text"/> as one line, or as two split at the last space that lets the first line fit <paramref name="width"/>
    /// (no fitting space: split at the middle space).
    /// </summary>
    private static List<string> SplitToFit(string text, Typeface face, double size, double width)
    {
        if (SkinText.Measure(text, face, size) <= width)
            return [text];
        var spaces = new List<int>();
        for (var i = 0; i < text.Length; i++)
            if (text[i] == ' ')
                spaces.Add(i);
        if (spaces.Count == 0)
            return [text];
        var cut = spaces[spaces.Count / 2];
        for (var k = spaces.Count - 1; k >= 0; k--)
        {
            if (SkinText.Measure(text[..spaces[k]], face, size) <= width)
            {
                cut = spaces[k];
                break;
            }
        }
        return [text[..cut], text[(cut + 1)..]];
    }

    /// <summary>Largest pixel size from <paramref name="pixels"/> down to 9 whose bold text fits <paramref name="width"/>.</summary>
    private static double FittingPixels(string text, double pixels, double width, Typeface? face = null)
    {
        for (var size = pixels; size > 9; size -= 0.5)
        {
            if (text.Length == 0 || SkinText.Measure(text, face ?? SkinFonts.Head, size) <= width)
                return size;
        }
        return 9;
    }

    /// <summary>A line icon on the left of a Home link (Change realm, Join a friend, Host for friends); null for the other buttons.</summary>
    public Geometry? LinkGlyph { get; set; }

    /// <summary>The toolbar's letter size, set by the main window so all seven tabs fit in the chosen language.</summary>
    public double ToolbarTextSize { get; set; } = 16;

    // Every toolbar glyph uses the same 20-unit artboard and optical baseline.
    private static readonly Dictionary<string, Geometry> ToolbarGlyphs = new(StringComparer.Ordinal)
    {
        ["Home"] = Geometry.Parse("M2 9L10 2.5L18 9 M4.5 8V17H8.5V12H11.5V17H15.5V8"),
        ["News"] = Geometry.Parse("M2.5 4.5Q6.5 3.3 10 6Q13.5 3.3 17.5 4.5V15Q13.5 14 10 16.7Q6.5 14 2.5 15Z M10 6V16.7"),
        ["Patch Notes"] = Geometry.Parse("M5 2.5H12L15.5 6V17.5H5Z M11.8 2.8V6.5H15.3 M7.7 10H12.8 M7.7 13H11.8"),
        ["Server"] = Geometry.Parse("M3 3.5H17V8.5H3Z M3 11.5H17V16.5H3Z M5.5 6H7 M5.5 14H7"),
        ["Multiplayer"] = Geometry.Parse("M10.8 6.4A2.8 2.8 0 1 1 5.2 6.4A2.8 2.8 0 1 1 10.8 6.4Z M2 16Q2.3 11.6 8 11.6Q13.7 11.6 14 16 M13 4.2Q16 4.5 15.9 7Q15.8 8.5 14.5 9.2 M15 11.5Q17.7 12.2 18 15"),
        ["Bots"] = Geometry.Parse("M5 6H15Q17 6 17 8V14.5Q17 16.5 15 16.5H5Q3 16.5 3 14.5V8Q3 6 5 6Z M10 6V2.5 M8.5 2.5H11.5 M7 10V11 M13 10V11 M8.5 13.5H11.5"),
        ["Settings"] = Geometry.Parse("M2.5 5H6 M10 5H17.5 M6 3.3H10V6.7H6Z M2.5 10H12 M15.5 10H17.5 M12 8.3H15.5V11.7H12Z M2.5 15H4.5 M8.5 15H17.5 M4.5 13.3H8.5V16.7H4.5Z"),
    };

    private static readonly IBrush ToolbarHalo = new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.Parse("#B7F1B06B"), 0), new GradientStop(Color.Parse("#65C58345"), .45), new GradientStop(Color.Parse("#00C58345"), 1) },
    };

    private static readonly RadialGradientBrush LanguageShine = new()
    {
        GradientStops = { new GradientStop(Color.Parse("#FFFFE8AD"), 0), new GradientStop(Color.Parse("#D8D7A165"), .48), new GradientStop(Color.Parse("#00D7A165"), 1) },
    };

    private static readonly Typeface MenuFace = new(SkinFonts.Display, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface PlayFace = new(new FontFamily("Segoe UI"), FontStyle.Normal, FontWeight.Bold);

    /// <summary>
    /// The toolbar tabs (icon and capitals, a breathing halo on the selected one), the language button (its name, a small arrow and a
    /// glow under it), plain text tabs, and Home's link rows (<see cref="LinkGlyph"/>).
    /// </summary>
    private void PaintElfTab(DrawingContext dc)
    {
        var lit = IsSelected || _hover || (_keyboardFocus && IsFocused);
        if (LinkGlyph is { } glyph)
        {
            var linkInk = Color.Parse(!IsEnabled ? "#88837C" : lit ? "#FFE0AC" : "#EEE0CA");
            var caption = (Text ?? "").ToUpperInvariant();
            var captionPixels = FittingPixels(caption, 14, W - 27, MenuFace);
            var pen = new Pen(SkinPalette.Brush(linkInk), 1.35, null, PenLineCap.Round, PenLineJoin.Round);
            using (dc.PushTransform(Matrix.CreateTranslation(3, (H - 16) / 2)))
                dc.DrawGeometry(null, pen, glyph);
            SkinText.Draw(dc, caption, MenuFace, captionPixels, linkInk, new Rect(23, 0, W - 23, H), TextAlignment.Left, true, false, false);
            if (_keyboardFocus && IsFocused)
                dc.DrawRectangle(null, new Pen(SkinPalette.Brush(linkInk), 1), new RoundedRect(new Rect(1, 1, W - 2, H - 2), 4));
            return;
        }

        if (DropDown)
        {
            var name = Text ?? "";
            var nameSize = FittingPixels(name, 16, W - 22, MenuFace);
            var nameWidth = SkinText.Measure(name, MenuFace, nameSize);
            var nameLeft = (W - nameWidth - 14) * .5;
            var nameInk = Color.Parse(lit ? "#FFF0CE" : "#E9D7BA");
            SkinText.Draw(dc, name, MenuFace, nameSize, nameInk, new Rect(nameLeft, -1, nameWidth + 1, H), TextAlignment.Center, true, false, false);
            var pen = new Pen(SkinPalette.Brush(nameInk), 1.3, null, PenLineCap.Round, PenLineJoin.Round);
            var tip = nameLeft + nameWidth + 8;
            dc.DrawLine(pen, new Point(tip - 3, H * .48), new Point(tip, H * .59));
            dc.DrawLine(pen, new Point(tip, H * .59), new Point(tip + 3, H * .48));
            using (dc.PushOpacity(lit ? 1 : .82))
                dc.DrawEllipse(LanguageShine, null, new Point(nameLeft + nameWidth * .5, H - 2.5), nameWidth * .56, 2);
            return;
        }

        if (string.IsNullOrEmpty(IconName))
        {
            var label = Text ?? "";
            var labelInk = Color.Parse(IsSelected ? "#FFE6B7" : lit ? "#E5C8A5" : "#CDC1B3");
            SkinText.Draw(dc, label, MenuFace, 15, labelInk, new Rect(0, 0, W, H), TextAlignment.Center, true, false, false);
            if (IsSelected)
            {
                var radius = SkinText.Measure(label, MenuFace, 15) * .5 + 3;
                var glow = new RadialGradientBrush
                {
                    GradientStops = { new GradientStop(Color.Parse("#FFF9D9"), 0), new GradientStop(Color.Parse("#DFDFA66A"), .46), new GradientStop(Color.Parse("#00DFA66A"), 1) },
                };
                dc.DrawEllipse(glow, null, new Point(W * .5, H - 2.5), radius, 2);
            }
            return;
        }
        const double symbol = 16, gap = 6;
        var text = (Text ?? "").ToUpperInvariant();
        var size = ToolbarTextSize;
        var labelWidth = SkinText.Measure(text, MenuFace, size);
        var left = Math.Max(1, (W - symbol - gap - labelWidth) / 2);
        var icon = new Rect(left, (H - symbol) / 2, symbol, symbol);
        var ink = Color.Parse(!IsEnabled ? "#878882" : IsSelected ? "#FFE1AA" : lit ? "#EEE8DE" : "#CCC5BA");
        if (IsSelected && IsEnabled)
        {
            using (dc.PushOpacity(.9 + .1 * Math.Cos(ElfClock.Seconds * Math.Tau / 3.8)))
                dc.DrawEllipse(ToolbarHalo, null, icon.Center, 13, 13);
        }
        if (ToolbarGlyphs.TryGetValue(IconName!, out var path))
        {
            var pen = new Pen(SkinPalette.Brush(ink), 1.65, null, PenLineCap.Round, PenLineJoin.Round);
            using (dc.PushTransform(Matrix.CreateScale(symbol / 20, symbol / 20) * Matrix.CreateTranslation(icon.X, icon.Y)))
                dc.DrawGeometry(null, pen, path);
        }
        SkinText.Draw(dc, text, MenuFace, size, ink, new Rect(icon.Right + gap, -1, labelWidth + 2, H), TextAlignment.Center, true, false, false);
    }

    /// <summary>
    /// PLAY and its gear: the green face itself is one shared surface behind both (the main window's play surface, <see cref="PlayGreen"/>);
    /// the buttons draw the soft divider, the label or the gear (it turns a little under the pointer), and ease down when pressed.
    /// </summary>
    private void PaintElfPlay(DrawingContext dc)
    {
        var active = IsEnabled && (_hover || (IsFocused && _keyboardFocus));
        var now = ElfClock.Seconds;
        var step = 1 - Math.Exp(-Math.Min(.08, Math.Max(0, now - _motionTime)) * 11);
        if (ElfClock.Still)
            step = 1;
        _motionTime = now;
        _playHeat += ((active ? 1 : 0) - _playHeat) * step;
        _playPress += ((_down ? 1 : 0) - _playPress) * step;
        var ink = IsEnabled ? Color.FromRgb(5, 12, 6) : Color.FromRgb(63, 30, 33);
        using (dc.PushClip(new Rect(Bounds.Size)))
        {
            if (Gear)
                dc.DrawEllipse(PlaySeparator, null, new Point(2, H * .5), 1, H * .28);
            if (IsFocused && _keyboardFocus)
                dc.DrawRectangle(null, new Pen(SkinPalette.Brush(ink), 1), new RoundedRect(new Rect(Bounds.Size).Deflate(3), 3));
        }
        using (dc.PushTransform(Matrix.CreateTranslation(0, _playPress)))
            DrawPlayLabel(dc, ink);
    }

    private static readonly RadialGradientBrush PlaySeparator = new()
    {
        GradientStops = { new GradientStop(Color.Parse("#57081D07"), 0), new GradientStop(Color.Parse("#00081D07"), 1) },
    };

    private double _motionTime, _playHeat, _playPress;

    internal static readonly Pen PlayGreenRim = new(SkinPalette.Brush(Color.Parse("#46BF29")), 1);
    internal static readonly RadialGradientBrush PlayGreen = new()
    {
        Center = new RelativePoint(.5, .5, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(.5, .5, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(.65, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(.72, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#4FF126"), 0), new GradientStop(Color.Parse("#4FF126"), .60),
            new GradientStop(Color.Parse("#45E021"), .82), new GradientStop(Color.Parse("#31BD20"), 1),
        },
    };

    private void DrawPlayLabel(DrawingContext dc, Color color)
    {
        if (Gear)
        {
            var hub = new Point((W + 1) * .5, H * .5);
            var angle = _playHeat * .32;
            using (dc.PushTransform(Matrix.CreateTranslation(-hub.X, -hub.Y) * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(hub.X, hub.Y)))
                DrawGearMark(dc, hub, Math.Max(7.0, Math.Min(11.5, H * 0.205)), color);
            return;
        }
        var text = Text ?? "";
        var pixels = FittingPixels(text, Math.Min(23, H * .42), W - 20, PlayFace);
        SkinText.Draw(dc, text, PlayFace, pixels, color, new Rect(0, 0, W, H), TextAlignment.Center, true, false, false);
    }

    /// <summary>The eight-tooth cog, filled, with a hole in the middle.</summary>
    private static void DrawGearMark(DrawingContext dc, Point center, double radius, Color color)
    {
        const int teeth = 8;
        double[] angle = [-.5, -.33, -.23, -.16, .16, .23, .33];
        double[] reach = [.74, .74, .94, 1, 1, .94, .74];
        var cog = new StreamGeometry();
        using (var g = cog.Open())
        {
            g.SetFillRule(FillRule.EvenOdd);
            for (var tooth = 0; tooth < teeth; tooth++)
            {
                for (var corner = 0; corner < angle.Length; corner++)
                {
                    var theta = (tooth + angle[corner]) * Math.PI * 2 / teeth;
                    var p = new Point(center.X + radius * reach[corner] * Math.Cos(theta), center.Y + radius * reach[corner] * Math.Sin(theta));
                    if (tooth == 0 && corner == 0)
                        g.BeginFigure(p, true);
                    else
                        g.LineTo(p);
                }
            }
            g.EndFigure(true);
            var hub = radius * .35;
            const int steps = 20;
            for (var i = 0; i <= steps; i++)
            {
                var a = i * Math.PI * 2 / steps;
                var p = new Point(center.X + hub * Math.Cos(a), center.Y + hub * Math.Sin(a));
                if (i == 0)
                    g.BeginFigure(p, true);
                else
                    g.LineTo(p);
            }
            g.EndFigure(true);
        }
        dc.DrawGeometry(new ImmutableSolidColorBrush(color), null, cog);
    }

    // Glass with warm letters; an icon on the left when the button is wide enough, a second smaller line (Sub), and long labels wrap.
    private void PaintRune(DrawingContext dc)
    {
        var lit = _hover || _down || IsSelected || (_keyboardFocus && IsFocused);   // selected (a picked look or language) stays lit
        NightElfArt.Glass(dc, new Rect(0, 0, W, H), IsEnabled && lit, true);
        var text = Text ?? "";
        var iconSize = string.IsNullOrEmpty(IconName) || W < 70 ? 0 : Math.Min(22, H * .68);
        var left = iconSize > 0 ? iconSize + 9 : 0;
        if (iconSize > 0)
            NightElfArt.Glyph(dc, IconName, new Rect(6, (H - iconSize) / 2, iconSize, iconSize), NightElfArt.Accent);
        var twoLines = !string.IsNullOrWhiteSpace(Sub);
        var textWidth = W - left - 10 - (DropDown ? DropArrowSpace : 0);
        var size = Math.Min(_runeTextMax, H * (twoLines ? .36 : .5));
        if (size <= 0 || textWidth <= 0 || H <= 0)
            return;
        var wrapped = SkinText.Format(text, SkinFonts.Head, size, Brushes.White, textWidth, align: TextAlignment.Center);
        var wrap = !twoLines && wrapped.Height <= H - 4 && SkinText.Measure(text, SkinFonts.Head, size) > textWidth;
        if (!wrap)
            size = FittingPixels(text, size, textWidth);
        // a long first line over a second one (French "Sans carte graphique") goes onto two lines instead of being cut
        if (twoLines && SkinText.Measure(text, SkinFonts.Head, size) > textWidth)
            wrap = true;
        var ink = !IsEnabled ? Color.Parse("#989392") : IsSelected ? Color.Parse("#FFCF78") : lit ? Color.Parse("#FFE4AC") : Color.Parse("#D8CFC1");
        var labelHeight = twoLines ? H * .57 : H;
        SkinText.Draw(dc, text, SkinFonts.Head, size, ink, new Rect(left + 5, _down ? 1 : 0, textWidth, labelHeight),
            TextAlignment.Center, centerVertically: true, wrap: wrap, outline: false);
        if (twoLines)
        {
            // the second line shrinks to fit; if it still does not fit (Korean), it splits at a space onto two lines drawn one by one,
            // so a taller fallback font cannot push the second line out of the box and leave an ellipsis
            var sub = Sub!;
            var subWidth = W - 6;
            var subSize = FittingPixels(sub, 9, subWidth);
            var subInk = IsEnabled && Accent ? SkinPalette.Ok : SkinPalette.Txt2;
            var lines = SplitToFit(sub, SkinFonts.Body, subSize, subWidth);
            var lineHeight = subSize * 1.3;
            var top = labelHeight - 1 + Math.Max(0, (H - labelHeight - lines.Count * lineHeight) / 2);
            foreach (var line in lines)
            {
                SkinText.Draw(dc, line, SkinFonts.Body, subSize, subInk, new Rect(3, top, subWidth, lineHeight), TextAlignment.Center,
                    centerVertically: true, wrap: false, outline: false);
                top += lineHeight;
            }
        }
        if (DropDown)
            DrawDropArrow(dc, ink, _down ? 1 : 0);
    }

    private void PaintPlay(DrawingContext dc)
    {
        var state = IsEnabled ? (_down ? 2 : _hover ? 1 : 0) : 3;
        if (ArtSheet.Pic(SkinPalette.PlayPic) is { } sheet)
            dc.DrawImage(sheet, ArtSheet.PlayState(state), new Rect(0, 0, W, H));
        var sub = Sub ?? "";
        var hasSub = sub.Length > 0;
        var color = state switch
        {
            1 => Colors.White,
            3 => Color.FromRgb(150, 140, 130),
            _ => SkinPalette.Gold,
        };
        var shift = state == 2 ? 2 : 0;
        var size = SkinFonts.Px(hasSub ? 17 : 20);
        var text = Text ?? "";
        var area = new Rect(14, 14 + shift - (hasSub ? 6 : 0), W - 28, H - 28);
        // the label has a plain drop shadow, not the outline
        SkinText.Draw(dc, text, SkinFonts.Head, size, Color.FromArgb(200, 0, 0, 0), new Rect(area.X + 1.5, area.Y + 2, area.Width, area.Height), TextAlignment.Center, centerVertically: true, wrap: false, outline: false);
        SkinText.Draw(dc, text, SkinFonts.Head, size, color, area, TextAlignment.Center, centerVertically: true, wrap: false, outline: false);
        if (hasSub)
            SkinText.Draw(dc, sub, SkinFonts.Label, SkinFonts.Px(8), state == 3 ? color : Color.FromRgb(255, 236, 190),
                new Rect(14, H - 37 + shift, W - 28, 14), TextAlignment.Center, centerVertically: true, wrap: false);
    }
}

/// <summary>A tab of the left column (<see cref="BtnKind.Nav"/>): 150 x 72, icon above, label below.</summary>
public sealed class TabButton : FButton
{
    protected override Type StyleKeyOverride => typeof(FButton);

    public TabButton()
    {
        Kind = BtnKind.Nav;
        Width = 150;
        Height = 72;
    }
}

/// <summary>The big PLAY button (<see cref="BtnKind.Play"/>): 264 x 82, label plus a caption line.</summary>
public sealed class PlayButton : FButton
{
    protected override Type StyleKeyOverride => typeof(FButton);

    public PlayButton()
    {
        Kind = BtnKind.Play;
        Width = 264;
        Height = 82;
    }
}

/// <summary>A minimize or close button of the window chrome (<see cref="BtnKind.Win"/>): 28 x 22.</summary>
public sealed class WinButton : FButton
{
    protected override Type StyleKeyOverride => typeof(FButton);

    public WinButton(WinGlyph glyph)
    {
        Kind = BtnKind.Win;
        Glyph = glyph;
        Width = 28;
        Height = 22;
        Focusable = false;
    }
}
