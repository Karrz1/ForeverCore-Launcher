using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// Paints the art of a templated control from the state of the control it templates (its pseudo-classes), so the stock Button, ToggleButton
/// and CheckBox take the original's look without a custom control: the nine-sliced blue or red button sprite, or the checkbox cell.
/// </summary>
public abstract class ArtSurface : Control
{
    private StyledElement? _owner;

    static ArtSurface()
    {
        IsHitTestVisibleProperty.OverrideDefaultValue<ArtSurface>(false);
    }

    protected bool Has(string pseudoClass) => _owner?.Classes.Contains(pseudoClass) ?? false;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _owner = TemplatedParent as StyledElement;
        if (_owner is not null)
            _owner.Classes.CollectionChanged += OnClassesChanged;
        SkinPalette.Changed += OnSkinChanged;
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_owner is not null)
            _owner.Classes.CollectionChanged -= OnClassesChanged;
        _owner = null;
        SkinPalette.Changed -= OnSkinChanged;
    }

    private void OnClassesChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    private void OnSkinChanged() => InvalidateVisual();
}

/// <summary>The face of a button: 0 normal, 1 hover, 2 pressed or checked, 3 disabled; a checked toggle also gets the golden outline.</summary>
public sealed class ButtonArt : ArtSurface
{
    public override void Render(DrawingContext context)
    {
        var box = new Rect(Bounds.Size);
        var checkedOn = Has(":checked");
        var state = Has(":disabled") ? 3 : Has(":pressed") ? 2 : Has(":pointerover") ? 1 : checkedOn ? 2 : 0;
        if (checkedOn && Has(":pointerover") && !Has(":pressed"))
            state = 1;
        if (ArtSheet.Pic(SkinPalette.ButtonPic) is { } sheet)
            ArtSheet.Nine(context, sheet, ArtSheet.ButtonState(state), box);
        else
            context.DrawRectangle(new ImmutableSolidColorBrush(state == 3 ? Color.FromRgb(60, 56, 52) : Color.FromRgb(140, 24, 12)), null, box);
        if (checkedOn)
            context.DrawRectangle(null, new Pen(new ImmutableSolidColorBrush(Color.FromArgb(220, 255, 214, 90)), 1.6), new Rect(3.5, 3.5, Math.Max(0, box.Width - 8), Math.Max(0, box.Height - 8)));
    }
}

/// <summary>The box of a check box or radio button: art.checks cell 0 (empty), 1 (ticked) and the hover overlay.</summary>
public sealed class CheckArt : ArtSurface
{
    private static readonly IBrush Empty = Brush.Parse("#191C20");
    private static readonly IBrush Filled = Brush.Parse("#69503B");
    private static readonly IBrush Disabled = Brush.Parse("#242527");
    private static readonly Pen Edge = new(Brush.Parse("#79716A"), 1);
    private static readonly Pen WarmEdge = new(Brush.Parse("#BD9874"), 1);
    private static readonly Pen FocusEdge = new(Brush.Parse("#E4B98F"), 1.25);
    private static readonly Pen Tick = new(Brush.Parse("#F5EFE7"), 1.7, lineCap: PenLineCap.Round);
    private static readonly Pen MutedTick = new(Brush.Parse("#938E88"), 1.7, lineCap: PenLineCap.Round);

    /// <summary>The check box of every look, drawn (no art sheet): charcoal, bronze when on, a tick or a dash (mixed), a ring for keyboard focus.</summary>
    internal static void DrawIndicator(DrawingContext dc, Point center, bool selected, bool hover, bool focus, bool enabled, bool mixed = false)
    {
        double x = center.X, y = center.Y;
        dc.DrawRectangle(!enabled ? Disabled : selected || mixed ? Filled : Empty,
            enabled && (selected || hover || mixed) ? WarmEdge : Edge, new Rect(x - 8, y - 8, 16, 16), 4, 4);
        var ink = enabled ? Tick : MutedTick;
        if (mixed)
            dc.DrawLine(ink, new Point(x - 4, y), new Point(x + 4, y));
        else if (selected)
        {
            dc.DrawLine(ink, new Point(x - 4, y), new Point(x - 1, y + 3));
            dc.DrawLine(ink, new Point(x - 1, y + 3), new Point(x + 4.5, y - 3.5));
        }
        if (focus && enabled)
            dc.DrawRectangle(null, FocusEdge, new Rect(x - 10.5, y - 10.5, 21, 21), 6, 6);
    }

    protected override Size MeasureOverride(Size availableSize) => new(24, 24);

    public override void Render(DrawingContext context) =>
        DrawIndicator(context, new Point(Bounds.Width / 2, Bounds.Height / 2), Has(":checked"),
            Has(":pointerover"), Has(":focus-visible"), !Has(":disabled"), Has(":indeterminate"));
}
