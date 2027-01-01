using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// The Discord card of the main window (194 x 98 at 632, 380): a gem in a gold ring with two eyes, a title and a line of text. It is shown
/// only when the launcher has a Discord link (<c>discord-link.txt</c> in the config folder, the first line that starts with https://), and a
/// click opens the link.
/// </summary>
public sealed class DiscordCard : Canvas
{
    private readonly OutlineText _title = new() { Kind = FontKind.Head, PointSize = 9.5, Color = SkinPalette.Gold };
    private readonly OutlineText _sub = new() { PointSize = 9, Color = SkinPalette.Txt2, Width = 126, Height = 44 };
    private readonly Gem _gem = new();

    /// <summary>Raised on a left click.</summary>
    public event Action? Clicked;

    public DiscordCard()
    {
        Width = 194;
        Height = 98;
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        SetLeft(_gem, 0);
        SetTop(_gem, 0);
        SetLeft(_title, 692 - 632);
        SetTop(_title, 404 - 380);
        SetLeft(_sub, 692 - 632);
        SetTop(_sub, 424 - 380);
        Children.Add(_gem);
        Children.Add(_title);
        Children.Add(_sub);
        ApplyLanguage();
    }

    protected override Type StyleKeyOverride => typeof(Canvas);

    public void ApplyLanguage()
    {
        _title.Text = Localizer.Current.T("discord.title");
        _sub.Text = Localizer.Current.T("discord.sub");
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Left)
            Clicked?.Invoke();
    }

    /// <summary>The first line of <paramref name="file"/> that starts with https://, or null (the file is missing, unreadable or has none).</summary>
    public static string? ReadLink(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadLines(file).Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("https://", StringComparison.Ordinal)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The gem, its ring and its eyes, drawn at the original's coordinates (relative to the card's corner).</summary>
    private sealed class Gem : Control
    {
        private const double X0 = 632, Y0 = 380;

        public Gem()
        {
            Width = 194;
            Height = 98;
            IsHitTestVisible = false;
            SkinPalette.Changed += () => InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            // Skin.Gem(g, 664, 429, 15): a radial-lit ball, the ring Skin.B2 2.5 px at (647, 412, 34, 34), the eyes 4 x 4
            Point centre = new(664 - X0, 429 - Y0);
            var gradient = new RadialGradientBrush
            {
                Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.5 - 0.3 / 2, 0.5 - 0.35 / 2, RelativeUnit.Relative),
                RadiusX = RelativeScalar.Parse("50%"),
                RadiusY = RelativeScalar.Parse("50%"),
                GradientStops = [new GradientStop(SkinPalette.Gem1, 0), new GradientStop(SkinPalette.Gem2, 1)],
            };
            context.DrawEllipse(gradient, new Pen(new ImmutableSolidColorBrush(Color.FromArgb(230, 0, 0, 0)), 1), centre, 15, 15);
            context.DrawEllipse(null, new Pen(SkinPalette.Brush(SkinPalette.B2), 2.5), new Point(647 - X0 + 17, 412 - Y0 + 17), 17, 17);
            var eye = new ImmutableSolidColorBrush(Color.FromRgb(12, 5, 4));
            context.DrawEllipse(eye, null, new Point(658 - X0 + 2, 425 - Y0 + 2), 2, 2);
            context.DrawEllipse(eye, null, new Point(666 - X0 + 2, 425 - Y0 + 2), 2, 2);
        }
    }
}
