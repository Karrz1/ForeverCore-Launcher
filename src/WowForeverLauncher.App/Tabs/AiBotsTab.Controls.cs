using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Tabs;

/// <summary>The progress bar of the original's AI BOTS tab (PaintAi): dark slot, golden double frame, gradient fill, a moving glint when the job cannot say how far it is.</summary>
internal sealed class AiProgress : Control
{
    private double _fraction;
    private bool _indeterminate;
    private int _frame;

    public void Set(double? fraction, int frame)
    {
        _indeterminate = fraction is null;
        _fraction = Math.Clamp(fraction ?? 0, 0, 1);
        _frame = frame;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        dc.DrawRectangle(new ImmutableSolidColorBrush(Color.FromRgb(6, 4, 3)), null, new Rect(0, 0, w, h));
        dc.DrawRectangle(null, new Pen(SkinPalette.Brush(SkinPalette.B2), 2), new Rect(1, 1, w - 2, h - 2));
        dc.DrawRectangle(null, new Pen(Brushes.Black, 1), new Rect(0.5, 0.5, w - 1, h - 1));
        var fill = new Rect(4, 4, (int)((w - 8) * _fraction), h - 8);
        if (fill.Width > 2)
        {
            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(SkinPalette.Mix(SkinPalette.Gem2, Colors.White, 0.25), 0),
                    new GradientStop(SkinPalette.Mix(SkinPalette.Gem2, Colors.Black, 0.45), 1),
                ],
            };
            dc.DrawRectangle(gradient, null, fill);
        }
        if (_indeterminate)
        {
            var x = 6 + _frame * 9 % Math.Max(1, (int)w - 40);
            dc.DrawRectangle(new ImmutableSolidColorBrush(Color.FromArgb(90, 255, 236, 190)), null, new Rect(x, 4, 40, h - 8));
        }
    }
}

/// <summary>An underlined, outlined, clickable line of text (the original's guide link): gold, drawn like <see cref="OutlineText"/>.</summary>
internal sealed class LinkLabel : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<LinkLabel, string?>(nameof(Text), "");
    public static readonly StyledProperty<double> PointSizeProperty = AvaloniaProperty.Register<LinkLabel, double>(nameof(PointSize), 8.5);

    public event Action? Clicked;

    static LinkLabel()
    {
        AffectsRender<LinkLabel>(TextProperty, PointSizeProperty);
        AffectsMeasure<LinkLabel>(TextProperty, PointSizeProperty);
        CursorProperty.OverrideDefaultValue<LinkLabel>(new Cursor(StandardCursorType.Hand));
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double PointSize { get => GetValue(PointSizeProperty); set => SetValue(PointSizeProperty, value); }

    // plain underlined text that wraps in its column (the launcher design: no outline)
    private FormattedText Layout(double width)
    {
        var text = SkinText.Format(Text ?? "", SkinFonts.Label, SkinFonts.Px(PointSize), SkinPalette.Brush(SkinPalette.Head), Math.Max(1, width - 2));
        text.SetTextDecorations(TextDecorations.Underline);
        return text;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var text = Layout(availableSize.Width);
        return new Size(Math.Min(availableSize.Width, text.WidthIncludingTrailingWhitespace + 2), Math.Max(16, text.Height));
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var text = Layout(Bounds.Width);
        dc.DrawText(text, new Point(1, Math.Max(0, (Bounds.Height - text.Height) / 2)));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Left && new Rect(Bounds.Size).Contains(e.GetPosition(this)))
        {
            Clicked?.Invoke();
            e.Handled = true;
        }
    }
}
