using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Skin;

/// <summary>Paints the window art (and the logo on it) at design size; the window's Viewbox scales it.</summary>
public sealed class ArtBackdrop : Control
{
    public static readonly StyledProperty<string> ArtNameProperty = AvaloniaProperty.Register<ArtBackdrop, string>(nameof(ArtName), "window");
    public static readonly StyledProperty<bool> ShowLogoProperty = AvaloniaProperty.Register<ArtBackdrop, bool>(nameof(ShowLogo), true);

    static ArtBackdrop()
    {
        AffectsRender<ArtBackdrop>(ArtNameProperty, ShowLogoProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<ArtBackdrop>(false);
    }

    public string ArtName { get => GetValue(ArtNameProperty); set => SetValue(ArtNameProperty, value); }
    public bool ShowLogo { get => GetValue(ShowLogoProperty); set => SetValue(ShowLogoProperty, value); }

    private readonly FalconerScene _falconer = new();

    // Redraw when the look changes; Home's scene and the logo's light move with the shared clock (still while motion is off).
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SkinPalette.Changed += InvalidateVisual;
        ElfClock.Tick += OnSceneTick;
        ElfClock.Join();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SkinPalette.Changed -= InvalidateVisual;
        ElfClock.Tick -= OnSceneTick;
        ElfClock.Leave();
    }

    private bool Showing => IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { WindowState: not WindowState.Minimized };

    // Home is drawn again at each tick of the shared clock (about 30 a second), like the logo. It followed the screen's own frames before:
    // on a 144 Hz screen that was 144 paints of the whole window a second, about a quarter of the CPU on a PC that paints in software
    // (a player, 0.1.40, 29 Nov 2026).
    private void OnSceneTick()
    {
        if (!Showing)
            return;
        if (ArtName == "home" || ShowLogo)
            InvalidateVisual();
    }

    /// <summary>The pop-up windows' art name (680 x 520): drawn as <see cref="PaintPopup"/>, not as the old framed sheet.</summary>
    public const string Popup = "setup";

    /// <summary>The dark card every pop-up's content sits on, in design units (the old frame's inner area and its button row).</summary>
    public static Rect PopupCard(double width, double height) => new(14, 156, width - 28, height - 168);

    /// <summary>
    /// Home: the look's scene (Allure: the falconer; Universal: the raid portal), each from its art files; without them the drawn
    /// home picture. Other windows: an illustrated header strip for the window's area (archive, forge, workshop...) over a dark panel; the
    /// pop-up look of 21 Nov 2026 where the header art is missing.
    /// </summary>
    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var full = new Rect(0, 0, w, h);
        var home = ArtName == "home";
        if (home)
        {
            if (SkinPalette.Name == SkinPalette.NightElf && ArtSheet.Pic("falconer") is { } falconer)
            {
                _falconer.Draw(context, falconer, w, h, ElfClock.Seconds);
                context.DrawRectangle(RaidScene.LowerShade, null, full);
                if (ShowLogo)
                    CoreMark.Draw(context, 19, 32, 26);
                return;
            }
            if (ArtSheet.Pic("portal-chain-base") is { } portal)
                RaidScene.Draw(context, portal, w, h, ElfClock.Seconds, portal: true);
            else if (ArtSheet.Pic("home") is { } art)
                context.DrawImage(art, new Rect(0, 0, art.PixelSize.Width, art.PixelSize.Height), full);
            else
                context.DrawRectangle(SkinPalette.Brush(SkinPalette.Fallback), null, full);
        }
        else if (ArtSheet.Pic("raid-chapters") is null)
        {
            if (ArtName == Popup)
            {
                PaintPopup(context, w, h);
                return;
            }
            if (ArtSheet.Pic(ArtName) is { } art)
                context.DrawImage(art, new Rect(0, 0, art.PixelSize.Width, art.PixelSize.Height), full);
            else
                context.DrawRectangle(SkinPalette.Brush(SkinPalette.Fallback), null, full);
        }
        else
        {
            context.DrawRectangle(SkinPalette.Brush(Color.Parse("#191E28")), null, full);
            var motif = TopLevel.GetTopLevel(this) switch
            {
                Join.JoinWindow => RaidMotif.Archive,
                Hosting.HostWindow or Server.ServerFriendWindow => RaidMotif.Forge,
                Bots.AiServiceWindow or Bots.BotCountWindow or Bots.RealmTypeWindow => RaidMotif.Constructs,
                Settings.SettingsFriendWindow => RaidMotif.Workshop,
                _ => RaidMotif.Chronicle,
            };
            RaidIllustration.Draw(context, new Rect(2, 2, w - 4, RaidDialogFrame.HeaderHeight), motif, true);
            NightElfArt.Panel(context, new Rect(10, RaidDialogFrame.HeaderHeight + 5, w - 20, h - RaidDialogFrame.HeaderHeight - 15), 238);
            context.DrawRectangle(null, new Pen(SkinPalette.Brush(NightElfArt.Rim), 1), new RoundedRect(full.Deflate(1), 10));
        }
        context.DrawRectangle(SkinPalette.Brush(Color.FromArgb(home ? (byte)62 : (byte)22, 9, 13, 15)), null, full);
        if (ShowLogo)
            CoreMark.Draw(context, 19, 32, 26);
    }

    /// <summary>
    /// The pop-ups in the main window's look (21 Nov 2026): the main window's own picture across the top (the ForeverCore logo on the
    /// left, the Night Elf on the right, the thin line under the window buttons), clean black below it, and one dark glass card like Home's
    /// News and Realm status cards under the content. The old silver frame with its corner hooks is gone; the picture's logo replaces the
    /// one drawn over the frame.
    /// </summary>
    private static void PaintPopup(DrawingContext dc, double w, double h)
    {
        dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
        if (ArtSheet.Pic("home") is { } home && home.PixelSize.Width > 0)
        {
            var art = new Rect(0, 0, w, w * home.PixelSize.Height / home.PixelSize.Width);
            dc.DrawImage(home, new Rect(0, 0, home.PixelSize.Width, home.PixelSize.Height), art);
            // the picture fades into the black under the card, as Home's does under its cards
            var fade = new Rect(0, 150, w, Math.Max(0, Math.Min(art.Bottom, h) - 150));
            dc.DrawRectangle(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, 4, 4, 7), 0),
                    new GradientStop(Color.FromArgb(170, 4, 4, 7), .5),
                    new GradientStop(Color.FromArgb(255, 0, 0, 0), 1),
                },
            }, null, fade);
        }
        var card = PopupCard(w, h);
        dc.DrawRectangle(new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(150, 10, 10, 14)), null, new RoundedRect(card, 4));
        NightElfArt.Glass(dc, card, false, false);
    }
}

/// <summary>
/// The base of every window in the original's look: borderless, framed by the window art (<see cref="ArtName"/>, "window" 840 x 652 or "setup"
/// 680 x 520) with the logo, a header that drags the window, minimize and close buttons from art.winbtns, optional EN/RU buttons, and Alt+F4.
/// The window's XAML content is laid out at design size (<see cref="DesignWidth"/> x <see cref="DesignHeight"/>) in original coordinates,
/// typically a <see cref="Canvas"/>; the window is <see cref="UiZoom.Scale"/> times that size and scales the content to fit.
/// </summary>
public class ForeverWindow : Window
{
    public static readonly StyledProperty<double> DesignWidthProperty = AvaloniaProperty.Register<ForeverWindow, double>(nameof(DesignWidth), 840);
    public static readonly StyledProperty<double> DesignHeightProperty = AvaloniaProperty.Register<ForeverWindow, double>(nameof(DesignHeight), 652);
    public static readonly StyledProperty<string> ArtNameProperty = AvaloniaProperty.Register<ForeverWindow, string>(nameof(ArtName), "window");
    public static readonly StyledProperty<bool> ShowLogoProperty = AvaloniaProperty.Register<ForeverWindow, bool>(nameof(ShowLogo), true);
    public static readonly StyledProperty<bool> ShowLanguageButtonsProperty = AvaloniaProperty.Register<ForeverWindow, bool>(nameof(ShowLanguageButtons));
    public static readonly StyledProperty<double> DragHeightProperty = AvaloniaProperty.Register<ForeverWindow, double>(nameof(DragHeight), 148);
    /// <summary>Where the EN / RU buttons start, and how far from the top the chrome buttons sit (the ForeverCore layout puts them in its menu bar).</summary>
    public static readonly StyledProperty<double> LanguageLeftProperty = AvaloniaProperty.Register<ForeverWindow, double>(nameof(LanguageLeft), 16);
    public static readonly StyledProperty<double> ChromeTopProperty = AvaloniaProperty.Register<ForeverWindow, double>(nameof(ChromeTop), 14);
    /// <summary>Extra factor on this window's size (the whole content scales with it); the main window uses it to sit smaller on screen.</summary>
    public static readonly StyledProperty<double> WindowScaleProperty = AvaloniaProperty.Register<ForeverWindow, double>(nameof(WindowScale), 1);

    private Canvas? _chrome;
    private Panel? _stage;
    private FButton? _language;

    /// <summary>
    /// Raised on every open window after the language menu (or <see cref="SetLanguage"/>) changed the language; the argument is its code
    /// (<see cref="Localizer.Languages"/>).
    /// </summary>
    public static event Action<string>? LanguageChanged;

    static ForeverWindow()
    {
        DesignWidthProperty.Changed.AddClassHandler<ForeverWindow>((w, _) => w.ApplyZoom());
        DesignHeightProperty.Changed.AddClassHandler<ForeverWindow>((w, _) => w.ApplyZoom());
        WindowScaleProperty.Changed.AddClassHandler<ForeverWindow>((w, _) => w.ApplyZoom());
        ShowLanguageButtonsProperty.Changed.AddClassHandler<ForeverWindow>((w, _) => w.BuildChrome());
        LanguageLeftProperty.Changed.AddClassHandler<ForeverWindow>((w, _) => w.BuildChrome());
        ChromeTopProperty.Changed.AddClassHandler<ForeverWindow>((w, _) => w.BuildChrome());
    }

    public ForeverWindow()
    {
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        Background = Brushes.Black;
        FontFamily = SkinFonts.Ui;
        Foreground = SkinPalette.Brush(SkinPalette.Txt);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        NoWhiteFlash.Attach(this);
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://WowForeverLauncher/Assets/app.ico")));
        }
        catch (Exception e) when (e is IOException or FileNotFoundException or ArgumentException)
        {
        }
        EnsureZoom();
        ApplyZoom();
        // The size set above is in device-independent pixels, but before the window exists Windows has not said which screen and which
        // display scaling (125 %, 150 %) it gets. Players on such screens saw only the top left part of the page, the rest cut off
        // (0.1.37.3, players). Once it is open, and whenever it moves to a screen with other scaling, the zoom is worked
        // out again for the screen it is really on and the size set again, so it always fits.
        Opened += (_, _) => FitToScreen(center: WindowStartupLocation == WindowStartupLocation.CenterScreen);

        ScalingChanged += (_, _) => FitToScreen(center: false);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => LanguageChanged -= OnLanguageChanged;
        Activated += (_, _) => InFront(this, true);
        Deactivated += (_, _) => InFront(this, false);
        Closed += (_, _) => InFront(this, false);
    }

    // The launcher's windows that are in front (normally one). With none, the motion is held (ElfClock.SetAway): a minimized launcher, one
    // behind a browser or hidden to the tray draws nothing. Going from one launcher window to another passes through none for a moment,
    // which only draws one still frame.
    private static readonly HashSet<ForeverWindow> Front = [];

    /// <summary>The launcher's windows in front now (for the tests: windows of other tests may still be open).</summary>
    internal static IReadOnlyCollection<ForeverWindow> InFrontNow => Front;

    internal static void InFront(ForeverWindow window, bool front)
    {
        if (front)
            Front.Add(window);
        else
            Front.Remove(window);
        ElfClock.SetAway(Front.Count == 0);
    }

    protected override Type StyleKeyOverride => typeof(ForeverWindow);

    public double DesignWidth { get => GetValue(DesignWidthProperty); set => SetValue(DesignWidthProperty, value); }
    public double DesignHeight { get => GetValue(DesignHeightProperty); set => SetValue(DesignHeightProperty, value); }
    /// <summary>The sheet drawn as the window ("window" or "setup").</summary>
    public string ArtName { get => GetValue(ArtNameProperty); set => SetValue(ArtNameProperty, value); }
    public bool ShowLogo { get => GetValue(ShowLogoProperty); set => SetValue(ShowLogoProperty, value); }
    /// <summary>Show the EN and RU buttons at the top left.</summary>
    public bool ShowLanguageButtons { get => GetValue(ShowLanguageButtonsProperty); set => SetValue(ShowLanguageButtonsProperty, value); }
    /// <summary>Dragging the window works from the top of the window, this many design units deep.</summary>
    public double DragHeight { get => GetValue(DragHeightProperty); set => SetValue(DragHeightProperty, value); }
    public double LanguageLeft { get => GetValue(LanguageLeftProperty); set => SetValue(LanguageLeftProperty, value); }
    public double ChromeTop { get => GetValue(ChromeTopProperty); set => SetValue(ChromeTopProperty, value); }
    public double WindowScale { get => GetValue(WindowScaleProperty); set => SetValue(WindowScaleProperty, value); }

    /// <summary>The panel the content and chrome sit on, at design size; null before the template is applied.</summary>
    protected Panel? Stage => _stage;

    // ---- zoom -----------------------------------------------------------------------------------------------------------------

    private static bool _zoomKnown;

    private void EnsureZoom()
    {
        if (_zoomKnown)
            return;
        _zoomKnown = true;
        try
        {
            if (Screens.Primary is { } screen)
                UiZoom.Scale = UiZoom.For(new Size(screen.WorkingArea.Width / screen.Scaling, screen.WorkingArea.Height / screen.Scaling));
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
        {
        }
    }

    /// <summary>
    /// The zoom for the screen this window is on (its working area in device-independent pixels, with that screen's scaling), the size
    /// set again from it, and the window moved inside the working area (centred when it opens centred on the screen).
    /// </summary>
    private void FitToScreen(bool center)
    {
        try
        {
            if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen || screen.Scaling <= 0)
                return;
            var area = screen.WorkingArea;
            UiZoom.Scale = UiZoom.For(new Size(area.Width / screen.Scaling, area.Height / screen.Scaling));
            ApplyZoom();
            // the window in physical pixels, at the scaling of the screen it is on
            var w = (int)Math.Round(Width * screen.Scaling);
            var h = (int)Math.Round(Height * screen.Scaling);
            var x = center ? area.X + (area.Width - w) / 2 : Position.X;
            var y = center ? area.Y + (area.Height - h) / 2 : Position.Y;
            x = Math.Clamp(x, area.X, Math.Max(area.X, area.Right - w));
            y = Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - h));
            if (x != Position.X || y != Position.Y)
                Position = new PixelPoint(x, y);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
        {
        }
    }

    private void ApplyZoom()
    {
        var scale = UiZoom.Scale * Math.Clamp(WindowScale, 0.5, 2);
        Width = Math.Round(DesignWidth * scale);
        Height = Math.Round(DesignHeight * scale);
    }

    // ---- chrome ---------------------------------------------------------------------------------------------------------------

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _chrome = e.NameScope.Find<Canvas>("PART_Chrome");
        _stage = e.NameScope.Find<Panel>("PART_Stage");
        if (_stage is not null && this is Main.MainWindow)
        {
            // the main window: a soft dark edge over everything, and the ForeverCore mark above it in the toolbar
            var shade = new RaidWindowShade();
            _stage.Children.Add(shade);
            var mark = new CoreMark(29);
            var brand = new Canvas { IsHitTestVisible = false, ZIndex = shade.ZIndex + 1 };
            Canvas.SetLeft(mark, 21);
            Canvas.SetTop(mark, (56 - mark.Height) / 2);
            brand.Children.Add(mark);
            _stage.Children.Add(brand);
        }
        BuildChrome();
        // a pop-up's controls in the main window's look (glass buttons, see-through boxes, plain letters), whatever built them; the
        // template is applied when the window is about to show, after the window's constructor has added its controls
        if (ArtName == ArtBackdrop.Popup && Content is Control content)
            ElfPage.RestylePopup(content);
    }

    private void BuildChrome()
    {
        if (_chrome is null)
            return;
        _chrome.Children.Clear();
        _language = null;

        var minimize = new WinButton(WinGlyph.Minimize);
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        Canvas.SetLeft(minimize, DesignWidth - 76);
        Canvas.SetTop(minimize, ChromeTop);
        var close = new WinButton(WinGlyph.Close);
        close.Click += (_, _) => Close();
        Canvas.SetLeft(close, DesignWidth - 40);
        Canvas.SetTop(close, ChromeTop);
        _chrome.Children.Add(minimize);
        _chrome.Children.Add(close);

        if (ShowLanguageButtons)
        {
            // one button with the language's own name, opening the list of all of them (EN and RU side by side had no room for five)
            var language = _language = new FButton { Kind = BtnKind.ElfTab, Width = 92, Height = 26, DropDown = true };
            Avalonia.Automation.AutomationProperties.SetAutomationId(language, "LauncherLanguage");
            language.Click += (_, _) => OpenLanguageMenu(language);
            Canvas.SetLeft(language, LanguageLeft);
            Canvas.SetTop(language, ChromeTop - 2);
            _chrome.Children.Add(language);
            ShowLanguage(Localizer.Current.Language);
        }
    }

    private void ShowLanguage(string code)
    {
        if (_language is not null)
            _language.Text = LanguageName(code);
    }

    /// <summary>The name of the language <paramref name="code"/> written in itself ("Français"), English for an unknown code.</summary>
    public static string LanguageName(string code)
    {
        foreach (var (each, name) in Localizer.Languages)
            if (each == code)
                return name;
        return Localizer.Languages[0].Name;
    }

    /// <summary>The list of the launcher's languages under <paramref name="anchor"/>, each in its own name, the current one in bold.</summary>
    public static void OpenLanguageMenu(Control anchor)
    {
        var items = Localizer.Languages.Select(l =>
        {
            var selected = l.Code == Localizer.Current.Language;
            var color = SkinPalette.Brush(Color.Parse(selected ? "#FFD698" : "#E6DCD2"));
            var item = new MenuItem
            {
                Header = l.Name,
                Foreground = color,
                Icon = selected ? new TextBlock { Text = "✓", Foreground = color } : null,
                MinHeight = 31,
                Padding = new Thickness(9, 4),
                FontFamily = SkinFonts.Display,
                FontSize = 15,
                FontWeight = selected ? FontWeight.Bold : FontWeight.Normal,
            };
            Avalonia.Automation.AutomationProperties.SetAutomationId(item, "Language-" + l.Code);
            item.Click += (_, _) => SetLanguage(l.Code);
            return item;
        }).ToArray();
        var menu = new ContextMenu
        {
            MinWidth = 154,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3),
            Background = SkinPalette.Brush(Color.Parse("#17191C")),
            BorderBrush = SkinPalette.Brush(Color.Parse("#79634A")),
            Foreground = Brushes.White,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            ItemsSource = items,
        };
        menu.Open(anchor);
    }

    /// <summary>
    /// Switches the UI language of the whole app (a code of <see cref="Localizer.Languages"/>) and tells every open window through
    /// <see cref="LanguageChanged"/>.
    /// </summary>
    public static void SetLanguage(string code)
    {
        code = Localizer.Normalize(code);
        if (Localizer.Current.Language == code)
            return;
        Localizer.Current.SetLanguage(code);
        LanguageChanged?.Invoke(code);
    }

    private void OnLanguageChanged(string code)
    {
        ShowLanguage(code);
        OnLanguageChanged();
    }

    /// <summary>The language changed: refresh the texts that are set from code (XAML text bound to <see cref="Localizer"/> is the window's own business).</summary>
    protected virtual void OnLanguageChanged()
    {
    }

    // ---- input ----------------------------------------------------------------------------------------------------------------

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F4 && e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            Close();
            e.Handled = true;
        }
    }

    // ---- dragging -------------------------------------------------------------------------------------------------------------

    private bool _dragging;
    private PixelPoint _dragStartPointer, _dragStartWindow;

    /// <summary>
    /// Under X11 (also XWayland on Wayland desktops) the window is moved by hand, which behaves the same under every window manager;
    /// <see cref="Window.BeginMoveDrag"/> depends on the window manager honouring the request for a borderless window. Elsewhere the
    /// system's own move is used.
    /// </summary>
    private bool MovesItself => OperatingSystem.IsLinux() && TryGetPlatformHandle()?.HandleDescriptor == "XID";

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || _stage is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (e.GetPosition(_stage).Y >= DragHeight)
            return;
        if (MovesItself)
        {
            _dragging = true;
            _dragStartPointer = this.PointToScreen(e.GetPosition(this));
            _dragStartWindow = Position;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else
        {
            BeginMoveDrag(e);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging)
            return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndDrag(e.Pointer);
            return;
        }
        // Absolute target from the pointer's screen position: it does not drift when the window manager applies the previous move late.
        var pointer = this.PointToScreen(e.GetPosition(this));
        Position = new PixelPoint(_dragStartWindow.X + pointer.X - _dragStartPointer.X, _dragStartWindow.Y + pointer.Y - _dragStartPointer.Y);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging)
            EndDrag(e.Pointer);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    private void EndDrag(IPointer pointer)
    {
        _dragging = false;
        pointer.Capture(null);
    }
}
