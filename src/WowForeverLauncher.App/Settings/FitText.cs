using Avalonia;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Settings;

/// <summary>
/// An outlined paragraph in a fixed box that keeps the original's look where the font is wider than the original's Segoe UI: the size
/// shrinks in half points (down to 7 pt) until the wrapped text fits the box. Like GDI+, the last line may overhang the box by a few pixels.
/// </summary>
public sealed class FitText : OutlineText
{
    private const double MinPoints = 7;

    private readonly double _width, _height, _points, _overhang;

    /// <param name="width">Width of the box (the text wraps in it).</param>
    /// <param name="height">Height of the box; 0 for a one-line label.</param>
    /// <param name="points">The original's font size in points.</param>
    /// <param name="overhang">How far the last line may hang out of the box.</param>
    public FitText(double width, double height, double points, double overhang = 8)
    {
        _width = width;
        _height = height;
        _points = points;
        _overhang = height > 0 ? overhang : 0;
        Width = width;
        if (height > 0)
            Height = height + _overhang;
        PointSize = points;
        Outlined = false;
    }

    protected override Type StyleKeyOverride => typeof(OutlineText);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == KindProperty)
            Refit();
    }

    private void Refit()
    {
        var text = Text ?? "";
        if (_height <= 0 || text.Length == 0)
        {
            PointSize = _points;
            return;
        }
        var face = Kind switch { FontKind.Head => SkinFonts.SectionFace, FontKind.Body => SkinFonts.ReadingFace, FontKind.Mono => SkinFonts.Consolas, _ => SkinFonts.ReadingFace };
        var points = _points;
        for (; points > MinPoints; points -= 0.5)
        {
            var size = SkinFonts.Px(points);
            if (SkinText.Format(text, face, size, Brushes.White, _width - size / 3).Height <= _height + _overhang)
                break;
        }
        PointSize = Math.Max(points, MinPoints);
    }
}
