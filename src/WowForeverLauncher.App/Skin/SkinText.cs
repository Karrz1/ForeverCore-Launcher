using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WowForeverLauncher.App.Skin;

/// <summary>The original draws all its labels with a black outline: the text eight times shifted by one pixel (and once by 1.5, 2) in near-black, then the real colour on top.</summary>
public static class SkinText
{
    private static readonly Point[] Ring =
        [new(-1, 0), new(1, 0), new(0, -1), new(0, 1), new(-1, -1), new(1, -1), new(-1, 1), new(1, 1), new(1.5, 2)];

    private static readonly IBrush OutlineBrush = new ImmutableSolidColorBrush(Color.FromArgb(235, 0, 0, 0));

    /// <summary>The text laid out in <paramref name="width"/> (wrapped there; no limit when NaN or not positive).</summary>
    public static FormattedText Format(string text, Typeface face, double size, IBrush brush, double width = double.NaN, double height = double.NaN, TextAlignment align = TextAlignment.Left, bool wrap = true)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush)
        {
            TextAlignment = align,
        };
        if (width > 0 && !double.IsInfinity(width))
        {
            formatted.MaxTextWidth = width;
            if (!wrap)
            {
                formatted.MaxLineCount = 1;
                formatted.Trimming = TextTrimming.CharacterEllipsis;
            }
        }
        if (height > 0 && !double.IsInfinity(height))
            formatted.MaxTextHeight = Math.Max(height, size * 1.7);   // like GDI+, the last line may overhang; never hide a whole line that nearly fits
        return formatted;
    }

    /// <summary>Draws <paramref name="text"/> into <paramref name="box"/> (top left when <paramref name="centerVertically"/> is false) with the outline.</summary>
    public static void Draw(DrawingContext dc, string text, Typeface face, double size, Color color, Rect box,
        TextAlignment align = TextAlignment.Left, bool centerVertically = false, bool wrap = true, bool outline = true)
    {
        if (text.Length == 0)
            return;
        // GDI+ DrawString keeps a sixth of the font's em free at the left and right of a line (left/right aligned text only)
        var pad = align == TextAlignment.Center ? 0 : size / 6;
        if (align == TextAlignment.Left)
            box = new Rect(box.X + pad, box.Y, Math.Max(0, box.Width - (box.Width > 0 ? 2 * pad : 0)), box.Height);
        else if (align == TextAlignment.Right)
            box = new Rect(box.X - pad, box.Y, box.Width, box.Height);
        var main = Format(text, face, size, new ImmutableSolidColorBrush(color), box.Width, box.Height, align, wrap);
        var y = box.Y;
        if (centerVertically)
            y += Math.Max(0, (box.Height - main.Height) / 2);
        var origin = new Point(box.X, y);
        if (outline)
        {
            var shadow = Format(text, face, size, OutlineBrush, box.Width, box.Height, align, wrap);
            foreach (var offset in Ring)
                dc.DrawText(shadow, origin + offset);
        }
        dc.DrawText(main, origin);
    }

    /// <summary>The width <paramref name="text"/> takes on one line.</summary>
    public static double Measure(string text, Typeface face, double size)
        => text.Length == 0 ? 0 : Format(text, face, size, Brushes.White).WidthIncludingTrailingWhitespace;
}

public enum FontKind { Head, Label, Body, Mono }

/// <summary>A label drawn like the original's: outlined text in one of the skin fonts, sized in points (96 dpi: 1 pt = 4/3 px).</summary>
public class OutlineText : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<OutlineText, string?>(nameof(Text), "");
    public static readonly StyledProperty<Color> ColorProperty = AvaloniaProperty.Register<OutlineText, Color>(nameof(Color), SkinPalette.Txt);
    public static readonly StyledProperty<double> PointSizeProperty = AvaloniaProperty.Register<OutlineText, double>(nameof(PointSize), 10);
    public static readonly StyledProperty<FontKind> KindProperty = AvaloniaProperty.Register<OutlineText, FontKind>(nameof(Kind), FontKind.Label);
    public static readonly StyledProperty<TextAlignment> AlignProperty = AvaloniaProperty.Register<OutlineText, TextAlignment>(nameof(Align));
    public static readonly StyledProperty<bool> CenterVerticallyProperty = AvaloniaProperty.Register<OutlineText, bool>(nameof(CenterVertically));
    public static readonly StyledProperty<bool> OutlinedProperty = AvaloniaProperty.Register<OutlineText, bool>(nameof(Outlined), true);

    static OutlineText()
    {
        AffectsRender<OutlineText>(TextProperty, ColorProperty, PointSizeProperty, KindProperty, AlignProperty, CenterVerticallyProperty, OutlinedProperty);
        AffectsMeasure<OutlineText>(TextProperty, PointSizeProperty, KindProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<OutlineText>(false);
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Color Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public double PointSize { get => GetValue(PointSizeProperty); set => SetValue(PointSizeProperty, value); }
    public FontKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public TextAlignment Align { get => GetValue(AlignProperty); set => SetValue(AlignProperty, value); }
    /// <summary>Centre the text in the control's height (only meaningful with an explicit Height).</summary>
    public bool CenterVertically { get => GetValue(CenterVerticallyProperty); set => SetValue(CenterVerticallyProperty, value); }
    public bool Outlined { get => GetValue(OutlinedProperty); set => SetValue(OutlinedProperty, value); }

    private Typeface Face => Kind switch
    {
        FontKind.Head => SkinFonts.SectionFace,
        FontKind.Body => SkinFonts.ReadingFace,
        FontKind.Mono => SkinFonts.Consolas,
        _ => SkinFonts.ReadingFace,
    };

    // Measured against the width it gets, so a label in a stack panel (the realm card's Login and World) wraps instead of overflowing.
    protected override Size MeasureOverride(Size availableSize)
    {
        var text = Text ?? "";
        var size = SkinFonts.Px(PointSize);
        var inset = Align == TextAlignment.Center ? 0 : size / 3.0;
        var width = double.IsNaN(Width) ? availableSize.Width : Width;
        if (width <= 0)
            return new Size(0, double.IsNaN(Height) ? 0 : Height);
        var textWidth = double.IsFinite(width) ? Math.Max(1, width - inset) : double.NaN;
        var measured = SkinText.Format(text.Length == 0 ? " " : text, Face, size, Brushes.White, textWidth);
        return new Size(Math.Min(width, Math.Ceiling(measured.WidthIncludingTrailingWhitespace + inset)),
            double.IsNaN(Height) ? Math.Ceiling(measured.Height) : Height);
    }

    public override void Render(DrawingContext context)
    {
        var text = Text ?? "";
        var box = new Rect(Bounds.Size);
        if (box.Width <= 0 || box.Height <= 0)
            return;
        SkinText.Draw(context, text, Face, SkinFonts.Px(PointSize), Color, box, Align, CenterVertically && box.Height > 0, outline: Outlined);
    }
}

/// <summary>The title in the framed header of a panel (REALM STATUS, SERVER, AI BOTS, the tab title): bold, gold, outlined; 9.5 pt unless set.</summary>
public sealed class PanelHeader : OutlineText
{
    protected override Type StyleKeyOverride => typeof(OutlineText);

    public PanelHeader()
    {
        Kind = FontKind.Head;
        PointSize = 9.5;
        Color = SkinPalette.Gold;
    }
}
