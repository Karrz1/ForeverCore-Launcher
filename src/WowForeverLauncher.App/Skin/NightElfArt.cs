using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// The drawn parts of the Night Elf design: the line icons of the menu, the moving light under the open page, the cut-corner panels and
/// the glass cards of Home. Sizes and colours follow the design; icons are drawn on a 24 x 24 grid.
/// </summary>
public static class NightElfArt
{
    // Warm brass and charcoal since the new home page (the launcher design), for both looks.
    public static Color Accent { get; } = Color.FromRgb(237, 195, 108);
    public static Color PanelTop { get; } = Color.FromRgb(28, 30, 31);
    public static Color PanelBottom { get; } = Color.FromRgb(12, 14, 16);
    public static Color Rim { get; } = Color.FromRgb(128, 111, 79);
    /// <summary>The lettering colour of the frames (realm card title, dialog headings).</summary>
    public static Color Letter { get; } = Color.FromRgb(247, 239, 219);

    /// <summary>How fast the light under the open page moves, in design pixels a second.</summary>
    public const double LightSpeed = 35.5;

    // ---- icons ------------------------------------------------------------------------------------------------------------------

    // The coloured icons of the service cards and the realm card, on the same 24 x 24 grid.
    private static readonly Geometry DiscordMark = Geometry.Parse("M19.8 5.1 Q17.8 4.2 15.9 4 L15.3 5.1 Q12 4.6 8.7 5.1 L8.1 4 Q5.9 4.3 4.2 5.1 Q1 9.9 1.2 16.5 Q3.4 18.4 6.8 19.4 L8.1 17.5 6.4 16.7 6.8 16.4 Q12 18.7 17.2 16.4 L17.6 16.7 15.9 17.5 17.2 19.4 Q20.6 18.4 22.8 16.5 Q23 9.9 19.8 5.1 Z");
    // Two faces of forged brass catch different parts of the portal light.
    private static readonly IBrush Bronze = Vertical(Color.Parse("#FFDF9D"), Color.Parse("#97512B"));
    private static readonly IBrush Steel = Vertical(Color.Parse("#BECBD0"), Color.Parse("#53616E"));
    private static readonly IBrush Rune = Vertical(Color.Parse("#FFD779"), Color.Parse("#EA5827"));
    private static readonly Pen Engraving = new(SkinPalette.Brush(Color.Parse("#38251F")), .9);
    private static readonly Geometry Gate = Geometry.Parse("M1 22 L1 19 3 18 3 10 Q4 4 12 1 Q20 4 21 10 L21 18 23 19 23 22 16 22 16 12 Q16 9 12 7 Q8 9 8 12 L8 22 Z");
    private static readonly Geometry Fire = Geometry.Parse("M9 21 Q7 17 11 13 L12 10 Q17 15 15 19 L13 21 Z");
    private static readonly Geometry Keystone = Geometry.Parse("M9 5 L12 2 15 5 12 9 Z");
    private static readonly Geometry Mask = Geometry.Parse("M3 10 L5 6 9 4 15 4 19 6 21 10 22 10 22 16 19 16 17 20 14 22 10 22 7 20 5 16 2 16 2 10 Z");
    private static readonly Geometry Visor = Geometry.Parse("M4 10 L11 12 10 15 5 14 Z M20 10 L13 12 14 15 19 14 Z");
    private static readonly Geometry Crest = Geometry.Parse("M10 6 L12 2 14 6 12 10 Z");
    // Cut-out eyes stay readable at the home card's small icon size.
    private static readonly Geometry BotCardMark = Geometry.Parse("F0 M11 6V3H13V6H17Q21 6 21 10V16Q21 20 17 20H7Q3 20 3 16V10Q3 6 7 6Z M7 11V14H10V11Z M14 11V14H17V11Z");
    private static readonly IBrush BotCardInk = SkinPalette.Brush(Color.Parse("#D4AD76"));

    private static void DrawServiceIcon(DrawingContext dc, string name)
    {
        switch (name)
        {
            case "BotCard":
                dc.DrawGeometry(BotCardInk, null, BotCardMark);
                dc.DrawEllipse(BotCardInk, null, new Point(12, 3), 1.7, 1.7);
                break;
            case "Realm":
            case "Server":
                dc.DrawGeometry(Steel, Engraving, Gate);
                dc.DrawEllipse(SkinPalette.Brush(Color.Parse("#7B3F29")), null, new Point(12, 15.8), 3.8, 5.4);
                dc.DrawGeometry(Rune, null, Fire);
                dc.DrawLine(new Pen(SkinPalette.Brush(Color.Parse("#FFE4A4")), 1), new Point(12, 15), new Point(11, 19));
                dc.DrawGeometry(Bronze, Engraving, Keystone);
                dc.DrawLine(Engraving, new Point(3, 13), new Point(8, 14));
                dc.DrawLine(Engraving, new Point(16, 14), new Point(21, 13));
                break;
            case "Bots":
                dc.DrawGeometry(Bronze, Engraving, Mask);
                dc.DrawGeometry(SkinPalette.Brush(Color.Parse("#6AE2C4")), Engraving, Visor);
                dc.DrawGeometry(Steel, Engraving, Crest);
                dc.DrawLine(new Pen(SkinPalette.Brush(Color.Parse("#FFF0C1")), 1), new Point(5, 9), new Point(10, 10));
                dc.DrawLine(new Pen(SkinPalette.Brush(Color.Parse("#FFF0C1")), 1), new Point(14, 10), new Point(19, 9));
                dc.DrawLine(Engraving, new Point(10, 17), new Point(14, 17));
                break;
            case "Discord":
                dc.DrawGeometry(SkinPalette.Brush(Color.Parse("#AAB2FF")), null, DiscordMark);
                dc.DrawEllipse(SkinPalette.Brush(Color.Parse("#191B28")), null, new Point(8.25, 12.1), 1.85, 2.15);
                dc.DrawEllipse(SkinPalette.Brush(Color.Parse("#191B28")), null, new Point(15.75, 12.1), 1.85, 2.15);
                break;
        }
    }

    /// <summary>Draws the icon <paramref name="name"/> (Home, News, Patch Notes, Server, Multiplayer, Bots, Settings, Update; the coloured
    /// Discord, Bots, BotCard, Realm and Server marks) into <paramref name="box"/>.</summary>
    public static void Glyph(DrawingContext dc, string? name, Rect box, Color color)
    {
        if (string.IsNullOrEmpty(name) || box.Width < 4 || box.Height < 4)
            return;
        var size = Math.Min(box.Width, box.Height);
        var k = size / 24;
        var ox = box.X + (box.Width - size) / 2;
        var oy = box.Y + (box.Height - size) / 2;
        if (name is "Discord" or "Bots" or "BotCard" or "Realm" or "Server")
        {
            using (dc.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation(ox, oy)))
                DrawServiceIcon(dc, name);
            return;
        }
        Point P(double x, double y) => new(ox + x * k, oy + y * k);
        var pen = new Pen(new ImmutableSolidColorBrush(color), 1.8 * k, null, PenLineCap.Round, PenLineJoin.Round);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            void Lines(bool closed, params double[] xy)
            {
                g.BeginFigure(P(xy[0], xy[1]), false);
                for (var i = 2; i < xy.Length; i += 2)
                    g.LineTo(P(xy[i], xy[i + 1]));
                g.EndFigure(closed);
            }
            void Bezier(double x0, double y0, double x1, double y1, double x2, double y2, double x3, double y3)
            {
                g.BeginFigure(P(x0, y0), false);
                g.CubicBezierTo(P(x1, y1), P(x2, y2), P(x3, y3));
                g.EndFigure(false);
            }
            // GDI+ DrawArc: the ellipse in the box, from start, sweeping clockwise, in degrees
            void Arc(double x, double y, double w, double h, double start, double sweep)
            {
                double cx = x + w / 2, cy = y + h / 2;
                const int steps = 18;
                for (var i = 0; i <= steps; i++)
                {
                    var a = (start + sweep * i / steps) * Math.PI / 180;
                    var p = P(cx + w / 2 * Math.Cos(a), cy + h / 2 * Math.Sin(a));
                    if (i == 0)
                        g.BeginFigure(p, false);
                    else
                        g.LineTo(p);
                }
                g.EndFigure(false);
            }
            void Ellipse(double x, double y, double w, double h) => Arc(x, y, w, h, 0, 360);

            switch (name)
            {
                case "News":
                    Bezier(2, 5, 5, 4, 9, 4, 12, 7);
                    Bezier(12, 7, 15, 4, 19, 4, 22, 5);
                    Lines(false, 2, 5, 2, 17, 5, 17);
                    Lines(false, 22, 5, 22, 17, 19, 17);
                    Bezier(5, 17, 8, 17, 10, 18, 12, 20);
                    Bezier(12, 20, 14, 18, 16, 17, 19, 17);
                    Lines(false, 12, 7, 12, 20);
                    break;
                case "Realm":
                case "Server":
                    Lines(false, 3, 21, 21, 21);
                    Bezier(5, 20, 5, 8, 5, 7, 12, 2);
                    Bezier(12, 2, 19, 7, 19, 8, 19, 20);
                    Bezier(9, 20, 9, 12, 9, 11, 12, 8);
                    Bezier(12, 8, 15, 11, 15, 12, 15, 20);
                    break;
                case "Multiplayer":
                case "Community":
                    Ellipse(4, 4, 7, 7);
                    Arc(1, 13, 13, 11, 182, 176);
                    Ellipse(14, 6, 6, 6);
                    Arc(13, 14, 10, 8, 211, 140);
                    break;
                case "Bots":
                    Lines(true, 4, 7, 12, 3, 20, 7, 19, 16, 12, 21, 5, 16);
                    Lines(false, 8, 10, 10, 11);
                    Lines(false, 14, 11, 16, 10);
                    Lines(false, 10, 16, 14, 16);
                    break;
                case "Settings":
                    for (var i = 0; i < 3; i++)
                    {
                        double y = 5 + i * 7, x = i == 1 ? 15 : 8;
                        Lines(false, 3, y, x - 3, y);
                        Lines(false, x + 3, y, 21, y);
                        Ellipse(x - 2, y - 2, 4, 4);
                    }
                    break;
                case "Home":
                    Lines(false, 2, 11, 12, 3, 22, 11);
                    Lines(false, 5, 10, 5, 21, 19, 21, 19, 10);
                    Lines(false, 10, 21, 10, 15, 14, 15, 14, 21);
                    break;
                case "Patch Notes":
                    Lines(true, 5, 2, 15, 2, 19, 6, 19, 22, 5, 22);
                    Lines(false, 9, 10, 15, 10);
                    Lines(false, 9, 14, 15, 14);
                    Lines(false, 9, 18, 13, 18);
                    break;
                case "Update":
                    Lines(false, 12, 3, 12, 15);
                    Lines(false, 7, 11, 12, 16, 17, 11);
                    Lines(false, 4, 16, 4, 21, 20, 21, 20, 16);
                    break;
            }
        }
        dc.DrawGeometry(null, pen, geometry);
    }

    // ---- the light under the open page (NavigationLight) -----------------------------------------------------------------------

    /// <summary>Where the light runs in a menu entry of <paramref name="width"/> x <paramref name="height"/>.</summary>
    public static Rect LightBounds(double width, double height)
    {
        var inset = Math.Max(5, Math.Round(width * .09));
        return new Rect(inset, height - 5, Math.Max(0, width - 2 * inset), 4);
    }

    /// <summary>A thin accent line with a white glint gliding along it, wrapping round.</summary>
    public static void Light(DrawingContext dc, Rect bounds, double seconds, double speed)
    {
        if (bounds.Width < 4 || bounds.Height < 2)
            return;
        using (dc.PushClip(bounds))
        {
            var y = bounds.Top + bounds.Height * .5;
            var line = new Pen(new ImmutableSolidColorBrush(Color.FromArgb(202, Accent.R, Accent.G, Accent.B)), 1.7, null, PenLineCap.Round);
            dc.DrawLine(line, new Point(bounds.Left + 1, y), new Point(bounds.Right - 1, y));
            var period = bounds.Width;
            var center = bounds.Left + seconds * speed % period;
            var radius = Math.Max(6, period * .195);
            for (var copy = -1; copy <= 1; copy++)
            {
                var x = center + copy * period;
                var band = new Rect(x - radius, y - 1.25, 2 * radius, 2.5);
                if (band.Right <= bounds.Left || band.Left >= bounds.Right)
                    continue;
                var glint = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 0),
                        new GradientStop(Color.FromArgb(100, 255, 255, 255), .28),
                        new GradientStop(Colors.White, .5),
                        new GradientStop(Color.FromArgb(100, 255, 255, 255), .72),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
                    },
                };
                dc.DrawRectangle(glint, null, band);
            }
        }
    }

    // ---- panels ---------------------------------------------------------------------------------------------------------------

    /// <summary>The cut-corner outline of the panels and menu plates.</summary>
    public static StreamGeometry Contour(Rect bounds)
    {
        double left = bounds.Left + 2.3, top = bounds.Top + 2.3, right = bounds.Right - 2.3, bottom = bounds.Bottom - 2.3;
        var cut = Math.Min(8, Math.Min(right - left, bottom - top) * .22);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(left + cut, top), true);
            g.LineTo(new Point(right - cut, top));
            g.LineTo(new Point(right, top + cut));
            g.LineTo(new Point(right, bottom - cut));
            g.LineTo(new Point(right - cut, bottom));
            g.LineTo(new Point(left + cut, bottom));
            g.LineTo(new Point(left, bottom - cut));
            g.LineTo(new Point(left, top + cut));
            g.EndFigure(true);
        }
        return geometry;
    }

    private static LinearGradientBrush Vertical(Color top, Color bottom) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) },
    };

    /// <summary>A page panel: dark gradient (at least 176 of 255 opaque), rounded corners, a one pixel brass rim.</summary>
    public static void Panel(DrawingContext dc, Rect bounds, byte alpha = 214)
    {
        if (bounds.Width <= 9 || bounds.Height <= 9)
            return;
        var a = Math.Max((byte)176, alpha);
        var fill = Vertical(Color.FromArgb(a, PanelTop.R, PanelTop.G, PanelTop.B), Color.FromArgb(a, PanelBottom.R, PanelBottom.G, PanelBottom.B));
        dc.DrawRectangle(fill, new Pen(new ImmutableSolidColorBrush(Rim), 1), new RoundedRect(bounds.Deflate(1), 10));
    }

    /// <summary>The glass of Home's cards and rows: dark smoked glass lit from the top left, rounded, a brass hairline; warmer under the pointer.</summary>
    public static void Glass(DrawingContext dc, Rect bounds, bool hot, bool action)
    {
        if (bounds.Width < 8 || bounds.Height < 8)
            return;
        var center = new RelativePoint(.28, .18, RelativeUnit.Relative);
        var glass = new RadialGradientBrush
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = new RelativeScalar(.95, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(1.3, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse(hot ? "#EB533E31" : action ? "#D8323437" : "#E72D3134"), 0),
                new GradientStop(Color.Parse(hot ? "#E62B2523" : "#DF191C20"), .67),
                new GradientStop(Color.Parse("#EF101216"), 1),
            },
        };
        dc.DrawRectangle(glass, new Pen(SkinPalette.Brush(Color.Parse(hot ? "#BAAC8060" : "#666F6257")), 1), new RoundedRect(bounds.Deflate(1), 10));
    }
}

/// <summary>One shared clock for the moving lights: ticks about 30 times a second while anything listens.</summary>
public static class ElfClock
{
    private static readonly Stopwatch Time = Stopwatch.StartNew();
    private static DispatcherTimer? _timer;
    private static int _listeners;

    private static double _stillAt = 4;

    /// <summary>The time every moving part draws at. While <see cref="Still"/> it stays put, so scenes show one calm frame.</summary>
    public static double Seconds => Still ? _stillAt : Time.Elapsed.TotalSeconds;

    /// <summary>
    /// True: nothing moves (Settings, Moving background off; the default on a PC with 2 cores or less, or less than 6 GB of memory; and,
    /// whatever was chosen, while the game runs and while no launcher window is in front). The clock then never ticks, so the scenes, rain
    /// and pulsing lights cost no CPU or GPU time after the first frame.
    /// </summary>
    public static bool Still { get; private set; }

    public static event Action? Tick;

    private static bool _chosenStill, _paused, _away;

    /// <summary>The player's own choice (Settings, Moving background off), whatever holds the motion for now (<see cref="Still"/>).</summary>
    public static bool ChosenStill => _chosenStill;

    /// <summary>Switches the motion on or off (the player's choice); listeners get one tick so they draw the new state at once.</summary>
    public static void SetStill(bool still)
    {
        _chosenStill = still;
        Apply(Held);
    }

    /// <summary>
    /// Holds the motion while the game runs, whatever the player chose: the launcher sits behind the game then, and a moving Home under
    /// it took CPU time the game wants (a player, 0.1.40, 29 Nov 2026). The player's choice comes back when the game ends.
    /// </summary>
    public static void SetPaused(bool paused)
    {
        _paused = paused;
        Apply(Held);
    }

    /// <summary>
    /// Holds the motion while none of the launcher's windows is the one in front (the player is in a browser, Discord, another program):
    /// nobody looks at the scene then, and drawing it 30 times a second still cost CPU and GPU time (a player, 0.1.40.2, 30 Nov 2026).
    /// It moves again as soon as a launcher window is clicked.
    /// </summary>
    public static void SetAway(bool away)
    {
        _away = away;
        Apply(Held);
    }

    private static bool Held => _chosenStill || _paused || _away;

    private static void Apply(bool still)
    {
        if (still == Still)
            return;
        if (still)
            _stillAt = Time.Elapsed.TotalSeconds;
        Still = still;
        if (still)
            _timer?.Stop();
        else if (_listeners > 0)
            Start();
        Tick?.Invoke();
    }

    public static void Join()
    {
        _listeners++;
        if (!Still)
            Start();
    }

    private static void Start()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            _timer.Tick += (_, _) => Tick?.Invoke();
        }
        if (!_timer.IsEnabled)
            _timer.Start();
    }

    public static void Leave()
    {
        if (_listeners > 0)
            _listeners--;
        if (_listeners == 0)
            _timer?.Stop();
    }
}

/// <summary>Kinds of <see cref="ElfPanel"/>.</summary>
public enum ElfSurface
{
    /// <summary>A page panel: dark, cut corners, grey-violet rim.</summary>
    Panel,
    /// <summary>Home's glass cards over the backdrop.</summary>
    Glass,
    /// <summary>A glass row that can be clicked (Discord, AI bots): lighter, brighter under the pointer.</summary>
    Row,
}

/// <summary>A border drawn the Night Elf way (<see cref="NightElfArt.Panel"/> or <see cref="NightElfArt.Glass"/>) around its content.</summary>
public sealed class ElfPanel : Decorator
{
    public static readonly StyledProperty<ElfSurface> SurfaceProperty = AvaloniaProperty.Register<ElfPanel, ElfSurface>(nameof(Surface));

    private bool _hot;

    static ElfPanel() => AffectsRender<ElfPanel>(SurfaceProperty, IsKeyboardFocusWithinProperty);

    public ElfSurface Surface { get => GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }

    /// <summary>Home's service cards (realm, Discord, bots): only a rounded hairline, so the scene shows through.</summary>
    public bool PlainServiceCard { get; set; }

    /// <summary>An illustrated header strip (Universal look), drawn over the top of the panel.</summary>
    public RaidMotif? Motif { get; set; }

    protected override void OnPointerEntered(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        if (Surface == ElfSurface.Row)
        {
            _hot = true;
            IlluminateIcons(true);
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hot)
        {
            _hot = false;
            IlluminateIcons(false);
            InvalidateVisual();
        }
    }

    private void IlluminateIcons(bool lit)
    {
        foreach (var icon in this.GetVisualDescendants().OfType<ElfIcon>())
            icon.Opacity = lit ? 1 : .88;
    }

    public override void Render(DrawingContext context)
    {
        var box = new Rect(Bounds.Size);
        var hot = _hot || IsKeyboardFocusWithin;
        // the whole box takes the pointer, also where the glass is see-through
        context.DrawRectangle(Brushes.Transparent, null, box);
        if (PlainServiceCard)
            context.DrawRectangle(null, new Pen(SkinPalette.Brush(Color.Parse(hot ? "#B5BA9C75" : "#605F686D")), 1), new RoundedRect(box.Deflate(.5), 6));
        else
            switch (Surface)
            {
                case ElfSurface.Panel: NightElfArt.Panel(context, box, 240); break;   // a page: the home picture must not show through
                case ElfSurface.Glass: NightElfArt.Glass(context, box, false, false); break;
                default: NightElfArt.Glass(context, box, hot, true); break;
            }
        if (Motif is { } motif)
        {
            var height = Surface == ElfSurface.Row ? box.Height : Math.Min(box.Height, Surface == ElfSurface.Panel ? 49 : 41);
            var area = new Rect(1, 1, box.Width - 2, height - 2);
            if (Surface == ElfSurface.Panel)
                RaidIllustration.Draw(context, area, motif, hot);
            else
                RaidIllustration.DrawService(context, area, motif, hot);
        }
    }
}

/// <summary>One of the line icons as a control (card headings).</summary>
public sealed class ElfIcon : Control
{
    public static readonly StyledProperty<string?> IconNameProperty = AvaloniaProperty.Register<ElfIcon, string?>(nameof(IconName));
    public static readonly StyledProperty<Color> ColorProperty = AvaloniaProperty.Register<ElfIcon, Color>(nameof(Color), Colors.White);

    static ElfIcon()
    {
        AffectsRender<ElfIcon>(IconNameProperty, ColorProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<ElfIcon>(false);
    }

    public string? IconName { get => GetValue(IconNameProperty); set => SetValue(IconNameProperty, value); }
    public Color Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    public override void Render(DrawingContext context) => NightElfArt.Glyph(context, IconName, new Rect(Bounds.Size), Color);
}
