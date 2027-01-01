using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Setup;

/// <summary>
/// The progress bar of the original's SetupForm: a near-black well in a golden two-pixel frame, filled with a gradient of the look's gem
/// colour, and while work runs a soft white glint that travels along it.
/// </summary>
public sealed class SetupBar : Control
{
    public static readonly StyledProperty<double> ProgressProperty = AvaloniaProperty.Register<SetupBar, double>(nameof(Progress));
    public static readonly StyledProperty<bool> BusyProperty = AvaloniaProperty.Register<SetupBar, bool>(nameof(Busy));
    public static readonly StyledProperty<int> PhaseProperty = AvaloniaProperty.Register<SetupBar, int>(nameof(Phase));

    private static readonly IBrush Well = new ImmutableSolidColorBrush(Color.FromRgb(6, 4, 3));
    private static readonly IPen Black = new Pen(Brushes.Black, 1);

    static SetupBar()
    {
        AffectsRender<SetupBar>(ProgressProperty, BusyProperty, PhaseProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<SetupBar>(false);
    }

    public SetupBar()
    {
        SkinPalette.Changed += OnSkinChanged;
    }

    private void OnSkinChanged() => InvalidateVisual();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SkinPalette.Changed -= OnSkinChanged;
        SkinPalette.Changed += OnSkinChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SkinPalette.Changed -= OnSkinChanged;
    }

    /// <summary>How much of the bar is filled, 0 to 1.</summary>
    public double Progress { get => GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    /// <summary>Work runs: the glint travels.</summary>
    public bool Busy { get => GetValue(BusyProperty); set => SetValue(BusyProperty, value); }
    /// <summary>Counts the animation ticks (the original's timer ticks every 120 ms and the glint moves 9 px per tick).</summary>
    public int Phase { get => GetValue(PhaseProperty); set => SetValue(PhaseProperty, value); }

    public override void Render(DrawingContext dc)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        dc.DrawRectangle(Well, null, new Rect(0, 0, w, h));
        dc.DrawRectangle(null, new Pen(SkinPalette.Brush(SkinPalette.B2), 2), new Rect(1, 1, w - 2, h - 2));
        dc.DrawRectangle(null, Black, new Rect(0.5, 0.5, w - 1, h - 1));

        var fill = new Rect(4, 4, Math.Floor((w - 8) * Math.Clamp(Progress, 0, 1)), h - 8);
        if (fill.Width > 2)
        {
            var top = SkinPalette.Mix(SkinPalette.Gem2, Colors.White, 0.25);
            var bottom = SkinPalette.Mix(SkinPalette.Gem2, Colors.Black, 0.45);
            var gradient = new ImmutableLinearGradientBrush([new ImmutableGradientStop(0, top), new ImmutableGradientStop(1, bottom)],
                startPoint: new RelativePoint(0, 0, RelativeUnit.Relative), endPoint: new RelativePoint(0, 1, RelativeUnit.Relative));
            dc.DrawRectangle(gradient, null, fill);
            var edge = Color.FromArgb(120, SkinPalette.Gem1.R, SkinPalette.Gem1.G, SkinPalette.Gem1.B);
            dc.DrawRectangle(null, new Pen(new ImmutableSolidColorBrush(edge), 1), new Rect(fill.X + 0.5, fill.Y + 0.5, fill.Width - 1, fill.Height - 1));
        }

        if (Busy)
        {
            var x = 6 + Phase * 9 % Math.Max(1, (int)w - 40);
            var glint = new ImmutableLinearGradientBrush(
                [
                    new ImmutableGradientStop(0, Color.FromArgb(0, 255, 255, 255)),
                    new ImmutableGradientStop(0.5, Color.FromArgb(110, 255, 255, 255)),
                    new ImmutableGradientStop(1, Color.FromArgb(0, 255, 255, 255)),
                ],
                startPoint: new RelativePoint(0, 0, RelativeUnit.Relative), endPoint: new RelativePoint(1, 0, RelativeUnit.Relative));
            using (dc.PushClip(new Rect(4, 4, w - 8, h - 8)))
                dc.DrawRectangle(glint, null, new Rect(x, 5, 40, h - 10));
        }
    }
}
